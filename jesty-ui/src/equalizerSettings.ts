import { useCallback, useEffect, useState } from 'react'

export const EQ_BAND_FREQUENCIES = [
  31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000,
] as const

export const EQ_GAIN_LIMIT = 12
export const EQ_PREAMP_MIN = -12

export interface EqualizerBand {
  frequency: number
  /** What this band controls, shown in place of a bare frequency number. */
  label: string
  /** Technical frequency, kept as a quiet secondary hint. */
  frequencyLabel: string
  index: number
}

const bandNames: readonly string[] = [
  'Sub-bass',
  'Bass',
  'Upper bass',
  'Low mids',
  'Mids',
  'High mids',
  'Presence',
  'Clarity',
  'Brilliance',
  'Air',
]

function frequencyLabel(frequency: number): string {
  return frequency >= 1000 ? `${frequency / 1000} kHz` : `${frequency} Hz`
}

export const EQ_BANDS: readonly EqualizerBand[] = EQ_BAND_FREQUENCIES.map(
  (frequency, index) => ({
    frequency,
    label: bandNames[index] ?? frequencyLabel(frequency),
    frequencyLabel: frequencyLabel(frequency),
    index,
  }),
)

export type EqualizerPresetId =
  | 'flat'
  | 'bassBoost'
  | 'bassCut'
  | 'trebleBoost'
  | 'vocal'
  | 'rock'
  | 'jazz'
  | 'electronic'

export const CUSTOM_PRESET_PREFIX = 'custom:'

export type EqualizerStoredPresetId =
  | EqualizerPresetId
  | 'custom'
  | `${typeof CUSTOM_PRESET_PREFIX}${string}`

export interface EqualizerPreset {
  id: EqualizerPresetId
  label: string
  gains: readonly number[]
  preampDb: number
}

export const equalizerPresets: readonly EqualizerPreset[] = [
  {
    id: 'flat',
    label: 'Flat',
    gains: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
    preampDb: 0,
  },
  {
    id: 'bassBoost',
    label: 'Bass boost',
    gains: [5, 4, 3, 1.5, 0, 0, 0, 0, 0, 0],
    preampDb: -4,
  },
  {
    id: 'bassCut',
    label: 'Bass cut',
    gains: [-4, -3, -2, -1, 0, 0, 0, 0, 0, 0],
    preampDb: 0,
  },
  {
    id: 'trebleBoost',
    label: 'Treble boost',
    gains: [0, 0, 0, 0, 0, 0, 1, 2, 3, 4],
    preampDb: -3,
  },
  {
    id: 'vocal',
    label: 'Vocal',
    gains: [-2, -1, 0, 1, 3, 3, 2, 1, 0, 0],
    preampDb: -2,
  },
  {
    id: 'rock',
    label: 'Rock',
    gains: [3, 2.5, 1, -1, -1, 0.5, 1.5, 2.5, 3, 3],
    preampDb: -3,
  },
  {
    id: 'jazz',
    label: 'Jazz',
    gains: [3, 2, 1, 2, -1, -1, 0, 1, 2, 3],
    preampDb: -3,
  },
  {
    id: 'electronic',
    label: 'Electronic',
    gains: [4, 3, 1, 0, -1, 1, 2, 3, 4, 4],
    preampDb: -4,
  },
]

export interface EqualizerSettings {
  enabled: boolean
  preset: EqualizerStoredPresetId
  gains: number[]
  preampDb: number
}

export const equalizerSettingsKey = 'jesty-equalizer-settings'
export const equalizerSettingsEvent = 'jesty-equalizer-settings'

const flatGains = (): number[] => EQ_BAND_FREQUENCIES.map(() => 0)

export const defaultEqualizerSettings: EqualizerSettings = {
  enabled: false,
  preset: 'flat',
  gains: flatGains(),
  preampDb: 0,
}

const cloneSettings = (settings: EqualizerSettings): EqualizerSettings => ({
  ...settings,
  gains: [...settings.gains],
})

const clamp = (value: number, min: number, max: number): number =>
  Math.min(max, Math.max(min, value))

const roundHalf = (value: number): number =>
  Math.sign(value) * (Math.round(Math.abs(value) * 2) / 2)

