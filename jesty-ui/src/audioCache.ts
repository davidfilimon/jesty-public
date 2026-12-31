import { clearImageDisk, readImageFromDisk, removeImageFromDisk, writeImageToDisk } from './imageDisk'

/**
 * Rolling cache for the songs around the one playing: the next six tracks are
 * fetched in the background so skipping starts instantly, and the previous two
 * stay around so going back is just as quick. The window is capped at nine
 * tracks (playing + six ahead + two behind) so a long radio session cannot
 * fill the disk with audio that will never play again. Like the cover cache it
 * lives in memory and in Cache Storage, so it survives a reload.
 */

export const audioPrefetchAhead = 6
export const audioPrefetchBehind = 2

const cacheName = 'jesty-audio'
// Only the number of tracks is capped: a lossless file can be large, and keeping
// those is the listener's choice, so there is no per-track byte limit.
const maxEntries = audioPrefetchAhead + audioPrefetchBehind + 1

const memory = new Map<string, string>()
// Loudness gain travels with the cached audio: the player would otherwise start
// every prefetched track at 0 dB while the first one played normalised.
const gains = new Map<string, number | null>()
const gainsStorageKey = 'jesty-audio-gains'

function readStoredGains(): Record<string, number | null> {
  try {
    return JSON.parse(window.localStorage.getItem(gainsStorageKey) ?? '{}') as Record<string, number | null>
  } catch {
    return {}
  }
}

function writeStoredGain(songId: string, gainDb: number | null): void {
  try {
    const stored = readStoredGains()
    stored[songId] = gainDb
    window.localStorage.setItem(gainsStorageKey, JSON.stringify(stored))
  } catch {
    // Storage can be unavailable; the in-memory map still serves this session.
  }
}
const pending = new Map<string, Promise<string | null>>()
const storing = new Set<string>()
const order: string[] = []
let playingSongId: string | null = null
// Tracks the player currently holds loaded in a deck: the active song and the
// neighbours (previous and prepared next). Evicting one of these would revoke a
// blob URL an <audio> element still points at, which made a skipped track start
// silently from a dead source.
const protectedSongs = new Set<string>()
let prunedDisk = false
// Bumped when the cache is cleared on sign-out so an in-flight load or store
// from the previous account cannot re-insert its entry afterwards.
let cacheEpoch = 0

export function audioCacheGeneration(): number {
  return cacheEpoch
}

function diskKey(songId: string): string {
  return `song:${songId}`
}

function remember(songId: string, url: string) {
  const existing = memory.get(songId)
  if (existing && existing !== url) {
    URL.revokeObjectURL(existing)
  }
  // A concurrent load/store could have queued this id twice; keep one entry so
  // the eviction loop below always makes progress.
  for (let index = order.length - 1; index >= 0; index -= 1) {
    if (order[index] === songId) {
      order.splice(index, 1)
    }
  }
  memory.set(songId, url)
  order.push(songId)
  let guard = order.length + 1
  while (order.length > maxEntries && guard > 0) {
    guard -= 1
    const oldest = order.shift()
    if (!oldest) {
      break
    }

    if (oldest === playingSongId) {
      // Never pull the file out from under the player; try the next one instead.
      order.push(oldest)
      continue
    }

    // Protected tracks include the prepared next deck, whose <audio> already
    // has this URL loaded; revoking it left that deck silent.
    if (protectedSongs.has(oldest)) {
      order.push(oldest)
      continue
    }

    const stale = memory.get(oldest)
    memory.delete(oldest)
    gains.delete(oldest)
    if (stale) {
      URL.revokeObjectURL(stale)
    }
    void removeImageFromDisk(cacheName, diskKey(oldest))
  }
}

