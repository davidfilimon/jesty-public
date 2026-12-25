import type { RadioDjVoiceProfile } from './api'
import type { RadioDjVoiceId } from './playbackSettings'

/** Fallback voice catalog used before /api/radio-dj/status responds. */
export const DEFAULT_RADIO_DJ_VOICES: readonly RadioDjVoiceProfile[] = [
  {
    id: 'classic',
    label: 'Voice 1 · Pop FM',
    stationTag: 'Pop FM',
    description: 'Lively, upbeat British radio host with playful energy and pop flair.',
    sampleLine: "Oh, turn this one right up! You're listening to Jesty FM, and we've got a huge tune coming up next!",
  },
  {
    id: 'street',
    label: 'Voice 2 · Hit Radio',
    stationTag: 'Hit Radio',
    description: 'Bright, expressive host with high energy and natural flow.',
    sampleLine: "Don't touch that dial — we are keeping the energy high right here on Jesty FM!",
  },
  {
    id: 'midnight',
    label: 'Voice 3 · Night Drive',
    stationTag: 'Night Drive',
    description: 'Warm, charismatic evening host for smooth vibes and late drives.',
    sampleLine: 'City lights flying by — settle in, this next track is pure gold on Jesty FM.',
  },
  {
    id: 'chaotic',
    label: 'Voice 4 · Drive Time',
    stationTag: 'Drive Time',
    description: 'Upbeat, quick-witted host with cheeky banter and fast pacing.',
    sampleLine: "Alright, hands on the wheel — your queue just threw a curveball and honestly, I'm here for it!",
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

    // Add a clean studio FM announcer EQ + gentle compressor (full bandwidth, never boxy).
    try {
      const Ctx = window.AudioContext
        ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
      if (Ctx) {
        const ctx = new Ctx()
        const source = ctx.createMediaElementSource(element)
        const highPass = ctx.createBiquadFilter()
        highPass.type = 'highpass'
        highPass.frequency.value = 75

        const warmth = ctx.createBiquadFilter()
        warmth.type = 'lowshelf'
        warmth.frequency.value = 170
        warmth.gain.value = 1.5

        const presence = ctx.createBiquadFilter()
        presence.type = 'peaking'
        presence.frequency.value = 3200
        presence.Q.value = 0.9
        presence.gain.value = 1.8

        const compressor = ctx.createDynamicsCompressor()
        compressor.threshold.value = -16
        compressor.ratio.value = 3
        compressor.attack.value = 0.008
        compressor.release.value = 0.16

        source.connect(highPass)
        highPass.connect(warmth)
        warmth.connect(presence)
        presence.connect(compressor)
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
  // test the DJ timing and ducking before connecting Kokoro on the server.
  const synth = typeof window !== 'undefined' ? window.speechSynthesis : undefined
  if (synth && typeof SpeechSynthesisUtterance !== 'undefined' && options.script.trim()) {
    try {
      synth.cancel()
      const utterance = new SpeechSynthesisUtterance(options.script)
      utterance.lang = options.voice === 'classic' ? 'en-GB' : 'en-US'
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
      return { rate: 1.08, pitch: 1.06 }
    case 'midnight':
      return { rate: 1.0, pitch: 1.02 }
    case 'chaotic':
      return { rate: 1.1, pitch: 1.0 }
    case 'classic':
    default:
      return { rate: 1.08, pitch: 1.08 }
  }
}

function pickBrowserEnglishVoice(
  voices: SpeechSynthesisVoice[],
  persona: RadioDjVoiceId,
): SpeechSynthesisVoice | null {
  const english = voices.filter((v) => v.lang.toLowerCase().startsWith('en'))
  if (english.length === 0) return null
  const preferredNames: Record<RadioDjVoiceId, string[]> = {
    classic: ['serena', 'kate', 'martha', 'stephanie', 'google uk english female', 'samantha'],
    street: ['samantha', 'ava', 'allison', 'google us english', 'zira'],
    midnight: ['victoria', 'karen', 'moira', 'samantha'],
    chaotic: ['daniel', 'oliver', 'alex', 'aaron', 'google uk english male'],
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
