import { useCallback, useEffect, useState } from 'react'
import {
  CUSTOM_PRESET_PREFIX,
  EQ_BAND_FREQUENCIES,
  equalizerPresets,
  normalizeEqualizerGain,
  normalizeEqualizerPreamp,
  type EqualizerStoredPresetId,
} from './equalizerSettings'

export interface CustomEqualizerPreset {
  id: string
  name: string
  gains: number[]
  preampDb: number
}

const storageKey = 'jesty-equalizer-custom-presets'
const storageEvent = 'jesty-equalizer-custom-presets'
const maximumNameLength = 40
let presetSequence = 0

function createPresetId(): string {
  presetSequence += 1
  return `custom-${Date.now().toString(36)}-${presetSequence}`
}

function normalizePreset(value: unknown): CustomEqualizerPreset | null {
  if (!value || typeof value !== 'object') return null
  const raw = value as Partial<Record<keyof CustomEqualizerPreset, unknown>>
  const id = typeof raw.id === 'string' ? raw.id.trim() : ''
  const name = typeof raw.name === 'string' ? raw.name.trim().slice(0, maximumNameLength) : ''
  if (!id || !name) return null
  const storedGains = Array.isArray(raw.gains) ? raw.gains : []
  return {
    id,
    name,
    gains: EQ_BAND_FREQUENCIES.map((_, index) => normalizeEqualizerGain(storedGains[index])),
    preampDb: normalizeEqualizerPreamp(raw.preampDb),
  }
}

function normalizePresets(value: unknown): CustomEqualizerPreset[] {
  if (!Array.isArray(value)) return []
  const seen = new Set<string>()
  const presets: CustomEqualizerPreset[] = []
  for (const item of value) {
    const preset = normalizePreset(item)
    if (!preset || seen.has(preset.id)) continue
    seen.add(preset.id)
    presets.push(preset)
  }
  return presets.sort((left, right) => left.name.localeCompare(right.name))
}

export function readCustomEqualizerPresets(): CustomEqualizerPreset[] {
  try {
    const raw = localStorage.getItem(storageKey)
    return raw ? normalizePresets(JSON.parse(raw)) : []
  } catch {
    return []
  }
}

export function writeCustomEqualizerPresets(presets: CustomEqualizerPreset[]): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify(normalizePresets(presets)))
  } catch {
    // Storage can be unavailable (private mode); the change lasts for the session.
  }
  window.dispatchEvent(new Event(storageEvent))
}

export function customPresetValue(id: string): EqualizerStoredPresetId {
  return `${CUSTOM_PRESET_PREFIX}${id}`
}

export function customPresetIdFromValue(value: string): string | null {
  return value.startsWith(CUSTOM_PRESET_PREFIX)
    ? value.slice(CUSTOM_PRESET_PREFIX.length)
    : null
}

export function saveCustomEqualizerPreset(
  name: string,
  gains: readonly number[],
  preampDb: number,
): string | null {
  const trimmed = name.trim().slice(0, maximumNameLength)
  if (!trimmed) return null
  const presets = readCustomEqualizerPresets()
  const normalizedGains = EQ_BAND_FREQUENCIES.map((_, index) => normalizeEqualizerGain(gains[index]))
  const normalizedPreamp = normalizeEqualizerPreamp(preampDb)
  const existing = presets.find(
    (preset) => preset.name.toLowerCase() === trimmed.toLowerCase(),
  )
  if (existing) {
    existing.name = trimmed
    existing.gains = normalizedGains
    existing.preampDb = normalizedPreamp
    writeCustomEqualizerPresets(presets)
    return existing.id
  }
  const id = createPresetId()
  presets.push({
    id,
    name: trimmed,
    gains: normalizedGains,
    preampDb: normalizedPreamp,
  })
  writeCustomEqualizerPresets(presets)
  return id
}

export function deleteCustomEqualizerPreset(id: string): void {
  writeCustomEqualizerPresets(readCustomEqualizerPresets().filter((preset) => preset.id !== id))
}

export function isBuiltInPresetName(name: string): boolean {
  const normalized = name.trim().toLowerCase()
  return equalizerPresets.some((preset) => preset.label.toLowerCase() === normalized)
}

export function useCustomEqualizerPresets(): [
  CustomEqualizerPreset[],
  {
    savePreset: (name: string, gains: readonly number[], preampDb: number) => string | null
    deletePreset: (id: string) => void
  },
] {
  const [presets, setPresets] = useState(readCustomEqualizerPresets)

  useEffect(() => {
    const refresh = () => setPresets(readCustomEqualizerPresets())
    window.addEventListener(storageEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(storageEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [])

  const savePreset = useCallback(
    (name: string, gains: readonly number[], preampDb: number) =>
      saveCustomEqualizerPreset(name, gains, preampDb),
    [],
  )
  const deletePreset = useCallback((id: string) => deleteCustomEqualizerPreset(id), [])

  return [presets, { savePreset, deletePreset }]
}
