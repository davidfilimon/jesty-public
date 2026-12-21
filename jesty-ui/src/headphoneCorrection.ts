import { useCallback, useEffect, useMemo, useState } from 'react'
import { desktopBridgeAvailable, desktopBridgeHeaders } from './desktopBridge'
import {
  headphoneProfileById,
  headphoneProfiles,
  type HeadphoneProfile,
} from './headphoneProfiles'

export type HeadphoneProfileSource = 'auto' | 'manual'

export interface HeadphoneCorrectionSettings {
  enabled: boolean
  profileId: string | null
  profileSource: HeadphoneProfileSource
}

export const defaultHeadphoneCorrectionSettings: HeadphoneCorrectionSettings = {
  enabled: false,
  profileId: null,
  profileSource: 'auto',
}

const settingsKey = 'jesty-headphone-correction'
const settingsEvent = 'jesty-headphone-correction'

function normalize(value: unknown): HeadphoneCorrectionSettings {
  if (!value || typeof value !== 'object') return { ...defaultHeadphoneCorrectionSettings }
  const raw = value as Partial<Record<keyof HeadphoneCorrectionSettings, unknown>>
  const profileId = typeof raw.profileId === 'string' && headphoneProfileById.has(raw.profileId)
    ? raw.profileId
    : null
  return {
    // A removed/renamed profile must not leave the correction silently stuck on.
    enabled: profileId !== null && raw.enabled === true,
    profileId,
    profileSource: raw.profileSource === 'manual' ? 'manual' : 'auto',
  }
}

export function readHeadphoneCorrectionSettings(): HeadphoneCorrectionSettings {
  try {
    const raw = localStorage.getItem(settingsKey)
    return raw ? normalize(JSON.parse(raw)) : { ...defaultHeadphoneCorrectionSettings }
  } catch {
    return { ...defaultHeadphoneCorrectionSettings }
  }
}

export function writeHeadphoneCorrectionSettings(settings: HeadphoneCorrectionSettings): void {
  try {
    localStorage.setItem(settingsKey, JSON.stringify(normalize(settings)))
  } catch {
    // Storage can be unavailable (private mode); the change lasts for the session.
  }
  window.dispatchEvent(new Event(settingsEvent))
}

