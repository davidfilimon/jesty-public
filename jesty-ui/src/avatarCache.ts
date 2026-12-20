import { getAvatar } from './api'
import { clearImageDisk, readImageFromDisk, removeImageFromDisk, writeImageToDisk } from './imageDisk'

// Avatars are fetched once per user and shared across the app through this cache.
// Entries expire quickly so a photo changed from another device shows up here.
// The last copy is also kept on disk, so a reload paints the photo immediately.
type Entry = { url: string | null; at: number }
const cache = new Map<string, Entry>()
const pending = new Map<string, Promise<string | null>>()
const listeners = new Set<() => void>()
const ttlMs = 300_000
// Users without a photo are common; remember the miss so every render does
// not fire another 404 request.
const missTtlMs = 120_000
const diskCacheName = 'jesty-avatars'
let version = 0
// Bumped on sign-out / clear so an in-flight avatar fetch from the previous
// account cannot repopulate the cache or disk after it was wiped.
let cacheEpoch = 0
const userEpochs = new Map<string, number>()

function emit() {
  version += 1
  for (const listener of listeners) listener()
}

function diskKey(userId: string) {
  return `avatar:${userId}`
}

export function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

export function getSnapshot() {
  return version
}

export function getCachedAvatar(userId: string): string | null {
  return cache.get(userId)?.url ?? null
}

/** Re-runs the avatar loaders without dropping the currently shown images. */
export function refreshAvatars(): void {
  emit()
}

/** Drops a cached avatar (or all of them) so the next render refetches it. */
export function clearAvatarCache(userId?: string): void {
  if (userId) {
    userEpochs.set(userId, (userEpochs.get(userId) ?? 0) + 1)
    const entry = cache.get(userId)
    if (entry?.url) URL.revokeObjectURL(entry.url)
    cache.delete(userId)
    pending.delete(userId)
    void removeImageFromDisk(diskCacheName, diskKey(userId))
  } else {
    cacheEpoch += 1
    userEpochs.clear()
    for (const entry of cache.values()) if (entry.url) URL.revokeObjectURL(entry.url)
    cache.clear()
    pending.clear()
    // Sign-out must not leave the previous account's photos cached on disk.
    void clearImageDisk(diskCacheName)
  }
  emit()
}

export function loadAvatar(accessToken: string, userId: string): Promise<string | null> {
  const cached = cache.get(userId)
  const ttl = cached && cached.url === null ? missTtlMs : ttlMs
  if (cached && Date.now() - cached.at <= ttl) return Promise.resolve(cached.url)
  const existing = pending.get(userId)
  if (existing) return existing

  const epoch = cacheEpoch
  const userEpoch = userEpochs.get(userId) ?? 0
  const isStale = () => epoch !== cacheEpoch || (userEpochs.get(userId) ?? 0) !== userEpoch
  const request = (async () => {
    const key = diskKey(userId)

    if (!cached) {
      // Show the photo from the previous session before the server answers.
      const stored = await readImageFromDisk(diskCacheName, key)
      if (isStale()) return null
      if (stored) {
        const url = URL.createObjectURL(stored)
        cache.set(userId, { url, at: Date.now() })
        emit()
      }
    }

    try {
      const blob = await getAvatar(accessToken, userId)
      if (isStale()) return null
      const url = blob ? URL.createObjectURL(blob) : null
      if (blob) void writeImageToDisk(diskCacheName, key, blob)
      const previous = cache.get(userId)?.url ?? null
      cache.set(userId, { url, at: Date.now() })
      // Keep the old object URL alive briefly so the <img> doesn't flash empty
      // while React swaps to the freshly fetched photo.
      if (previous && previous !== url) window.setTimeout(() => URL.revokeObjectURL(previous), 2000)
      emit()
      return url
    } catch {
      return isStale() ? null : cache.get(userId)?.url ?? null
    }
  })().finally(() => {
    if (pending.get(userId) === request) pending.delete(userId)
  })

  pending.set(userId, request)
  return request
}
