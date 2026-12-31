export interface ActiveDjPlayback {
  stop: () => void
  /** Follows the player volume slider / mute while the host is speaking. */
  setVolume: (volume: number) => void
}

export interface PlayRadioDjOptions {
  blobUrl: string
  volume: number
  /** Start partway through the clip to stay aligned with the party host. */
  startAtSeconds?: number
  onDone: () => void
}

/** How far the music ducks while the Radio DJ speaks. */
export const RADIO_DJ_DUCK_RATIO = 0.18

/** Lowest level the quiet-track compensation can take the host clip to. */
const RADIO_DJ_MIN_HOST_GAIN = 0.25

/**
 * Host clips are mastered at -16 LUFS while music is normalised towards -14
 * LUFS. A quiet track has a positive ReplayGain, but the player never boosts
 * above the user's volume, so it keeps playing below the target. Attenuate the
 * host by that unapplied boost so the voice stays in proportion with the
 * music instead of jumping out whenever a quiet track plays.
 */
export function radioDjHostVolume(
  userVolume: number,
  gainDb: number | null | undefined,
): number {
  const base = Math.min(1, Math.max(0, userVolume))
  if (typeof gainDb !== 'number' || !Number.isFinite(gainDb) || gainDb <= 0) {
    return base
  }
  const compensation = Math.max(RADIO_DJ_MIN_HOST_GAIN, 10 ** (-gainDb / 20))
  return Math.min(1, Math.max(0, base * compensation))
}

/** Returns a natural spacing between Radio DJ breaks: 10 to 12 songs. */
export function nextRadioDjInterval(): number {
  return 10 + Math.floor(Math.random() * 3)
}

/**
 * Plays a synthesized Radio DJ audio clip through a clean studio FM EQ +
 * gentle leveling compressor. Never falls back to robotic browser speech.
 * The heavier loudness mastering happens on the server; this chain only adds
 * a little warmth/presence and keeps the level consistent in every browser.
 */
