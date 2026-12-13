/**
 * Blob storage for cover art and avatars.
 *
 * Cache Storage keeps the bytes across page reloads (and desktop restarts), so a
 * cover can be painted from disk before the server answers. Browsers only expose
 * it in secure contexts; everywhere else these helpers quietly do nothing and the
 * in-memory caches still avoid refetching.
 */

export function diskKey(key: string): string {
  return `/__jesty-image/${encodeURIComponent(key)}`
}

export async function readImageFromDisk(cacheName: string, key: string): Promise<Blob | null> {
  if (typeof caches === 'undefined') return null
  try {
    const cache = await caches.open(cacheName)
    const response = await cache.match(diskKey(key))
    return response ? await response.blob() : null
  } catch {
    return null
  }
}

export async function writeImageToDisk(cacheName: string, key: string, blob: Blob): Promise<void> {
  if (typeof caches === 'undefined') return
  try {
    const cache = await caches.open(cacheName)
    await cache.put(
      diskKey(key),
      new Response(blob, { headers: { 'Content-Type': blob.type || 'image/jpeg' } }),
    )
  } catch {
    // Quota or a disabled cache: the in-memory copy still avoids a refetch.
  }
}

export async function removeImageFromDisk(cacheName: string, key: string): Promise<void> {
  if (typeof caches === 'undefined') return
  try {
    const cache = await caches.open(cacheName)
    await cache.delete(diskKey(key))
  } catch {
    // Nothing to clean up.
  }
}

/**
 * Like `writeImageToDisk`, but reports failure. Offline audio uses this: a
 * silent no-op would mark a playlist as downloaded while nothing was stored.
 */
export async function writeBlobToDisk(
  cacheName: string,
  key: string,
  blob: Blob,
  contentType: string,
): Promise<void> {
  if (typeof caches === 'undefined') {
    throw new Error('This browser does not expose offline storage.')
  }
  const cache = await caches.open(cacheName)
  await cache.put(
    diskKey(key),
    new Response(blob, { headers: { 'Content-Type': contentType } }),
  )
}

export async function clearImageDisk(cacheName: string): Promise<void> {
  if (typeof caches === 'undefined') return
  try {
    await caches.delete(cacheName)
  } catch {
    // Nothing to clean up.
  }
}
