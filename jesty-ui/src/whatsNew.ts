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
    icon: 'sparkles',
    title: 'Recommendations that learn your mood',
    detail: 'Jesty follows what you play now, keeps scenes like Romanian and Latin together, and never brings back hidden artists.',
  },
  {
    icon: 'shuffle',
    title: 'Smoother crossfade',
    detail: 'The next track takes over as soon as the blend starts. Skip during the fade and it moves straight to the one after.',
  },
  {
    icon: 'search',
    title: 'Faster search on mobile',
    detail: 'Instant results even when your library has thousands of songs.',
  },
  {
    icon: 'trash',
    title: 'Clean up from albums',
    detail: 'Long-press a song on your phone or right-click it on desktop to delete it.',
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