export function playRadioDjClip(options: PlayRadioDjOptions): ActiveDjPlayback {
  const safeVolume = Math.min(1, Math.max(0, options.volume))
  let finished = false
  let stopping = false
  let audio: HTMLAudioElement | null = null
  let audioCtx: AudioContext | null = null
  let outputGain: GainNode | null = null
  let safetyTimer: number | null = null
  let stopTimer: number | null = null
  let endTimer: number | null = null
  let metadataListener: (() => void) | null = null

  const finish = () => {
    if (finished) return
    finished = true
    if (metadataListener && audio && typeof audio.removeEventListener === 'function') {
      audio.removeEventListener('loadedmetadata', metadataListener)
    }
    metadataListener = null
    if (safetyTimer !== null) {
      window.clearTimeout(safetyTimer)
      safetyTimer = null
    }
    if (stopTimer !== null) {
      window.clearTimeout(stopTimer)
      stopTimer = null
    }
    if (endTimer !== null) {
      window.clearTimeout(endTimer)
      endTimer = null
    }
    if (audio) {
      audio.onended = null
      audio.onerror = null
      try {
        audio.pause()
        audio.removeAttribute('src')
      } catch {
        // Ignore cleanup errors on detached elements.
      }
      audio = null
    }
    if (audioCtx) {
      void audioCtx.close().catch(() => undefined)
      audioCtx = null
    }
    outputGain = null
    options.onDone()
  }

  // Hard safety guard so music ducking can never get stuck if an audio event drops.
  safetyTimer = window.setTimeout(finish, 30_000)

  const element = new Audio(options.blobUrl)
  element.volume = safeVolume
  audio = element
  const setVolume = (volume: number) => {
    const next = Math.min(1, Math.max(0, volume))
    if (audio) {
      try {
        audio.volume = next
      } catch {
        // The element may already be detached during cleanup.
      }
    }
  }
  const startAt = Math.max(0, options.startAtSeconds ?? 0)

  const startVoiceFadeIn = () => {
    if (finished || stopping || !audioCtx || !outputGain) return
    const ctx = audioCtx
    const gain = outputGain
    try {
      const now = ctx.currentTime
      gain.gain.cancelScheduledValues(now)
      gain.gain.setValueAtTime(0, now)
      gain.gain.linearRampToValueAtTime(1, now + 0.06)
    } catch {
      gain.gain.value = 1
    }
  }

  const beginPlayback = () => {
    if (finished || stopping) return
    try {
      const Ctx = window.AudioContext
        ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
      if (Ctx) {
        const ctx = new Ctx()
        const source = ctx.createMediaElementSource(element)

        const highPass = ctx.createBiquadFilter()
        highPass.type = 'highpass'
        highPass.frequency.value = 85

        const warmth = ctx.createBiquadFilter()
        warmth.type = 'lowshelf'
        warmth.frequency.value = 170
        warmth.gain.value = 0.8

        const presence = ctx.createBiquadFilter()
        presence.type = 'peaking'
        presence.frequency.value = 3200
        presence.Q.value = 0.9
        presence.gain.value = 1.2

        const deEsser = ctx.createBiquadFilter()
        deEsser.type = 'peaking'
        deEsser.frequency.value = 6800
        deEsser.Q.value = 1
        deEsser.gain.value = -1.5

        const compressor = ctx.createDynamicsCompressor()
        compressor.threshold.value = -18
        compressor.ratio.value = 3.5
        compressor.attack.value = 0.006
        compressor.release.value = 0.14

        const voiceGain = ctx.createGain()
        voiceGain.gain.value = 1.15

        const master = ctx.createGain()
        // Start silent so the clip fades in instead of snapping on with a click.
        master.gain.value = 0

        source.connect(highPass)
        highPass.connect(warmth)
        warmth.connect(presence)
        presence.connect(deEsser)
        deEsser.connect(compressor)
        compressor.connect(voiceGain)
        voiceGain.connect(master)
        master.connect(ctx.destination)
        audioCtx = ctx
        outputGain = master
        if (ctx.state === 'suspended') {
          void ctx.resume().catch(() => undefined)
        }
      }
    } catch {
      // Plain HTMLAudioElement playback is a clean fallback.
    }

    // The media element reaches its end before the Web Audio graph has finished
    // playing its buffered tail. Closing the context on the same tick truncated
    // the final word and produced a hard cut/click, so let the tail drain first.
    element.onended = () => {
      if (finished || endTimer !== null) return
      endTimer = window.setTimeout(() => {
        endTimer = null
        finish()
      }, 180)
    }
    element.onerror = finish

    const playback = element.play()
    if (playback) {
      void playback.then(startVoiceFadeIn).catch(finish)
    } else {
      startVoiceFadeIn()
    }
  }

  // Interrupting the voice on a seek or track skip needs a short ramp: pausing
  // and closing the Web Audio context mid-waveform produced an audible click.
  const stop = () => {
    if (finished || stopping) return
    if (!audio || audio.paused || audio.ended || !audioCtx || !outputGain) {
      finish()
      return
    }
    stopping = true
    const ctx = audioCtx
    const gain = outputGain
    try {
      const now = ctx.currentTime
      gain.gain.cancelScheduledValues(now)
      gain.gain.setValueAtTime(gain.gain.value, now)
      gain.gain.linearRampToValueAtTime(0, now + 0.09)
      stopTimer = window.setTimeout(finish, 110)
    } catch {
      stopping = false
      finish()
    }
  }

  const applyStart = () => {
    try {
      element.currentTime = startAt
    } catch {
      // Metadata is not ready; the caller waits for loadedmetadata.
    }
  }

  const startAtPastEnd = () => {
    const duration = element.duration
    return startAt > 0
      && typeof duration === 'number'
      && Number.isFinite(duration)
      && startAt >= duration
  }

  const metadataReady = typeof element.readyState === 'number' && element.readyState >= 1
  if (startAt <= 0 || metadataReady) {
    if (startAt > 0) {
      if (startAtPastEnd()) {
        // Defer so the caller can finish assigning its playback handle before
        // onDone runs; the guest joined after the host's clip already ended.
        void Promise.resolve().then(finish)
        return { stop, setVolume }
      }
      applyStart()
    }
    beginPlayback()
  } else if (typeof element.addEventListener === 'function') {
    metadataListener = () => {
      metadataListener = null
      if (finished) return
      if (startAtPastEnd()) {
        finish()
        return
      }
      applyStart()
      beginPlayback()
    }
    element.addEventListener('loadedmetadata', metadataListener, { once: true })
  } else {
    // No metadata event support: apply the best-effort seek and play.
    applyStart()
    beginPlayback()
  }

  return { stop, setVolume }
}
