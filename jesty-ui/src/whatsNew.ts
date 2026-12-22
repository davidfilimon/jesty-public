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
    icon: 'library',
    title: 'Big libraries stay light',
    detail: 'Once a library grows past the threshold, browsing and search page on the server instead of loading every song into memory. Enabled on web, desktop, iPhone and Android.',
  },
  {
    icon: 'sparkles',
    title: 'Your taste, one step at a time',
    detail: 'Onboarding and Profile now walk through genres, languages and artists one screen at a time with Next and Back, and Your taste sits at the top of Account.',
  },
  {
    icon: 'devices',
    title: 'Full names for every scene',
    detail: 'Your taste and the Home origin filter now show full country and language names instead of two-letter codes.',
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
