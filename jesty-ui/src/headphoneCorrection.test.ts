import { beforeEach, describe, expect, it } from 'vitest'
import {
  defaultHeadphoneCorrectionSettings,
  filterHeadphoneProfiles,
  findHeadphoneProfileForDevice,
  matchHeadphoneProfilesForDevice,
  readHeadphoneCorrectionSettings,
  writeHeadphoneCorrectionSettings,
} from './headphoneCorrection'
import { headphoneProfiles } from './headphoneProfiles'

describe('headphoneCorrection settings', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('starts without a selected profile and disabled', () => {
    expect(readHeadphoneCorrectionSettings()).toEqual(defaultHeadphoneCorrectionSettings)
  })

  it('drops unknown profiles and never enables correction without one', () => {
    localStorage.setItem('jesty-headphone-correction', JSON.stringify({
      enabled: true,
      profileId: 'missing-model',
      profileSource: 'manual',
    }))
    expect(readHeadphoneCorrectionSettings()).toEqual({
      enabled: false,
      profileId: null,
      profileSource: 'manual',
    })
  })

  it('round-trips a valid profile and source', () => {
    const profile = headphoneProfiles[0]
    writeHeadphoneCorrectionSettings({
      enabled: true,
      profileId: profile.id,
      profileSource: 'manual',
    })
    expect(readHeadphoneCorrectionSettings()).toEqual({
      enabled: true,
      profileId: profile.id,
      profileSource: 'manual',
    })
  })
})

describe('headphone profile matching', () => {
  it('matches brand-prefixed and bare Bluetooth output names', () => {
    expect(findHeadphoneProfileForDevice('Sony WH-1000XM5')?.name).toBe('Sony WH-1000XM5')
    expect(findHeadphoneProfileForDevice('WH-1000XM5')?.name).toBe('Sony WH-1000XM5')
    expect(findHeadphoneProfileForDevice('WH-1000XM4')?.name).toBe('Sony WH-1000XM4')
    expect(findHeadphoneProfileForDevice('Bose QuietComfort 45')?.name).toBe('Bose QuietComfort 45')
    expect(findHeadphoneProfileForDevice('HD 650')?.name).toBe('Sennheiser HD 650')
    expect(findHeadphoneProfileForDevice('Sennheiser HD 650')?.name).toBe('Sennheiser HD 650')
    expect(findHeadphoneProfileForDevice('Galaxy Buds2 Pro')?.name).toBe('Samsung Galaxy Buds2 Pro')
  })

  it('distinguishes AirPods generations and tolerates a device nickname', () => {
    expect(findHeadphoneProfileForDevice('AirPods Pro')?.name).toBe('Apple AirPods Pro (1st generation)')
    expect(findHeadphoneProfileForDevice('AirPods Pro 2')?.name).toBe('Apple AirPods Pro 2')
    expect(findHeadphoneProfileForDevice("David's AirPods Pro")?.name)
      .toBe('Apple AirPods Pro (1st generation)')
    expect(findHeadphoneProfileForDevice('AirPods 3')?.name)
      .toBe('Apple AirPods (3rd generation)')
    expect(findHeadphoneProfileForDevice('AirPods Max')?.name).toBe('Apple AirPods Max')
    expect(findHeadphoneProfileForDevice('Momentum 4 Wireless')?.name)
      .toBe('Sennheiser Momentum 4 Wireless')
  })

  it('does not force a match for generic outputs', () => {
    expect(findHeadphoneProfileForDevice('MacBook Pro Speakers')).toBeNull()
    expect(findHeadphoneProfileForDevice('USB Audio Device')).toBeNull()
    expect(findHeadphoneProfileForDevice('External Headphones')).toBeNull()
    expect(findHeadphoneProfileForDevice('')).toBeNull()
    // The name does not identify the generation, so the picker is preferred.
    expect(findHeadphoneProfileForDevice("David's AirPods")).toBeNull()
    const ambiguous = matchHeadphoneProfilesForDevice("David's AirPods")
    expect(ambiguous.profile).toBeNull()
    expect(ambiguous.candidates.map((profile) => profile.name)).toEqual([
      'Apple AirPods (1st generation)',
      'Apple AirPods (2nd generation)',
      'Apple AirPods (3rd generation)',
    ])
  })
})

describe('headphone profile search', () => {
  it('searches by compact model text and returns the whole list when empty', () => {
    expect(filterHeadphoneProfiles('')).toHaveLength(headphoneProfiles.length)
    expect(filterHeadphoneProfiles('hd650').some((profile) => profile.name === 'Sennheiser HD 650'))
      .toBe(true)
    expect(filterHeadphoneProfiles('wh1000xm5').some((profile) => profile.name === 'Sony WH-1000XM5'))
      .toBe(true)
    expect(filterHeadphoneProfiles('airpods pro 2').map((profile) => profile.name))
      .toContain('Apple AirPods Pro 2')
    expect(filterHeadphoneProfiles('airpods 2nd').map((profile) => profile.name))
      .toContain('Apple AirPods (2nd generation)')
    expect(filterHeadphoneProfiles('no-such-headphone')).toEqual([])
  })
})