export function useHeadphoneCorrectionSettings(): [
  HeadphoneCorrectionSettings,
  (patch: Partial<HeadphoneCorrectionSettings>) => void,
] {
  const [settings, setSettings] = useState(readHeadphoneCorrectionSettings)

  useEffect(() => {
    const refresh = () => setSettings(readHeadphoneCorrectionSettings())
    window.addEventListener(settingsEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(settingsEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [])

  const update = useCallback((patch: Partial<HeadphoneCorrectionSettings>) => {
    writeHeadphoneCorrectionSettings({ ...readHeadphoneCorrectionSettings(), ...patch })
  }, [])

  return [settings, update]
}

/**
 * Detection state is shared between the playback screen (so a detected profile
 * applies without opening Settings) and the equalizer card (to show the current
 * output and offer the detected model).
 */
const deviceListeners = new Set<() => void>()
let currentDevice: string | null = null
let deviceFetchInFlight = false
let deviceTimer: number | null = null
let deviceGeneration = 0

function notifyDevice(): void {
  for (const listener of deviceListeners) listener()
}

async function refreshAudioOutput(): Promise<void> {
  if (!desktopBridgeAvailable() || deviceFetchInFlight) return
  const generation = deviceGeneration
  deviceFetchInFlight = true
  try {
    const response = await fetch('/__audio/output', {
      cache: 'no-store',
      headers: desktopBridgeHeaders(),
    })
    if (!response.ok || generation !== deviceGeneration) return
    const payload = await response.json() as { name?: unknown } | null
    if (generation !== deviceGeneration) return
    const name = typeof payload?.name === 'string' && payload.name.trim()
      ? payload.name.trim()
      : null
    if (name !== currentDevice) {
      currentDevice = name
      notifyDevice()
    }
  } catch {
    // The bridge is absent or an older shell does not expose /__audio/output.
  } finally {
    deviceFetchInFlight = false
  }
}

function handleDeviceFocus(): void {
  void refreshAudioOutput()
}

function handleDeviceVisibility(): void {
  if (document.visibilityState === 'visible') void refreshAudioOutput()
}

export function useAudioOutputDevice(): string | null {
  const [device, setDevice] = useState(currentDevice)

  useEffect(() => {
    if (!desktopBridgeAvailable()) return
    const listener = () => setDevice(currentDevice)
    deviceListeners.add(listener)
    listener()
    void refreshAudioOutput()
    if (deviceListeners.size === 1) {
      deviceTimer = window.setInterval(() => void refreshAudioOutput(), 5000)
      window.addEventListener('focus', handleDeviceFocus)
      document.addEventListener('visibilitychange', handleDeviceVisibility)
    }
    return () => {
      deviceListeners.delete(listener)
      if (deviceListeners.size === 0) {
        if (deviceTimer !== null) {
          window.clearInterval(deviceTimer)
          deviceTimer = null
        }
        window.removeEventListener('focus', handleDeviceFocus)
        document.removeEventListener('visibilitychange', handleDeviceVisibility)
        deviceGeneration += 1
        deviceFetchInFlight = false
        currentDevice = null
      }
    }
  }, [])

  return device
}

const brandTokens = new Set([
  '1more', '64', '7hz', 'abyss', 'adam', 'advanced', 'aiaiai', 'akg', 'amazon',
  'anker', 'apple', 'astro', 'audio', 'audioquest', 'audeze', 'aune', 'bang',
  'beats', 'beyerdynamic', 'blon', 'bose', 'bowers', 'brainwavz', 'campfire',
  'creative', 'dan', 'clark', 'drop', 'dunu', 'epos', 'etymotic', 'fiio',
  'final', 'focal', 'fostex', 'grado', 'hifiman', 'huawei', 'hyperx', 'jabra',
  'jaybird', 'jbl', 'koss', 'kz', 'lg', 'logitech', 'marshall', 'massdrop',
  'mee', 'meze', 'microsoft', 'moondrop', 'motorola', 'noble', 'olufsen',
  'onkyo', 'oppo', 'panasonic', 'philips', 'pioneer', 'plantronics', 'qdc',
  'razer', 'samsung', 'sennheiser', 'shure', 'skullcandy', 'sony',
  'soundmagic', 'status', 'steelseries', 'superlux', 'tanchjim', 'technica',
  'technics', 'thieaudio', 'tin', 'topping', 'truthear', 'ultimate', 'verum',
  'westone', 'wilkins', 'xiaomi', 'yamaha', 'zmf',
])

const genericTokens = new Set([
  'audio', 'bluetooth', 'earbud', 'earbuds', 'earphone', 'earphones',
  'generation', 'gen', 'headphone', 'headphones', 'headset', 'headsets',
  'speaker', 'speakers', 'stereo', 'usb', 'wired', 'wireless',
])

const ordinalTokens: Record<string, string> = {
  '1st': '1',
  '2nd': '2',
  '3rd': '3',
  '4th': '4',
}

function tokenize(value: string): string[] {
  let text = value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
  // Drop possessive owner labels such as "David's AirPods Pro".
  text = text.replace(/['’]s\b/g, ' ')
  // Normalise ordinals before splitting digit/letter boundaries.
  text = text.replace(/\b(1st|2nd|3rd|4th)\b/g, (match) => ordinalTokens[match] ?? match)
  // Keep model suffixes consistent: "Pro2" and "Pro 2", "WH-1000XM5" and
  // "WH1000XM5" should all produce the same tokens.
  text = text.replace(/([a-z])(\d)/g, '$1 $2').replace(/(\d)([a-z])/g, '$1 $2')
  const tokens: string[] = []
  for (const raw of text.replace(/[^a-z0-9]+/g, ' ').trim().split(/\s+/)) {
    if (!raw) continue
    const token = ordinalTokens[raw] ?? raw
    if (genericTokens.has(token)) continue
    tokens.push(token)
  }
  return tokens
}

function stripParenthetical(value: string): string {
  return value.replace(/\s*\([^)]*\)\s*/g, ' ').trim()
}

function scoreTokenSets(device: Set<string>, profile: Set<string>): number {
  if (device.size === 0 || profile.size === 0) return 0
  let common = 0
  for (const token of profile) {
    if (device.has(token)) common += 1
  }
  if (common === 0) return 0
  if (common === profile.size && common === device.size) return 100
  // A single generic token (e.g. "Pro") is too weak to identify headphones,
  // but a distinctive family token such as "AirPods" still identifies the
  // model family when the OS adds an owner nickname.
  if (common < 2) {
    if (common === 1 && profile.size === 1) {
      const [token] = profile
      if (token.length >= 4) return 60
    }
    return 0
  }
  if (common === profile.size) return 90 - (device.size - profile.size) * 2
  if (common === device.size) return 80 - (profile.size - device.size) * 3
  const union = device.size + profile.size - common
  const jaccard = common / union
  if (common >= 2 && jaccard >= 0.75) return 50 + Math.round(jaccard * 20)
  return 0
}

export interface HeadphoneDeviceMatch {
  /** Present only when a single model clearly wins. */
  profile: HeadphoneProfile | null
  /** Top-scoring models when the output name is ambiguous (e.g. generations). */
  candidates: HeadphoneProfile[]
}

/**
 * Ranks the closest model(s) for an OS output device name. Matching ignores
 * brand prefixes, the user's device nickname and parenthetical variant notes,
 * but demands more than one shared token unless the names are identical.
 */
export function matchHeadphoneProfilesForDevice(deviceName: string): HeadphoneDeviceMatch {
  const deviceFull = tokenize(deviceName)
  if (deviceFull.length === 0) return { profile: null, candidates: [] }
  const deviceCore = deviceFull.filter((token) => !brandTokens.has(token))
  const deviceSets = [new Set(deviceFull), new Set(deviceCore)]
    .filter((set) => set.size > 0)

  let bestScore = 0
  let top: HeadphoneProfile[] = []
  for (const profile of headphoneProfiles) {
    const fullTokens = tokenize(profile.name)
    const baseTokens = tokenize(stripParenthetical(profile.name))
    const variants: Array<{ tokens: string[]; penalty: number }> = [
      { tokens: fullTokens, penalty: 0 },
    ]
    if (baseTokens.join(' ') !== fullTokens.join(' ')) {
      variants.push({ tokens: baseTokens, penalty: 5 })
    }
    for (const variant of variants) {
      const sets = [
        new Set(variant.tokens),
        new Set(variant.tokens.filter((token) => !brandTokens.has(token))),
      ].filter((set) => set.size > 0)
      for (const deviceSet of deviceSets) {
        for (const profileSet of sets) {
          const score = scoreTokenSets(deviceSet, profileSet) - variant.penalty
          if (score <= 0) continue
          if (score > bestScore) {
            bestScore = score
            top = [profile]
          } else if (score === bestScore && !top.some((item) => item.id === profile.id)) {
            top.push(profile)
          }
        }
      }
    }
  }
  if (bestScore <= 0) return { profile: null, candidates: [] }
  // Equal best scores usually mean the OS name omits the generation or variant
  // (e.g. "AirPods" could be gen 1, 2 or 3). Let the user pick rather than
  // silently applying a different model's curve.
  if (top.length === 1) return { profile: top[0], candidates: [] }
  return { profile: null, candidates: top }
}

/** The unique best match, or null when the output name is ambiguous/unknown. */
export function findHeadphoneProfileForDevice(deviceName: string): HeadphoneProfile | null {
  return matchHeadphoneProfilesForDevice(deviceName).profile
}

function compactSearchText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/['’]s\b/g, '')
    .replace(/[^a-z0-9]+/g, '')
}

/** All profiles matching every compacted search term, in alphabetical order. */
export function filterHeadphoneProfiles(query: string): HeadphoneProfile[] {
  const terms = query
    .trim()
    .split(/\s+/)
    .map(compactSearchText)
    .filter(Boolean)
  if (terms.length === 0) return [...headphoneProfiles]
  return headphoneProfiles.filter((profile) => {
    const haystack = compactSearchText(`${profile.name} ${profile.type}`)
    return terms.every((term) => haystack.includes(term))
  })
}

export function useHeadphoneCorrection(): {
  settings: HeadphoneCorrectionSettings
  update: (patch: Partial<HeadphoneCorrectionSettings>) => void
  profile: HeadphoneProfile | null
  detectedDevice: string | null
  detectedProfile: HeadphoneProfile | null
  detectedCandidates: HeadphoneProfile[]
} {
  const [settings, update] = useHeadphoneCorrectionSettings()
  const detectedDevice = useAudioOutputDevice()
  const match = useMemo(
    () => (detectedDevice
      ? matchHeadphoneProfilesForDevice(detectedDevice)
      : { profile: null, candidates: [] }),
    [detectedDevice],
  )
  const detectedProfile = match.profile

  useEffect(() => {
    if (!detectedDevice) return
    if (settings.profileSource === 'manual') return
    if (detectedProfile) {
      if (settings.profileId !== detectedProfile.id) {
        update({ profileId: detectedProfile.id, profileSource: 'auto' })
      }
      return
    }
    // A concrete output with no matching model (built-in speakers, generic USB)
    // must not keep applying the previous headphones' curve.
    if (settings.profileId && settings.profileSource === 'auto') {
      update({ profileId: null, profileSource: 'auto' })
    }
  }, [detectedDevice, detectedProfile, settings.profileId, settings.profileSource, update])

  const profile = settings.profileId
    ? headphoneProfileById.get(settings.profileId) ?? null
    : null

  return {
    settings,
    update,
    profile,
    detectedDevice,
    detectedProfile,
    detectedCandidates: match.candidates,
  }
}
