import { beforeEach, describe, expect, it } from 'vitest'
import {
  customPresetIdFromValue,
  customPresetValue,
  deleteCustomEqualizerPreset,
  isBuiltInPresetName,
  readCustomEqualizerPresets,
  saveCustomEqualizerPreset,
  writeCustomEqualizerPresets,
} from './customEqualizerPresets'

describe('customEqualizerPresets', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('saves a normalised curve and reuses an existing name', () => {
    const id = saveCustomEqualizerPreset('  Warm  ', [99, -99, ...Array(8).fill(0)], -4)
    expect(id).toBeTruthy()
    expect(readCustomEqualizerPresets()).toEqual([{
      id,
      name: 'Warm',
      gains: [12, -12, 0, 0, 0, 0, 0, 0, 0, 0],
      preampDb: -4,
    }])

    const updatedId = saveCustomEqualizerPreset('warm', Array(10).fill(2), 0)
    expect(updatedId).toBe(id)
    expect(readCustomEqualizerPresets()).toEqual([{
      id,
      name: 'warm',
      gains: Array(10).fill(2),
      preampDb: 0,
    }])
    expect(saveCustomEqualizerPreset('   ', Array(10).fill(0), 0)).toBeNull()
  })

  it('deletes presets and repairs malformed storage', () => {
    const first = saveCustomEqualizerPreset('Rock-ish', Array(10).fill(1), 0)!
    const second = saveCustomEqualizerPreset('Vocal-ish', Array(10).fill(-1), 0)!
    deleteCustomEqualizerPreset(first)
    expect(readCustomEqualizerPresets().map((preset) => preset.id)).toEqual([second])

    localStorage.setItem('jesty-equalizer-custom-presets', JSON.stringify([
      { id: 'bad' },
      { id: 'ok', name: 'OK', gains: [1], preampDb: 5 },
      { id: 'ok', name: 'Duplicate', gains: [], preampDb: 0 },
    ]))
    expect(readCustomEqualizerPresets()).toEqual([{
      id: 'ok',
      name: 'OK',
      gains: [1, 0, 0, 0, 0, 0, 0, 0, 0, 0],
      preampDb: 0,
    }])
    writeCustomEqualizerPresets([{ id: 'x', name: '  ', gains: [], preampDb: 0 }])
    expect(readCustomEqualizerPresets()).toEqual([])
  })

  it('converts between preset ids and select values', () => {
    expect(customPresetValue('abc')).toBe('custom:abc')
    expect(customPresetIdFromValue('custom:abc')).toBe('abc')
    expect(customPresetIdFromValue('bassBoost')).toBeNull()
    expect(isBuiltInPresetName('bass boost')).toBe(true)
    expect(isBuiltInPresetName('Warm')).toBe(false)
  })
})
