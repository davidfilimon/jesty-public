import { beforeEach, describe, expect, it } from 'vitest'
import {
  EQ_BAND_FREQUENCIES,
  EQ_BANDS,
  bandFillPercent,
  defaultEqualizerSettings,
  equalizerPresetById,
  equalizerPresets,
  formatEqualizerGain,
  preampFillPercent,
  readEqualizerSettings,
  writeEqualizerSettings,
} from './equalizerSettings'

describe('equalizerSettings', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('starts disabled on a flat curve', () => {
    expect(readEqualizerSettings()).toEqual(defaultEqualizerSettings)
    expect(defaultEqualizerSettings.enabled).toBe(false)
    expect(defaultEqualizerSettings.preset).toBe('flat')
    expect(defaultEqualizerSettings.gains).toHaveLength(EQ_BAND_FREQUENCIES.length)
    expect(defaultEqualizerSettings.gains.every((gain) => gain === 0)).toBe(true)
    expect(defaultEqualizerSettings.preampDb).toBe(0)
  })

  it('exposes ten labelled bands and valid presets', () => {
    expect(EQ_BANDS.map((band) => band.label)).toEqual([
      'Sub-bass', 'Bass', 'Upper bass', 'Low mids', 'Mids',
      'High mids', 'Presence', 'Clarity', 'Brilliance', 'Air',
    ])
    expect(EQ_BANDS.map((band) => band.frequencyLabel)).toEqual([
      '31 Hz', '62 Hz', '125 Hz', '250 Hz', '500 Hz',
      '1 kHz', '2 kHz', '4 kHz', '8 kHz', '16 kHz',
    ])
    for (const preset of equalizerPresets) {
      expect(preset.gains).toHaveLength(EQ_BAND_FREQUENCIES.length)
      expect(preset.preampDb).toBeLessThanOrEqual(0)
      expect(preset.preampDb).toBeGreaterThanOrEqual(-12)
      expect(equalizerPresetById(preset.id)).toBe(preset)
    }
    expect(equalizerPresetById('missing')).toBeUndefined()
  })

  it('uses the preset definition even when stored gains were tampered with', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'rock',
      gains: [12, 12, 12, 12, 12, 12, 12, 12, 12, 12],
      preampDb: 0,
    })
    expect(readEqualizerSettings()).toEqual({
      enabled: true,
      preset: 'rock',
      gains: [...equalizerPresetById('rock')!.gains],
      preampDb: equalizerPresetById('rock')!.preampDb,
    })
  })

  it('clamps and rounds custom bands and preamp into range', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'custom',
      gains: [99, -99, 1.26, -1.26, 0.3, -0.3, 4.75, -4.75, 3, -3],
      preampDb: 5,
    })
    expect(readEqualizerSettings()).toEqual({
      enabled: true,
      preset: 'custom',
      gains: [12, -12, 1.5, -1.5, 0.5, -0.5, 5, -5, 3, -3],
      preampDb: 0,
    })
  })

  it('keeps a saved custom preset reference and its curve', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'custom:warm-1',
      gains: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
      preampDb: -2,
    })
    expect(readEqualizerSettings()).toEqual({
      enabled: true,
      preset: 'custom:warm-1',
      gains: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
      preampDb: -2,
    })
  })

  it('repairs malformed storage and missing band values', () => {
    localStorage.setItem('jesty-equalizer-settings', '{not json')
    expect(readEqualizerSettings()).toEqual(defaultEqualizerSettings)

    localStorage.setItem('jesty-equalizer-settings', JSON.stringify({
      enabled: true,
      preset: 'custom',
      gains: [2, 'bad', null],
      preampDb: -99,
    }))
    expect(readEqualizerSettings()).toEqual({
      enabled: true,
      preset: 'custom',
      gains: [2, 0, 0, 0, 0, 0, 0, 0, 0, 0],
      preampDb: -12,
    })
  })

  it('formats gains and maps slider fills around the centre', () => {
    expect(formatEqualizerGain(0)).toBe('0 dB')
    expect(formatEqualizerGain(3)).toBe('+3 dB')
    expect(formatEqualizerGain(-4.5)).toBe('-4.5 dB')
    expect(bandFillPercent(0)).toEqual({ start: 50, end: 50 })
    expect(bandFillPercent(12)).toEqual({ start: 50, end: 100 })
    expect(bandFillPercent(-12)).toEqual({ start: 0, end: 50 })
    expect(preampFillPercent(0)).toBe(100)
    expect(preampFillPercent(-12)).toBe(0)
    expect(preampFillPercent(-6)).toBe(50)
  })
})
