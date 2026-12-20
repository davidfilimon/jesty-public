import { getCollectionCover, getMessagePlaylistCover, getPlaylistCover, getSongCover, getUserPlaylistCover } from './api'
import type { CollectionCoverScope } from './api'
import { clearImageDisk, readImageFromDisk, writeImageToDisk } from './imageDisk'

/**
 * Shared, disk-backed cache for cover art.
 *
 * Each `<CoverArt>` used to fetch its own blob and revoke it on unmount, so
 * scrolling or switching views refetched the same images and flashed the
 * placeholder. One entry now serves every component, survives navigation and,
 * where the browser supports Cache Storage, survives a reload too.
 */

const memory = new Map<string, string>()
const mediaArtwork = new Map<string, string>()
const pending = new Map<string, Promise<string | null>>()
const mediaArtworkPending = new Map<string, Promise<string | null>>()
const misses = new Map<string, number>()
const order: string[] = []
const maxEntries = 400
const missTtlMs = 60_000
const diskCacheName = 'jesty-covers'
let songCoverEpoch = 0
// Bumped on sign-out/invalidate so a request that started before the clear
// cannot write the previous account's artwork back into the empty cache.
let cacheEpoch = 0

export function getCachedCover(key: string): string | null {
  return memory.get(key) ?? null
}

export function getCachedMediaArtwork(key: string): string | null {
  return mediaArtwork.get(key) ?? null
}

function remember(key: string, url: string) {
  memory.set(key, url)
  misses.delete(key)
  order.push(key)
  while (order.length > maxEntries) {
    const oldest = order.shift()
    if (!oldest) break
    const stale = memory.get(oldest)
    memory.delete(oldest)
    mediaArtwork.delete(oldest)
    // Give an <img> that is still on screen time to keep its decoded frame.
    if (stale) window.setTimeout(() => URL.revokeObjectURL(stale), 30_000)
  }
}

function isRecentMiss(key: string): boolean {
  const missedAt = misses.get(key)
  if (missedAt === undefined) return false
  if (Date.now() - missedAt < missTtlMs) return true
  misses.delete(key)
  return false
}

function blobToDataUrl(blob: Blob): Promise<string | null> {
  return new Promise((resolve) => {
    const reader = new FileReader()
    reader.onload = () => resolve(typeof reader.result === 'string' ? reader.result : null)
    reader.onerror = () => resolve(null)
    reader.readAsDataURL(blob)
  })
}

async function toMediaDataUrl(blob: Blob): Promise<string | null> {
  // Re-encode whenever the platform can decode the image: it keeps the data URL
  // small, caps the long edge at 512px and guarantees the JPEG type that
  // `setMediaSessionTrack` declares to the OS.
  if (typeof createImageBitmap === 'function' && typeof document !== 'undefined') {
    try {
      const bitmap = await createImageBitmap(blob)
      const scale = Math.min(1, 512 / Math.max(bitmap.width, bitmap.height))
      const width = Math.max(1, Math.round(bitmap.width * scale))
      const height = Math.max(1, Math.round(bitmap.height * scale))
      const canvas = document.createElement('canvas')
      canvas.width = width
      canvas.height = height
      const context = canvas.getContext('2d')
      if (context) {
        context.drawImage(bitmap, 0, 0, width, height)
        if (typeof bitmap.close === 'function') bitmap.close()
        return canvas.toDataURL('image/jpeg', 0.85)
      }
      if (typeof bitmap.close === 'function') bitmap.close()
    } catch {
      // Fall back to the raw blob data URL below.
    }
  }
  return blobToDataUrl(blob)
}

export function loadCover(
  key: string,
  fetcher: (signal: AbortSignal) => Promise<Blob | null>,
  options: { force?: boolean } = {},
): Promise<string | null> {
  const cached = memory.get(key)
  if (cached) return Promise.resolve(cached)
  const existing = pending.get(key)
  if (existing) return existing

  const controller = new AbortController()
  const epoch = cacheEpoch
  const request = (async () => {
    // The disk copy is proof that the artwork exists. Check it before the recent
    // miss, because a miss recorded before the cover was written (or before the
    // metadata job stored it) must not hide a cover that is already downloaded.
    const stored = await readImageFromDisk(diskCacheName, `cover:${key}`)
    if (epoch !== cacheEpoch) return null
    if (stored) {
      const url = URL.createObjectURL(stored)
      remember(key, url)
      return url
    }

    if (!options.force && isRecentMiss(key)) return null

    try {
      const blob = await fetcher(controller.signal)
      if (epoch !== cacheEpoch) return null
      if (!blob) {
        misses.set(key, Date.now())
        return null
      }
      void writeImageToDisk(diskCacheName, `cover:${key}`, blob)
      const url = URL.createObjectURL(blob)
      remember(key, url)
      return url
    } catch {
      return null
    }
  })().finally(() => {
    if (pending.get(key) === request) pending.delete(key)
  })

  pending.set(key, request)
  return request
}