async function pruneDisk(): Promise<void> {
  if (prunedDisk) {
    return
  }
  prunedDisk = true
  try {
    const cache = await caches.open(cacheName)
    const requests = await cache.keys()
    let remaining = requests.length
    // Trim only the excess beyond the rolling window. The first store after a
    // reload used to delete everything because the in-memory map was empty.
    for (const request of requests) {
      if (remaining <= maxEntries) {
        return
      }
      const rawKey = request.url.split('/').pop() ?? ''
      const key = decodeURIComponent(rawKey)
      const songId = key.startsWith('song:') ? key.slice('song:'.length) : ''
      if (songId
        && (memory.has(songId) || pending.has(songId) || songId === playingSongId)) {
        continue
      }
      await cache.delete(request)
      remaining -= 1
    }
  } catch {
    // No Cache Storage (or it is full): the in-memory copy still works.
  }
}

/** Tells the cache which track is playing so it is never evicted. */
export function markPlayingSong(songId: string | null): void {
  playingSongId = songId
}

/**
 * Tells the cache which tracks the player has loaded or prepared (the current
 * song and its neighbours) so eviction never revokes one of their blob URLs.
 */
export function setProtectedAudioSongs(songIds: Array<string | null | undefined>): void {
  protectedSongs.clear()
  for (const songId of songIds) {
    if (songId) protectedSongs.add(songId)
  }
}

export function getCachedAudioUrl(songId: string): string | null {
  return memory.get(songId) ?? null
}

/** The ReplayGain value that came with the cached audio, if it was known. */
export function getCachedAudioGain(songId: string): number | null {
  if (gains.has(songId)) return gains.get(songId) ?? null
  const stored = readStoredGains()[songId]
  if (typeof stored === 'number' && Number.isFinite(stored)) {
    gains.set(songId, stored)
    return stored
  }
  return null
}

export function setCachedAudioGain(songId: string, gainDb: number | null | undefined): void {
  const value = typeof gainDb === 'number' && Number.isFinite(gainDb) ? gainDb : null
  gains.set(songId, value)
  writeStoredGain(songId, value)
}

/** Whether a cached blob URL is still alive in memory. */
export function isCachedAudioUrl(url: string): boolean {
  for (const cached of memory.values()) {
    if (cached === url) return true
  }
  return false
}

/** Blob URL for a song, from memory or from the disk cache. */
export function loadCachedAudioUrl(songId: string): Promise<string | null> {
  const cached = memory.get(songId)
  if (cached) {
    return Promise.resolve(cached)
  }

  const existing = pending.get(songId)
  if (existing) {
    return existing
  }

  const epoch = cacheEpoch
  const request = (async () => {
    const blob = await readImageFromDisk(cacheName, diskKey(songId))
    if (epoch !== cacheEpoch) return null
    if (!blob || blob.size === 0) {
      return null
    }

    const url = URL.createObjectURL(blob)
    remember(songId, url)
    return url
  })().finally(() => {
    if (pending.get(songId) === request) pending.delete(songId)
  })

  pending.set(songId, request)
  return request
}

/** Stores a downloaded track, both for this session and for the next one. */
export async function storeCachedAudio(
  songId: string,
  blob: Blob,
  expectedEpoch?: number,
  gainDb?: number | null,
): Promise<void> {
  if (blob.size === 0) {
    return
  }
  if (expectedEpoch !== undefined && expectedEpoch !== cacheEpoch) {
    return
  }

  if (memory.has(songId) || pending.has(songId) || storing.has(songId)) {
    return
  }

  const epoch = cacheEpoch
  storing.add(songId)
  try {
    remember(songId, URL.createObjectURL(blob))
    if (gainDb !== undefined) {
      setCachedAudioGain(songId, gainDb)
    }
    await writeImageToDisk(cacheName, diskKey(songId), blob)
    if (epoch !== cacheEpoch) return
    await pruneDisk()
  } finally {
    storing.delete(songId)
  }
}

export function clearAudioCache(): void {
  cacheEpoch += 1
  for (const url of memory.values()) {
    URL.revokeObjectURL(url)
  }
  memory.clear()
  gains.clear()
  try {
    window.localStorage.removeItem(gainsStorageKey)
  } catch {
    // Ignore unavailable storage.
  }
  order.length = 0
  pending.clear()
  storing.clear()
  protectedSongs.clear()
  playingSongId = null
  prunedDisk = false
  void clearImageDisk(cacheName)
}
