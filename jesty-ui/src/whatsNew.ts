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
    icon: 'music',
    title: 'Show your music on Discord',
    detail: 'Desktop can show what you are listening to on Discord, including the album cover, with track, artist and progress. Toggle it in Playback settings.',
  },
  {
    icon: 'keyboard',
    title: 'Shortcuts that work everywhere',
    detail: 'Your playback shortcuts now work even when Jesty is in the background or minimized, and the mini player panels flip upward near the bottom of the screen.',
  },
  {
    icon: 'party',
    title: 'Listening parties in sync',
    detail: 'Network delay compensation keeps guests closer to the host, and leaving a party now works reliably on every device.',
  },
  {
    icon: 'search',
    title: 'Smoother Home on iPhone',
    detail: 'Home search now runs off the main thread, so typing and scrolling stay responsive.',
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
