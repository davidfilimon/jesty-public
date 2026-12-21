import { beforeEach, describe, expect, it } from 'vitest'
import {
  outputDeviceKey,
  readDeviceEqualizerProfile,
  updateEqualizerForDevice,
  updateHeadphoneForDevice,
} from './deviceEqualizer'
import {
  defaultEqualizerSettings,
  readEqualizerSettings,
  writeEqualizerSettings,
} from './equalizerSettings'
import {
  defaultHeadphoneCorrectionSettings,
  readHeadphoneCorrectionSettings,
  writeHeadphoneCorrectionSettings,
} from './headphoneCorrection'

describe('deviceEqualizer profiles', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('keys devices by stable id first and falls back to the name', () => {
    expect(outputDeviceKey(null)).toBeNull()
    expect(outputDeviceKey({ id: 'uid-1', name: 'AirPods' })).toBe('id:uid-1')
    expect(outputDeviceKey({ id: null, name: ' AirPods Pro ' })).toBe('name:airpods pro')
    expect(outputDeviceKey({ id: '', name: '   ' })).toBeNull()
  })

  it('seeds the first device from legacy settings and keeps later devices separate', () => {
    writeEqualizerSettings({
      enabled: true,
      preset: 'rock',
      gains: [3, 2.5, 1, -1, -1, 0.5, 1.5, 2.5, 3, 3],
      preampDb: -3,
    })
    writeHeadphoneCorrectionSettings({
      enabled: false,
      profileId: 'oratory1990-over-ear-sony-wh-1000xm5',
      profileSource: 'auto',
    })

    updateEqualizerForDevice('id:headphones', { preset: 'custom', gains: Array(10).fill(1) })
    const first = readDeviceEqualizerProfile('id:headphones')
    expect(first.equalizer.enabled).toBe(true)
    expect(first.equalizer.preset).toBe('custom')
    expect(first.equalizer.gains).toEqual(Array(10).fill(1))
    expect(first.headphone.profileId).toBe('oratory1990-over-ear-sony-wh-1000xm5')

    // A device seen after the migration starts clean instead of inheriting the
    // headphones' curve or correction profile.
    const second = readDeviceEqualizerProfile('id:speakers')
    expect(second.equalizer).toEqual(defaultEqualizerSettings)
    expect(second.headphone).toEqual(defaultHeadphoneCorrectionSettings)

    updateHeadphoneForDevice('id:speakers', {
      profileId: 'oratory1990-over-ear-sennheiser-hd-650',
      profileSource: 'manual',
    })
    expect(readDeviceEqualizerProfile('id:speakers').headphone.profileId)
      .toBe('oratory1990-over-ear-sennheiser-hd-650')
    expect(readDeviceEqualizerProfile('id:headphones').headphone.profileId)
      .toBe('oratory1990-over-ear-sony-wh-1000xm5')
  })

  it('keeps using the legacy keys when no output device is detected', () => {
    updateEqualizerForDevice(null, { enabled: true })
    updateHeadphoneForDevice(null, { enabled: true, profileId: 'oratory1990-over-ear-sennheiser-hd-650' })
    expect(readEqualizerSettings().enabled).toBe(true)
    expect(readHeadphoneCorrectionSettings()).toEqual({
      enabled: true,
      profileId: 'oratory1990-over-ear-sennheiser-hd-650',
      profileSource: 'auto',
    })
  })
})
