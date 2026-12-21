import { useCallback, useEffect, useMemo, useState } from 'react'
import {
  EQ_BAND_FREQUENCIES,
  defaultEqualizerSettings,
  equalizerSettingsEvent,
  normalizeEqualizerSettings,
  readEqualizerSettings,
  writeEqualizerSettings,
  type EqualizerSettings,
} from './equalizerSettings'
import {
  defaultHeadphoneCorrectionSettings,
  headphoneCorrectionSettingsEvent,
  matchHeadphoneProfilesForDevice,
  normalizeHeadphoneCorrectionSettings,
  readHeadphoneCorrectionSettings,
  useAudioOutputDevice,
  writeHeadphoneCorrectionSettings,
  type AudioOutputDevice,
  type HeadphoneCorrectionSettings,
} from './headphoneCorrection'
import { headphoneProfileById, type HeadphoneProfile } from './headphoneProfiles'

export interface DeviceEqualizerProfile {
  equalizer: EqualizerSettings
  headphone: HeadphoneCorrectionSettings
}

interface DeviceEqualizerStore {
  migrated: boolean
  devices: Record<string, DeviceEqualizerProfile>
}

const storeKey = 'jesty-equalizer-devices'
const storeEvent = 'jesty-equalizer-devices'

function defaultProfile(): DeviceEqualizerProfile {
  return {
    equalizer: {
      ...defaultEqualizerSettings,
      gains: EQ_BAND_FREQUENCIES.map(() => 0),
    },
    headphone: { ...defaultHeadphoneCorrectionSettings },
  }
}

function normalizeProfile(value: unknown): DeviceEqualizerProfile {
  const raw = value && typeof value === 'object'
    ? value as Partial<Record<keyof DeviceEqualizerProfile, unknown>>
    : {}
  return {
    equalizer: normalizeEqualizerSettings(raw.equalizer),
    headphone: normalizeHeadphoneCorrectionSettings(raw.headphone),
  }
}

function readStore(): DeviceEqualizerStore {
  try {
    const raw = localStorage.getItem(storeKey)
    if (!raw) return { migrated: false, devices: {} }
    const parsed = JSON.parse(raw) as { devices?: unknown; migrated?: unknown } | null
    if (!parsed || typeof parsed !== 'object') return { migrated: false, devices: {} }
    const devices: Record<string, DeviceEqualizerProfile> = {}
    if (parsed.devices && typeof parsed.devices === 'object' && !Array.isArray(parsed.devices)) {
      for (const [key, value] of Object.entries(parsed.devices)) {
        if (!key) continue
        devices[key] = normalizeProfile(value)
      }
    }
    return { migrated: parsed.migrated === true, devices }
  } catch {
    return { migrated: false, devices: {} }
  }
}

function writeStore(store: DeviceEqualizerStore): void {
  try {
    localStorage.setItem(storeKey, JSON.stringify(store))
  } catch {
    // Storage can be unavailable (private mode); the change lasts for the session.
  }
  window.dispatchEvent(new Event(storeEvent))
}

function legacyProfile(): DeviceEqualizerProfile {
  return {
    equalizer: readEqualizerSettings(),
    headphone: readHeadphoneCorrectionSettings(),
  }
}

/**
 * Returns the profile for a key, seeding the very first device from the old
 * global settings once so an existing setup survives the upgrade. Devices seen
 * later start from defaults instead of inheriting the headphones' curve.
 */
function ensureProfile(store: DeviceEqualizerStore, key: string): DeviceEqualizerProfile {
  const existing = store.devices[key]
  if (existing) return existing
  const profile = store.migrated ? defaultProfile() : legacyProfile()
  store.devices[key] = profile
  store.migrated = true
  return profile
}

export function outputDeviceKey(output: AudioOutputDevice | null): string | null {
  if (!output) return null
  const id = output.id?.trim()
  if (id) return `id:${id}`
  const name = output.name.trim().toLowerCase()
  return name ? `name:${name}` : null
}

export function readDeviceEqualizerProfile(key: string | null): DeviceEqualizerProfile {
  if (key === null) return legacyProfile()
  const store = readStore()
  const existing = store.devices[key]
  if (existing) return existing
  return store.migrated ? defaultProfile() : legacyProfile()
}

export function updateEqualizerForDevice(
  deviceKey: string | null,
  patch: Partial<EqualizerSettings>,
): void {
  if (deviceKey === null) {
    writeEqualizerSettings({ ...readEqualizerSettings(), ...patch })
    return
  }
  const store = readStore()
  const profile = ensureProfile(store, deviceKey)
  profile.equalizer = normalizeEqualizerSettings({ ...profile.equalizer, ...patch })
  writeStore(store)
}

