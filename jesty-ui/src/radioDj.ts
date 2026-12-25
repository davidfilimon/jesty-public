export interface ActiveDjPlayback {
  stop: () => void
}

export interface PlayRadioDjOptions {
  blobUrl: string
  volume: number
  onDone: () => void
}

/** How far the music ducks while the Radio DJ speaks. */
export const RADIO_DJ_DUCK_RATIO = 0.22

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
  const safeVolume = Math.min(1, Math.max(0.2, options.volume))
  let finished = false
  let audio: HTMLAudioElement | null = null
  let audioCtx: AudioContext | null = null
  let safetyTimer: number | null = null

  const finish = () => {
    if (finished) return
    finished = true
    if (safetyTimer !== null) {
      window.clearTimeout(safetyTimer)
      safetyTimer = null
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
    options.onDone()
  }

  // Hard safety guard so music ducking can never get stuck if an audio event drops.
  safetyTimer = window.setTimeout(finish, 30_000)

  const element = new Audio(options.blobUrl)
  element.volume = safeVolume
  audio = element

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

      source.connect(highPass)
      highPass.connect(warmth)
      warmth.connect(presence)
      presence.connect(deEsser)
      deEsser.connect(compressor)
      compressor.connect(voiceGain)
      voiceGain.connect(ctx.destination)
      audioCtx = ctx
      if (ctx.state === 'suspended') {
        void ctx.resume().catch(() => undefined)
      }
    }
  } catch {
    // Plain HTMLAudioElement playback is a clean fallback.
  }

  element.onended = finish
  element.onerror = finish
  void element.play().catch(finish)

  return { stop: finish }
}