const isPresetId = (value: string): value is EqualizerPresetId =>
  equalizerPresets.some((preset) => preset.id === value)

export function equalizerPresetById(id: string): EqualizerPreset | undefined {
  return equalizerPresets.find((preset) => preset.id === id)
}

export function normalizeEqualizerGain(value: unknown, fallback = 0): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return fallback
  return clamp(roundHalf(value), -EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
}

export function normalizeEqualizerPreamp(value: unknown, fallback = 0): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return fallback
  return clamp(roundHalf(value), EQ_PREAMP_MIN, 0)
}

export function normalizeEqualizerSettings(value: unknown): EqualizerSettings {
  if (!value || typeof value !== 'object') return cloneSettings(defaultEqualizerSettings)
  const raw = value as Partial<EqualizerSettings>
  const enabled = typeof raw.enabled === 'boolean' ? raw.enabled : false
  const rawPreset = typeof raw.preset === 'string' ? raw.preset : ''

  // Known presets are authoritative: their curve and preamp always come from
  // the definition, so a stale or tampered stored array cannot drift from the
  // preset name shown in the UI.
  if (isPresetId(rawPreset)) {
    const preset = equalizerPresetById(rawPreset)!
    return {
      enabled,
      preset: preset.id,
      gains: [...preset.gains],
      preampDb: preset.preampDb,
    }
  }

  const storedGains = Array.isArray(raw.gains) ? raw.gains : []
  const gains = EQ_BAND_FREQUENCIES.map((_, index) => normalizeEqualizerGain(storedGains[index]))
  const preampDb = normalizeEqualizerPreamp(raw.preampDb)
  const flat = gains.every((gain) => gain === 0) && preampDb === 0
  const keepsCustomId = rawPreset === 'custom' || rawPreset.startsWith(CUSTOM_PRESET_PREFIX)
  const preset: EqualizerStoredPresetId = keepsCustomId
    ? rawPreset as EqualizerStoredPresetId
    : flat ? 'flat' : 'custom'

  return { enabled, preset, gains, preampDb }
}

export function readEqualizerSettings(): EqualizerSettings {
  try {
    const raw = localStorage.getItem(equalizerSettingsKey)
    return raw ? normalizeEqualizerSettings(JSON.parse(raw)) : cloneSettings(defaultEqualizerSettings)
  } catch {
    return cloneSettings(defaultEqualizerSettings)
  }
}

export function writeEqualizerSettings(settings: EqualizerSettings): void {
  try {
    const normalized = normalizeEqualizerSettings(settings)
    localStorage.setItem(equalizerSettingsKey, JSON.stringify(normalized))
  } catch {
    // Storage can be refused in private mode; the change lasts for the session.
  }
  window.dispatchEvent(new Event(equalizerSettingsEvent))
}

export function useEqualizerSettings(): [
  EqualizerSettings,
  (patch: Partial<EqualizerSettings>) => void,
] {
  const [settings, setSettings] = useState(readEqualizerSettings)

  useEffect(() => {
    const refresh = () => setSettings(readEqualizerSettings())
    window.addEventListener(equalizerSettingsEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(equalizerSettingsEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [])

  const update = useCallback((patch: Partial<EqualizerSettings>) => {
    writeEqualizerSettings({ ...readEqualizerSettings(), ...patch })
  }, [])

  return [settings, update]
}

export function formatEqualizerGain(value: number): string {
  const rounded = Math.round(value * 10) / 10
  if (Math.abs(rounded) < 0.05) return '0 dB'
  return `${rounded > 0 ? '+' : ''}${rounded} dB`
}

/** Maps a ±12 dB band gain to the accent-filled segment of a horizontal slider. */
export function bandFillPercent(gain: number): { start: number; end: number } {
  const percent = ((clamp(gain, -EQ_GAIN_LIMIT, EQ_GAIN_LIMIT) + EQ_GAIN_LIMIT)
    / (EQ_GAIN_LIMIT * 2)) * 100
  return gain >= 0
    ? { start: 50, end: percent }
    : { start: percent, end: 50 }
}

export function preampFillPercent(preampDb: number): number {
  return ((clamp(preampDb, EQ_PREAMP_MIN, 0) - EQ_PREAMP_MIN) / -EQ_PREAMP_MIN) * 100
}