export function updateHeadphoneForDevice(
  deviceKey: string | null,
  patch: Partial<HeadphoneCorrectionSettings>,
): void {
  if (deviceKey === null) {
    writeHeadphoneCorrectionSettings({ ...readHeadphoneCorrectionSettings(), ...patch })
    return
  }
  const store = readStore()
  const profile = ensureProfile(store, deviceKey)
  profile.headphone = normalizeHeadphoneCorrectionSettings({ ...profile.headphone, ...patch })
  writeStore(store)
}

interface ProfileState {
  key: string | null
  profile: DeviceEqualizerProfile
}

export function useDeviceEqualizerProfile(): {
  equalizer: EqualizerSettings
  headphone: HeadphoneCorrectionSettings
  updateEqualizer: (patch: Partial<EqualizerSettings>) => void
  updateHeadphone: (patch: Partial<HeadphoneCorrectionSettings>) => void
  deviceKey: string | null
  output: AudioOutputDevice | null
} {
  const output = useAudioOutputDevice()
  const deviceKey = useMemo(() => outputDeviceKey(output), [output])
  const [state, setState] = useState<ProfileState>(() => ({
    key: deviceKey,
    profile: readDeviceEqualizerProfile(deviceKey),
  }))
  // Read through the store during a device switch so one render cannot act on
  // the previous device's settings with the new device's key.
  const profile = state.key === deviceKey
    ? state.profile
    : readDeviceEqualizerProfile(deviceKey)

  useEffect(() => {
    if (deviceKey === null) {
      setState({ key: null, profile: readDeviceEqualizerProfile(null) })
    } else {
      const store = readStore()
      const existed = Boolean(store.devices[deviceKey])
      const ensured = ensureProfile(store, deviceKey)
      if (!existed) writeStore(store)
      setState({ key: deviceKey, profile: ensured })
    }
    const refresh = () => setState({
      key: deviceKey,
      profile: readDeviceEqualizerProfile(deviceKey),
    })
    window.addEventListener(storeEvent, refresh)
    window.addEventListener(equalizerSettingsEvent, refresh)
    window.addEventListener(headphoneCorrectionSettingsEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(storeEvent, refresh)
      window.removeEventListener(equalizerSettingsEvent, refresh)
      window.removeEventListener(headphoneCorrectionSettingsEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [deviceKey])

  const updateEqualizer = useCallback(
    (patch: Partial<EqualizerSettings>) => updateEqualizerForDevice(deviceKey, patch),
    [deviceKey],
  )
  const updateHeadphone = useCallback(
    (patch: Partial<HeadphoneCorrectionSettings>) => updateHeadphoneForDevice(deviceKey, patch),
    [deviceKey],
  )

  return {
    equalizer: profile.equalizer,
    headphone: profile.headphone,
    updateEqualizer,
    updateHeadphone,
    deviceKey,
    output,
  }
}

export function useEqualizerProfile(): {
  equalizer: EqualizerSettings
  updateEqualizer: (patch: Partial<EqualizerSettings>) => void
  headphone: HeadphoneCorrectionSettings
  updateHeadphone: (patch: Partial<HeadphoneCorrectionSettings>) => void
  profile: HeadphoneProfile | null
  detectedDevice: string | null
  detectedProfile: HeadphoneProfile | null
  detectedCandidates: HeadphoneProfile[]
  deviceKey: string | null
} {
  const {
    equalizer,
    headphone,
    updateEqualizer,
    updateHeadphone,
    deviceKey,
    output,
  } = useDeviceEqualizerProfile()
  const detectedDevice = output?.name ?? null
  const match = useMemo(
    () => (detectedDevice
      ? matchHeadphoneProfilesForDevice(detectedDevice)
      : { profile: null, candidates: [] }),
    [detectedDevice],
  )
  const detectedProfile = match.profile

  useEffect(() => {
    if (!detectedDevice) return
    if (headphone.profileSource === 'manual') return
    if (detectedProfile) {
      if (headphone.profileId !== detectedProfile.id) {
        updateHeadphone({ profileId: detectedProfile.id, profileSource: 'auto' })
      }
      return
    }
    // A concrete output with no matching model (built-in speakers, generic USB)
    // must not keep applying the previous headphones' curve.
    if (headphone.profileId && headphone.profileSource === 'auto') {
      updateHeadphone({ profileId: null, profileSource: 'auto' })
    }
  }, [detectedDevice, detectedProfile, headphone.profileId, headphone.profileSource, updateHeadphone])

  const profile = headphone.profileId
    ? headphoneProfileById.get(headphone.profileId) ?? null
    : null

  return {
    equalizer,
    updateEqualizer,
    headphone,
    updateHeadphone,
    profile,
    detectedDevice,
    detectedProfile,
    detectedCandidates: match.candidates,
    deviceKey,
  }
}
