import { getClientVersion } from './desktopUpdate'
import type { IconName } from './Icon'

export interface WhatsNewFeature {
  icon: IconName
  title: string
  detail: string
}

/** Shown once per installed client version after an update. */
export const whatsNewFeatures: WhatsNewFeature[] = [
  {
    icon: 'queue',
    title: 'Mini player on desktop',
    detail: 'Keep Jesty above your apps with its own small window: artwork, queue, lyrics, listening party and volume. Press F6 to show or hide it.',
  },
  {
    icon: 'keyboard',
    title: 'Your own shortcuts',
    detail: 'Pick keys for play/pause, next, previous and volume in Settings, with 2% volume steps you can hold down.',
  },
  {
    icon: 'trash',
    title: 'Library edits that stick',
    detail: 'Scans and metadata lookups no longer block or overwrite saving edits and deleting songs.',
  },
  {
    icon: 'sparkles',
    title: 'Recommendations that learn your mood',
    detail: 'Jesty follows what you play now, keeps scenes like Romanian and Latin together, and never brings back hidden artists.',
  },
]

const seenVersionKey = 'jesty-whats-new-seen-version'

function normalizeVersion(value: string | null | undefined): string | null {
  const cleaned = value?.trim().replace(/^v/i, '')
  if (!cleaned || cleaned === '0.0.0') return null
  return cleaned
}

/**
 * The running client build: the desktop shell answers with its package version,
 * while the packaged web build carries the release tag embedded at build time.
 */
export async function resolveClientVersion(isDesktop: boolean): Promise<string | null> {
  if (isDesktop) {
    const desktopVersion = await getClientVersion()
    const normalized = normalizeVersion(desktopVersion)
    if (normalized) return normalized
  }
  return normalizeVersion(typeof __APP_VERSION__ === 'string' ? __APP_VERSION__ : null)
}

/** Returns the version to announce, or null when this build was already seen. */
export function pendingWhatsNewVersion(version: string | null): string | null {
  if (!version) return null
  try {
    const seen = window.localStorage.getItem(seenVersionKey)
    return seen === version ? null : version
  } catch {
    return null
  }
}

export function markWhatsNewSeen(version: string): void {
  try {
    window.localStorage.setItem(seenVersionKey, version)
  } catch {
    // A browser with storage disabled should not break the dialog.
  }
}
