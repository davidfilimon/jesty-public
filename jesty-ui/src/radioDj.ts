import type { RadioDjVoiceProfile } from './api'
import type { RadioDjVoiceId } from './playbackSettings'

/** Fallback voice catalog used before /api/radio-dj/status responds. */
export const DEFAULT_RADIO_DJ_VOICES: readonly RadioDjVoiceProfile[] = [
  {
    id: 'classic',
    label: 'Voice 1 · Classic FM',
    stationTag: 'Classic FM',
    description: 'Warm FM radio host for classics, throwbacks, and timeless cuts.',
    sampleLine: "You're locked in to Jesty FM — turning the dial back for a timeless classic up next.",
  },
  {
    id: 'street',
    label: 'Voice 2 · Radio Street',
    stationTag: 'Radio Street',
    description: 'Laid-back West Coast hip-hop and R&B selector.',
    sampleLine: 'Keep the windows down — we got heavy bass and zero skips coming right up.',
  },
  {
    id: 'midnight',
    label: 'Voice 3 · Late Night FM',
    stationTag: 'Late Night FM',
    description: 'Velvety after-hours host for moody grooves and night drives.',
    sampleLine: "City lights rolling by — let's ease right into the next record on Late Night FM.",
  },
  {
    id: 'chaotic',
    label: 'Voice 4 · Unhinged FM',
    stationTag: 'Unhinged FM',
    description: 'Dry, sarcastic GTA talk-radio host with sharp one-liners.',
    sampleLine: "Look, I don't make the rules, your queue does. Brace yourself, this next one's coming in hot.",
  },
]

export interface ActiveDjPlayback {
  stop: () => void
}

export interface PlayRadioDjOptions {
  blobUrl: string | null
  script: string
  voice: RadioDjVoiceId
  volume: number
  onDone: () => void
}

/**
 * Plays a synthesized Radio DJ MP3 clip through a subtle FM broadcast EQ +
 * compressor chain when Web Audio is available, or falls back to the browser's
 * English speech synthesis when the server has no TTS engine configured yet.
 */
export function playRadioDjClip(options: PlayRadioDjOptions): ActiveDjPlayback {
  const safeVolume = Math.min(1, Math.max(0.15, options.volume))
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
  safetyTimer = window.setTimeout(finish, 18_000)

  if (options.blobUrl) {
    const element = new Audio(options.blobUrl)
    element.volume = safeVolume
    audio = element

    // Add a subtle FM radio broadcast EQ + compressor when AudioContext exists.
    try {
      const Ctx = window.AudioContext
        ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
      if (Ctx) {
        const ctx = new Ctx()
        const source = ctx.createMediaElementSource(element)
        const highPass = ctx.createBiquadFilter()
        highPass.type = 'highpass'
        highPass.frequency.value = 150

        const presence = ctx.createBiquadFilter()
        presence.type = 'peaking'
        presence.frequency.value = 2400
        presence.Q.value = 1.1
        presence.gain.value = 3.0

        const lowPass = ctx.createBiquadFilter()
        lowPass.type = 'lowpass'
        lowPass.frequency.value = 7800

        const compressor = ctx.createDynamicsCompressor()
        compressor.threshold.value = -18
        compressor.ratio.value = 4
        compressor.attack.value = 0.006
        compressor.release.value = 0.14

        source.connect(highPass)
        highPass.connect(presence)
        presence.connect(lowPass)
        lowPass.connect(compressor)
        compressor.connect(ctx.destination)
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

  // No server TTS clip: try browser SpeechSynthesis so the listener can still
  // test the GTA DJ timing and ducking before connecting Kokoro on the server.
  const synth = typeof window !== 'undefined' ? window.speechSynthesis : undefined
  if (synth && typeof SpeechSynthesisUtterance !== 'undefined' && options.script.trim()) {
    try {
      synth.cancel()
      const utterance = new SpeechSynthesisUtterance(options.script)
      utterance.lang = 'en-US'
      utterance.volume = safeVolume
      const tuning = browserVoiceTuning(options.voice)
      utterance.rate = tuning.rate
      utterance.pitch = tuning.pitch
      const picked = pickBrowserEnglishVoice(synth.getVoices(), options.voice)
      if (picked) utterance.voice = picked
      utterance.onend = finish
      utterance.onerror = finish
      synth.speak(utterance)
      return {
        stop: () => {
          try {
            synth.cancel()
          } catch {
            // Ignore speechSynthesis cancellation errors.
          }
          finish()
        },
      }
    } catch {
      finish()
      return { stop: finish }
    }
  }

  // Neither server TTS nor browser speech available: finish right away.
  window.setTimeout(finish, 0)
  return { stop: finish }
}

function browserVoiceTuning(voice: RadioDjVoiceId): { rate: number; pitch: number } {
  switch (voice) {
    case 'street':
      return { rate: 1.04, pitch: 0.9 }
    case 'midnight':
      return { rate: 0.94, pitch: 1.04 }
    case 'chaotic':
      return { rate: 1.07, pitch: 0.96 }
    case 'classic':
    default:
      return { rate: 1.01, pitch: 0.94 }
  }
}

function pickBrowserEnglishVoice(
  voices: SpeechSynthesisVoice[],
  persona: RadioDjVoiceId,
): SpeechSynthesisVoice | null {
  const english = voices.filter((v) => v.lang.toLowerCase().startsWith('en'))
  if (english.length === 0) return null
  const preferredNames: Record<RadioDjVoiceId, string[]> = {
    classic: ['daniel', 'alex', 'aaron', 'david', 'google us english'],
    street: ['fred', 'mark', 'guy', 'alex', 'google us english'],
    midnight: ['samantha', 'karen', 'victoria', 'serena', 'zira'],
    chaotic: ['daniel', 'oliver', 'arthur', 'george', 'google uk english male'],
  }
  for (const needle of preferredNames[persona]) {
    const found = english.find((v) => v.name.toLowerCase().includes(needle))
    if (found) return found
  }
  return english[0]
}

/** Converts slider position (1=Rare .. 6=Frequent) to "every N songs" and back. */
export function frequencyLevelToEverySongs(level: number): number {
  const clamped = Math.max(1, Math.min(6, Math.round(level)))
  return 7 - clamped
}

export function everySongsToFrequencyLevel(everySongs: number): number {
  const clamped = Math.max(1, Math.min(6, Math.round(everySongs)))
  return 7 - clamped
}

export function describeDjFrequency(everySongs: number): string {
  if (everySongs <= 1) return 'Every song'
  return `Every ${everySongs} songs`
}
