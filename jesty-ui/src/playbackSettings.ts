import { useCallback, useEffect, useState } from 'react'

export interface PlaybackSettings {
  /** Apply the ReplayGain-style gain from the analysed loudness. */
  normalizeLoudness: boolean
  /** Fade duration around a track boundary, in seconds. 0 turns it off. */
  crossfadeSeconds: number
  /** Publish the currently playing track to Discord Rich Presence on desktop. */
  discordRichPresence: boolean
  /** Spoken FM radio host intros between queued songs. */
  radioDjEnabled: boolean
  /** How many songs between Radio DJ breaks (1 = every song, 15 = rare). */
  radioDjEverySongs: number
}

const settingsKey = 'jesty-playback-settings'
const settingsEvent = 'jesty-playback-settings'

export const defaultPlaybackSettings: PlaybackSettings = {
  normalizeLoudness: true,
  crossfadeSeconds: 0,
  discordRichPresence: true,
  radioDjEnabled: false,
  radioDjEverySongs: 10,
}

const normalize = (value: unknown): PlaybackSettings => {
  if (!value || typeof value !== 'object') return defaultPlaybackSettings
  const raw = value as Partial<PlaybackSettings>
  const crossfade = typeof raw.crossfadeSeconds === 'number' && Number.isFinite(raw.crossfadeSeconds)
    ? Math.max(0, Math.min(12, raw.crossfadeSeconds))
    : defaultPlaybackSettings.crossfadeSeconds
  const everySongs = typeof raw.radioDjEverySongs === 'number' && Number.isFinite(raw.radioDjEverySongs)
    ? Math.max(1, Math.min(15, Math.round(raw.radioDjEverySongs)))
    : defaultPlaybackSettings.radioDjEverySongs
  return {
    normalizeLoudness: typeof raw.normalizeLoudness === 'boolean'
      ? raw.normalizeLoudness
      : defaultPlaybackSettings.normalizeLoudness,
    crossfadeSeconds: crossfade,
    discordRichPresence: typeof raw.discordRichPresence === 'boolean'
      ? raw.discordRichPresence
      : defaultPlaybackSettings.discordRichPresence,
    radioDjEnabled: typeof raw.radioDjEnabled === 'boolean'
      ? raw.radioDjEnabled
      : defaultPlaybackSettings.radioDjEnabled,
    radioDjEverySongs: everySongs,
  }
}

export function readPlaybackSettings(): PlaybackSettings {
  try {
    const raw = localStorage.getItem(settingsKey)
    return raw ? normalize(JSON.parse(raw)) : defaultPlaybackSettings
  } catch {
    return defaultPlaybackSettings
  }
}

export function writePlaybackSettings(settings: PlaybackSettings): void {
  try {
    localStorage.setItem(settingsKey, JSON.stringify(normalize(settings)))
  } catch {
    // Storage can be refused in private mode; the change lasts for the session.
  }
  window.dispatchEvent(new Event(settingsEvent))
}

export function usePlaybackSettings(): [
  PlaybackSettings,
  (patch: Partial<PlaybackSettings>) => void,
] {
  const [settings, setSettings] = useState(readPlaybackSettings)

  useEffect(() => {
    const refresh = () => setSettings(readPlaybackSettings())
    window.addEventListener(settingsEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(settingsEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [])

  const update = useCallback((patch: Partial<PlaybackSettings>) => {
    writePlaybackSettings({ ...readPlaybackSettings(), ...patch })
  }, [])

  return [settings, update]
}