export const coverKeys = {
  // The epoch is part of the key so a mounted <CoverArt> notices that the
  // artwork may have changed and asks the server again by itself.
  song: (songId: string) => `song:${songId}:${songCoverEpoch}`,
  playlist: (playlistId: string, revision: number, ownerUserId?: string) =>
    `playlist:${ownerUserId ?? 'me'}:${playlistId}:${revision}`,
  messagePlaylist: (messageId: string) => `message-playlist:${messageId}`,
  collection: (scope: CollectionCoverScope, revision: number) =>
    `collection:${scope}:${revision}`,
}

export function loadSongCover(
  accessToken: string,
  songId: string,
  options: { force?: boolean } = {},
): Promise<string | null> {
  return loadCover(
    coverKeys.song(songId),
    (signal) => getSongCover(accessToken, songId, signal),
    options,
  )
}

/**
 * Resolves a self-contained `data:` URL for OS Media Session / notch artwork so
 * WKWebView never has to re-fetch a remote ticket URL on every track change.
 */
export function loadMediaArtwork(accessToken: string, songId: string): Promise<string | null> {
  const key = coverKeys.song(songId)
  const cached = mediaArtwork.get(key)
  if (cached) return Promise.resolve(cached)
  const existing = mediaArtworkPending.get(key)
  if (existing) return existing

  const epoch = cacheEpoch
  const request = (async () => {
    // The track is starting now, so ask the server even when a recent miss said
    // there was no cover: the metadata job may have stored one since.
    const coverUrl = await loadSongCover(accessToken, songId, { force: true })
    if (!coverUrl || epoch !== cacheEpoch) return null
    try {
      const blob = await fetch(coverUrl).then((response) => response.blob())
      if (epoch !== cacheEpoch) return null
      const dataUrl = await toMediaDataUrl(blob)
      if (epoch !== cacheEpoch) return null
      if (dataUrl) mediaArtwork.set(key, dataUrl)
      return dataUrl
    } catch {
      return null
    }
  })().finally(() => {
    if (mediaArtworkPending.get(key) === request) mediaArtworkPending.delete(key)
  })

  mediaArtworkPending.set(key, request)
  return request
}

export function loadPlaylistCover(
  accessToken: string,
  playlistId: string,
  revision: number,
  ownerUserId?: string,
): Promise<string | null> {
  return loadCover(
    coverKeys.playlist(playlistId, revision, ownerUserId),
    (signal) => ownerUserId
      ? getUserPlaylistCover(accessToken, ownerUserId, playlistId, signal)
      : getPlaylistCover(accessToken, playlistId, signal),
  )
}

/** A shared playlist's own cover, keyed by the message that carries it. */
export function loadMessagePlaylistCover(
  accessToken: string,
  messageId: string,
): Promise<string | null> {
  return loadCover(
    coverKeys.messagePlaylist(messageId),
    (signal) => getMessagePlaylistCover(accessToken, messageId, signal),
  )
}

export function loadCollectionCover(
  accessToken: string,
  scope: CollectionCoverScope,
  revision: number,
): Promise<string | null> {
  return loadCover(
    coverKeys.collection(scope, revision),
    (signal) => getCollectionCover(accessToken, scope, signal),
  )
}

/** Drops every cached cover. Used by tests and on sign-out. */
export function clearCovers(): void {
  cacheEpoch += 1
  for (const url of memory.values()) URL.revokeObjectURL(url)
  memory.clear()
  mediaArtwork.clear()
  order.length = 0
  misses.clear()
  pending.clear()
  mediaArtworkPending.clear()
  void clearImageDisk(diskCacheName)
}

/**
 * The metadata job can add or replace album artwork. Covers live in a
 * persistent disk cache keyed by song id, so without bumping the epoch an
 * already-loaded cover would never be fetched again, not even across restarts.
 */
export function invalidateCovers(): void {
  songCoverEpoch += 1
  clearCovers()
}
