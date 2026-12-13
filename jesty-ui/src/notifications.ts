import { useCallback, useEffect, useState } from 'react'
import {
  getReleaseNotifications,
  getReleaseSeen,
  markReleaseSeen,
  type ReleaseNotification,
  type WithAccessToken,
} from './api'
import { currentServerKey } from './offline'

const storagePrefix = 'jesty-releases-seen-v1:'

function storageKey(server: string, userId: string): string {
  return `${storagePrefix}${server}|${userId}`
}

/**
 * The locally cached day the bell was last opened. It lets the badge render
 * before the server answers; the server's shared marker then replaces it.
 */
export function readReleasesSeen(server: string, userId: string): string | null {
  try {
    return localStorage.getItem(storageKey(server, userId))
  } catch {
    return null
  }
}

/** Writes (or clears) the local fast-path copy of the shared marker. */
function persistReleasesSeen(server: string, userId: string, date: string | null): void {
  try {
    if (date === null) {
      localStorage.removeItem(storageKey(server, userId))
    } else {
      localStorage.setItem(storageKey(server, userId), date)
    }
  } catch {
    // Private mode: the server still holds the marker.
  }
}

/** Releases dated after the last visit; an undated release never counts as unread. */
export function unreadReleaseCount(
  releases: ReleaseNotification[],
  seen: string | null,
): number {
  return releases.filter((release) => release.releaseDate !== null
    && (seen === null || release.releaseDate > seen)).length
}

const dateFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
})

/** "2026-12-09" as "9 Dec 2026", without letting the browser shift the day. */
export function formatReleaseDate(value: string): string {
  const [year, month, day] = value.split('-').map(Number)
  if (!year || !month || !day) return value
  return dateFormat.format(new Date(year, month - 1, day))
}

/**
 * Polls the server for new releases while the app is open. The server does the
 * Deezer check once a day in the background, so a poll is a cheap cache read.
 * The "seen" marker lives on the server too, so a badge cleared on the phone is
 * cleared here as well.
 */
export function useReleaseNotifications(userId: string, withAccessToken: WithAccessToken) {
  const server = currentServerKey()
  const [releases, setReleases] = useState<ReleaseNotification[]>([])
  const [loading, setLoading] = useState(true)
  // Start from the local copy so the badge is right before the server answers,
  // then replace it with the shared marker from any device.
  const [seen, setSeen] = useState<string | null>(
    () => readReleasesSeen(server, userId),
  )

  useEffect(() => {
    let active = true
    const load = async () => {
      try {
        const [items, state] = await Promise.all([
          withAccessToken((accessToken) => getReleaseNotifications(accessToken)),
          withAccessToken((accessToken) => getReleaseSeen(accessToken)),
        ])
        if (!active) return
        setReleases(Array.isArray(items) ? items : [])
        const date = state?.seenDate ?? null
        setSeen(date)
        persistReleasesSeen(server, userId, date)
      } catch {
        // The bell stays quiet; the next poll retries.
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') void load()
    }, 30 * 60_000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [withAccessToken, server, userId])

  const markSeen = useCallback(() => {
    const today = new Date().toISOString().slice(0, 10)
    // Clear the local badge at once and never move the marker backwards.
    setSeen((current) => (current && current > today ? current : today))
    persistReleasesSeen(server, userId, today)
    // Fire-and-forget: the other devices pick the shared marker up on their poll.
    void withAccessToken((accessToken) => markReleaseSeen(accessToken, today)).catch(() => {})
  }, [server, userId, withAccessToken])

  return {
    releases,
    loading,
    seen,
    unread: unreadReleaseCount(releases, seen),
    markSeen,
  }
}
