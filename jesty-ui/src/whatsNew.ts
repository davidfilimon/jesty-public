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
    title: 'Smart playlists that follow your rules',
    detail: 'Create your own smart playlists from genres, languages, artists, years, ratings and liked or unplayed filters. Rules are evaluated live as your library changes.',
  },
  {
    icon: 'music',
    title: 'Daily mixes and your taste',
    detail: 'Pick the genres, scenes and artists you want on first launch or later in Profile. Home now builds fresh Daily mixes every day from what you actually listen to.',
  },
  {
    icon: 'users',
    title: 'Synced playlists that tidy up',
    detail: 'Playlists added from a synced server now leave the “From your synced server” list once they are copied into your library, on every client.',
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
