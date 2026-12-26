import { useCallback, useEffect, useRef, type RefObject } from 'react'
import { EQ_BAND_FREQUENCIES, type EqualizerSettings } from './equalizerSettings'

type AudioContextConstructor = new () => AudioContext

/** Approximate bandwidth of one octave, matching the 10-band graphic layout. */
const BAND_Q = 1.41

const initialSettings: EqualizerSettings = {
  enabled: false,
  preset: 'flat',
  gains: EQ_BAND_FREQUENCIES.map(() => 0),
  preampDb: 0,
}

export interface DesktopEqualizerGraph {
  update(settings: EqualizerSettings): void
  activate(sources: Array<HTMLAudioElement | null>): void
  resume(): void
  dispose(): void
}

function audioContextConstructor(): AudioContextConstructor | null {
  if (typeof window === 'undefined') return null
  const candidate = window.AudioContext
    ?? (window as Window & { webkitAudioContext?: AudioContextConstructor }).webkitAudioContext
  return typeof candidate === 'function' ? candidate : null
}

/**
 * Routes the two desktop playback decks through one shared Web Audio biquad
 * chain. The deck elements keep owning their volume (crossfade and ReplayGain
 * still drive `audio.volume`), so only tone shaping lives in this graph.
 *
 * Sources are only attached once the context is actually running: an element
 * whose MediaElementAudioSourceNode feeds a suspended/closed context would go
 * silent. If the browser refuses to start the context (no user gesture yet),
 * playback stays on the direct element path and the next interaction retries.
 */
export function createEqualizerGraph(): DesktopEqualizerGraph | null {
  const AudioContextCtor = audioContextConstructor()
  if (!AudioContextCtor) return null
  const Ctor = AudioContextCtor

  let context: AudioContext | null = null
  let preamp: GainNode | null = null
  let filters: BiquadFilterNode[] = []
  let settings = initialSettings
  let wantedSources: HTMLAudioElement[] = []
  const connected = new WeakSet<HTMLAudioElement>()
  let connectedCount = 0
  let disposed = false
  let buildFailed = false

  function applySettings(): void {
    if (!context || !preamp) return
    const now = context.currentTime
    const preampDb = settings.enabled ? settings.preampDb : 0
    const preampValue = 10 ** (preampDb / 20)
    rampParam(preamp.gain, preampValue, now)
    filters.forEach((filter, index) => {
      const gain = settings.enabled ? settings.gains[index] ?? 0 : 0
      rampParam(filter.gain, gain, now)
    })
  }

  function rampParam(param: AudioParam, value: number, now: number): void {
    const current = param.value
    param.cancelScheduledValues(now)
    param.setValueAtTime(current, now)
    param.linearRampToValueAtTime(value, now + 0.03)
  }

  function build(): void {
    if (context || buildFailed || disposed) return
    try {
      context = new Ctor()
    } catch {
      buildFailed = true
      return
    }
    preamp = context.createGain()
    preamp.gain.value = 1
    let tail: AudioNode = preamp
    filters = EQ_BAND_FREQUENCIES.map((frequency) => {
      const filter = context!.createBiquadFilter()
      filter.type = 'peaking'
      filter.frequency.value = frequency
      filter.Q.value = BAND_Q
      filter.gain.value = 0
      tail.connect(filter)
      tail = filter
      return filter
    })
    tail.connect(context.destination)
    context.addEventListener('statechange', handleStateChange)
    applySettings()
  }

  function connectWanted(): void {
    if (!context || !preamp || context.state !== 'running' || disposed) return
    for (const audio of wantedSources) {
      if (connected.has(audio)) continue
      try {
        const source = context.createMediaElementSource(audio)
        source.connect(preamp)
        connected.add(audio)
        connectedCount += 1
      } catch {
        // Another context already owns this element. Leave it on the direct
        // path rather than silencing it.
      }
    }
  }

  function ensureRunning(): void {
    if (!context || disposed) return
    if (context.state === 'running') {
      connectWanted()
      return
    }
    try {
      const resumed = context.resume()
      void resumed
        .then(() => connectWanted())
        .catch(() => undefined)
    } catch {
      // resume() can throw synchronously in old/restricted webviews.
    }
  }

  function handleStateChange(): void {
    if (!context || disposed) return
    if (context.state === 'running') {
      connectWanted()
    } else if (context.state !== 'closed' && connectedCount > 0) {
      // Something outside the app suspended the context (WebKit also uses its
      // non-standard "interrupted" state after sleep); try to keep the
      // already-routed audio alive.
      try {
        void context.resume().catch(() => undefined)
      } catch {
        // Ignore and wait for the next interaction.
      }
    }
  }

  return {
    update(next) {
      settings = next
      applySettings()
    },
    activate(sources) {
      wantedSources = sources.filter((source): source is HTMLAudioElement => source !== null)
      build()
      if (!context) return
      ensureRunning()
    },
    resume() {
      ensureRunning()
    },
    dispose() {
      if (disposed) return
      disposed = true
      context?.removeEventListener('statechange', handleStateChange)
      try {
        void context?.close().catch(() => undefined)
      } catch {
        // Already closed.
      }
      context = null
      preamp = null
      filters = []
      wantedSources = []
    },
  }
}

/**
 * Lives with the playback screen for the whole app lifetime. The graph is
 * created lazily only when the equalizer is enabled (or was already attached),
 * so users who never open the feature keep the plain media-element path.
 */
export function useDesktopEqualizer(
  deckARef: RefObject<HTMLAudioElement | null>,
  deckBRef: RefObject<HTMLAudioElement | null>,
  settings: EqualizerSettings,
  available: boolean,
): { resume: () => void } {
  const graphRef = useRef<DesktopEqualizerGraph | null>(null)
  const settingsRef = useRef(settings)

  const ensureGraph = useCallback((): DesktopEqualizerGraph | null => {
    if (!available) return null
    if (!graphRef.current) graphRef.current = createEqualizerGraph()
    return graphRef.current
  }, [available])

  const activateGraph = useCallback(() => {
    let graph = graphRef.current
    if (!graph) {
      if (!settingsRef.current.enabled) return
      graph = ensureGraph()
      if (!graph) return
      graph.update(settingsRef.current)
    }
    graph.activate([deckARef.current, deckBRef.current])
  }, [deckARef, deckBRef, ensureGraph])

  const resume = useCallback(() => {
    activateGraph()
  }, [activateGraph])

  useEffect(() => {
    settingsRef.current = settings
    const graph = graphRef.current
    if (graph) graph.update(settings)
    if (available && (settings.enabled || graphRef.current)) activateGraph()
  }, [activateGraph, available, settings])

  useEffect(() => {
    if (!available) return
    const onGesture = () => {
      if (settingsRef.current.enabled || graphRef.current) activateGraph()
    }
    const onVisible = () => {
      if (document.visibilityState === 'visible' && graphRef.current) activateGraph()
    }
    window.addEventListener('pointerdown', onGesture, true)
    window.addEventListener('keydown', onGesture, true)
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      window.removeEventListener('pointerdown', onGesture, true)
      window.removeEventListener('keydown', onGesture, true)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [activateGraph, available])

  // Deliberately no dispose on cleanup: React StrictMode mounts effects twice
  // on the same audio elements, and a closed context cannot be re-created for
  // elements it already owns. The page reload closes the context with it.
  return { resume }
}
