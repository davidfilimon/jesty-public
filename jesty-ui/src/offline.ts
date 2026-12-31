import { readImageFromDisk, removeImageFromDisk, writeBlobToDisk } from './imageDisk'
import { getServerUrl } from './serverUrl'
import type { PlaylistDetails, PlaylistSummary, Song } from './api'

/**
 * Playlist downloads that stay on this device.
 *
 * Only playlists can be kept offline. The playlist itself (titles, artists and
 * the order of its songs) lives in localStorage, while the audio goes to one of
 * two places:
 *
 * - the packaged desktop shell writes real files to a folder the user picks in
 *   Profile and streams them back from `/__offline/*`;
 * - browsers and the phone web app store the blobs in Cache Storage, which the
 *   browser keeps for us.
 */

const metaKey = 'jesty-offline-v1'
const audioCacheName = 'jesty-offline-audio'

export interface OfflinePlaylist {
  userId?: string
  server: string
  id: string
  name: string
  updatedAt: string
  savedAt: string
  hasCover?: boolean
  ownerUsername?: string | null
  songs: Song[]
}

export interface OfflineStorageInfo {
  configurable: boolean
  location: string | null
  defaultLocation: string | null
}

interface OfflineDocument {
  playlists: Record<string, OfflinePlaylist>
}

const memoryUrls = new Map<string, string>()
const offlineGains = new Map<string, number | null>()
const offlineGainsStorageKey = 'jesty-offline-gains'
let offlineAccountId: string | null = readStoredAccountId()

/** Explicit account/server scope for a download or its rollback. */
export interface OfflineScope {
  account: string | null
  server: string
}

/** Keeps downloaded playlists private to the signed-in account on this browser. */
export function setOfflineAccount(userId: string | null): void {
  offlineAccountId = userId?.trim() || null
}

function readStoredAccountId(): string | null {
  if (typeof window === 'undefined') return null
  try {
    const raw = localStorage.getItem('jesty-session') ?? sessionStorage.getItem('jesty-session')
    if (!raw) return null
    const parsed = JSON.parse(raw) as { userId?: unknown }
    return typeof parsed.userId === 'string' && parsed.userId.trim()
      ? parsed.userId.trim()
      : null
  } catch {
    return null
  }
}

function currentAccountId(): string | null {
  return offlineAccountId
}

interface DesktopWindow extends Window {
  __JESTY_OFFLINE_TOKEN__?: string
}

function offlineToken(): string | null {
  if (typeof window === 'undefined') return null
  const token = (window as DesktopWindow).__JESTY_OFFLINE_TOKEN__
  return typeof token === 'string' && token.trim() ? token.trim() : null
}

/** Adds the per-launch desktop token to `/__offline/*` requests. */
function offlineUrl(
  path: string,
  params?: Record<string, string>,
  scope?: OfflineScope,
): string {
  const account = scope ? scope.account : currentAccountId()
  const server = scope ? scope.server : currentServerKey()
  const search = new URLSearchParams(params)
  if (account) {
    // The desktop index and files are scoped per account and server so one
    // listener cannot see or delete another listener's downloads.
    search.set('account', account)
    search.set('server', server)
  }
  const token = offlineToken()
  if (token) search.set('jesty_offline_token', token)
  const query = search.toString()
  if (!query) return path
  return `${path}${path.includes('?') ? '&' : '?'}${query}`
}

function offlineHeaders(headers: Record<string, string> = {}): Record<string, string> {
  const token = offlineToken()
  return token ? { ...headers, 'X-Jesty-Offline-Token': token } : headers
}

function isDesktopShell(): boolean {
  if (typeof window === 'undefined') return false
  return (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
    || '__TAURI_INTERNALS__' in window
}

/**
 * The dev UI is served by Vite, not by the shell's loopback server, so the
 * `/__offline` routes do not exist there. Downloads then use Cache Storage.
 */
export function usesDiskStorage(): boolean {
  return isDesktopShell() && !import.meta.env.DEV
}

/**
 * Whether this client should offer offline downloads. The desktop shell writes
 * real files. A browser only has Cache Storage, which needs a secure origin and
 * can be evicted by the browser, so the web build does not promise it.
 */
export function offlineDownloadsSupported(): boolean {
  return usesDiskStorage()
}

export function currentServerKey(): string {
  if (getServerUrl()) return getServerUrl()
  return typeof window === 'undefined' ? '' : window.location.origin
}

function readDocument(): OfflineDocument {
  try {
    const raw = localStorage.getItem(metaKey)
    if (!raw) return { playlists: {} }
    const parsed: unknown = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object') return { playlists: {} }
    const playlists = (parsed as { playlists?: unknown }).playlists
    if (!playlists || typeof playlists !== 'object' || Array.isArray(playlists)) {
      return { playlists: {} }
    }
    return { playlists: playlists as Record<string, OfflinePlaylist> }
  } catch {
    return { playlists: {} }
  }
}

function writeDocument(document: OfflineDocument): void {
  try {
    localStorage.setItem(metaKey, JSON.stringify(document))
  } catch {
    // Quota or private mode: the download still plays until this page closes.
  }
}

function recordKey(accountId: string, server: string, playlistId: string): string {
  return `${accountId}|${server}|${playlistId}`
}

export function getOfflinePlaylists(): OfflinePlaylist[] {
  const account = currentAccountId()
  if (!account) return []
  const server = currentServerKey()
  return Object.values(readDocument().playlists)
    .filter((playlist) => playlist.userId === account && playlist.server === server)
    .sort((left, right) => right.savedAt.localeCompare(left.savedAt))
}

export function getOfflinePlaylist(playlistId: string): OfflinePlaylist | null {
  const account = currentAccountId()
  if (!account) return null
  return readDocument().playlists[recordKey(account, currentServerKey(), playlistId)] ?? null
}

/**
 * The playlist view for a downloaded copy. The local list is what the page
 * shows first, before the server gets a chance to answer, so a downloaded
 * playlist opens at disk speed even when the connection is slow or gone.
 */
export function offlinePlaylistDetails(playlist: OfflinePlaylist): PlaylistDetails {
  return {
    id: playlist.id,
    name: playlist.name,
    createdAt: playlist.savedAt,
    updatedAt: playlist.updatedAt,
    songCount: playlist.songs.length,
    hasCover: playlist.hasCover ?? false,
    ownerUsername: playlist.ownerUsername ?? undefined,
    songs: playlist.songs,
  }
}

export function getOfflinePlaylistIds(): Set<string> {
  return new Set(getOfflinePlaylists().map((playlist) => playlist.id))
}

export function getOfflineSummaries(): PlaylistSummary[] {
  return getOfflinePlaylists().map((playlist) => ({
    id: playlist.id,
    name: playlist.name,
    createdAt: playlist.savedAt,
    updatedAt: playlist.updatedAt,
    songCount: playlist.songs.length,
    hasCover: playlist.hasCover,
    ownerUsername: playlist.ownerUsername ?? undefined,
  }))
}

export function getOfflineSongs(): Song[] {
  const seen = new Map<string, Song>()
  for (const playlist of getOfflinePlaylists()) {
    for (const song of playlist.songs) {
      if (!seen.has(song.id)) seen.set(song.id, song)
    }
  }
  return [...seen.values()]
}

/** Whether the current server's downloads mention this song. */
export function isSongDownloaded(songId: string): boolean {
  return getOfflinePlaylists().some((playlist) =>
    playlist.songs.some((song) => song.id === songId))
}

export function saveOfflinePlaylist(playlist: PlaylistDetails, songs: Song[]): OfflinePlaylist {
  const account = currentAccountId()
  if (!account) throw new Error('Sign in to keep playlists offline.')
  const record: OfflinePlaylist = {
    userId: account,
    server: currentServerKey(),
    id: playlist.id,
    name: playlist.name,
    updatedAt: playlist.updatedAt,
    savedAt: new Date().toISOString(),
    hasCover: playlist.hasCover,
    ownerUsername: playlist.ownerUsername ?? null,
    songs,
  }
  const document = readDocument()
  document.playlists[recordKey(account, record.server, record.id)] = record
  writeDocument(document)
  return record
}

/**
 * Replaces a downloaded playlist's song list with the server's current one after
 * a sync, keeping the "saved at" time so the offline list does not jump around.
 * Returns track ids that were dropped and are no longer used by any download, so
 * the caller can delete their audio.
 */
export function updateOfflinePlaylist(playlist: PlaylistDetails, songs: Song[]): string[] {
  const account = currentAccountId()
  if (!account) return []
  const document = readDocument()
  const key = recordKey(account, currentServerKey(), playlist.id)
  const existing = document.playlists[key]
  if (!existing) return []

  const previousIds = new Set(existing.songs.map((song) => song.id))
  document.playlists[key] = {
    ...existing,
    name: playlist.name,
    updatedAt: playlist.updatedAt,
    hasCover: playlist.hasCover,
    ownerUsername: playlist.ownerUsername ?? null,
    songs,
  }
  writeDocument(document)

  const stillNeeded = new Set(
    Object.values(readDocument().playlists)
      .filter((entry) => entry.userId === account && entry.server === existing.server)
      .flatMap((entry) => entry.songs.map((song) => song.id)))
  return [...previousIds].filter((id) => !stillNeeded.has(id))
}

function otherPlaylistsUsing(
  songIds: Set<string>,
  excludingPlaylistId: string,
  account: string,
  server: string,
): Set<string> {
  const stillNeeded = new Set<string>()
  for (const playlist of Object.values(readDocument().playlists)) {
    if (playlist.userId !== account || playlist.server !== server) continue
    if (playlist.id === excludingPlaylistId) continue
    for (const song of playlist.songs) {
      if (songIds.has(song.id)) stillNeeded.add(song.id)
    }
  }
  return stillNeeded
}

/** Forgets a playlist and deletes the tracks no other download still needs. */
export async function removeOfflinePlaylist(playlistId: string): Promise<void> {
  const account = currentAccountId()
  if (!account) return
  const server = currentServerKey()
  const document = readDocument()
  const key = recordKey(account, server, playlistId)
  const record = document.playlists[key]
  if (!record) return

  delete document.playlists[key]
  writeDocument(document)

  const songIds = new Set(record.songs.map((song) => song.id))
  const stillNeeded = otherPlaylistsUsing(songIds, playlistId, account, server)
  const removable = [...songIds].filter((id) => !stillNeeded.has(id))
  await deleteOfflineSongs(removable)
}

export async function clearOfflineDownloads(): Promise<void> {
  const account = currentAccountId()
  if (!account) return
  const document = readDocument()
  const server = currentServerKey()
  const removedSongs = new Set<string>()
  for (const [key, playlist] of Object.entries(document.playlists)) {
    if (playlist.userId !== account || playlist.server !== server) continue
    for (const song of playlist.songs) removedSongs.add(song.id)
    delete document.playlists[key]
  }
  writeDocument(document)

  // A song kept by another playlist of this account must stay on disk.
  const stillNeeded = new Set<string>()
  for (const playlist of Object.values(document.playlists)) {
    if (playlist.userId !== account || playlist.server !== server) continue
    for (const song of playlist.songs) stillNeeded.add(song.id)
  }
  const removable = [...removedSongs].filter((id) => !stillNeeded.has(id))
  await deleteOfflineSongs(removable)
}

function audioKey(
  songId: string,
  accountId: string | null = currentAccountId(),
  server: string = currentServerKey(),
): string {
  return `song:${accountId ?? ''}|${server}|${songId}`
}

async function bridgeError(response: Response): Promise<Error> {
  try {
    const body = (await response.json()) as { error?: string }
    if (body && typeof body.error === 'string') return new Error(body.error)
  } catch {
    // The shell always answers JSON; a proxy in dev may not.
  }
  return new Error(`The download failed (${response.status}).`)
}

/** Stores one track. `name` is only a hint for the folder on desktop. */
export async function saveOfflineSong(
  song: Song,
  blob: Blob,
  scope?: OfflineScope,
  gainDb?: number | null,
): Promise<void> {
  if (gainDb !== undefined) {
    rememberOfflineGain(audioKey(song.id, scope?.account, scope?.server), gainDb)
  }
  if (usesDiskStorage()) {
    const name = fileNameFor(song)
    const response = await fetch(
      offlineUrl(`/__offline/songs/${encodeURIComponent(song.id)}`, { name }, scope),
      {
        method: 'POST',
        headers: offlineHeaders({ 'Content-Type': blob.type || 'application/octet-stream' }),
        body: blob,
      },
    )
    if (!response.ok) throw await bridgeError(response)
    return
  }

  // Browsers without a secure context have no Cache Storage at all. Throwing
  // here aborts the download instead of marking an empty playlist as saved.
  const cacheKey = audioKey(song.id, scope?.account, scope?.server)
  await writeBlobToDisk(
    audioCacheName,
    cacheKey,
    blob,
    blob.type || 'application/octet-stream',
  )
  const existing = memoryUrls.get(cacheKey)
  if (existing) URL.revokeObjectURL(existing)
  memoryUrls.set(cacheKey, URL.createObjectURL(blob))
}

function rememberOfflineGain(key: string, gainDb: number | null): void {
  const value = typeof gainDb === 'number' && Number.isFinite(gainDb) ? gainDb : null
  offlineGains.set(key, value)
  try {
    const stored = JSON.parse(localStorage.getItem(offlineGainsStorageKey) ?? '{}') as Record<string, number | null>
    stored[key] = value
    localStorage.setItem(offlineGainsStorageKey, JSON.stringify(stored))
  } catch {
    // Storage can be refused; the in-memory map still covers this session.
  }
}

/** The ReplayGain value stored with a downloaded track, if it was known. */
export function offlineSongGain(songId: string, scope?: OfflineScope): number | null {
  const key = audioKey(songId, scope?.account, scope?.server)
  if (offlineGains.has(key)) return offlineGains.get(key) ?? null
  try {
    const stored = JSON.parse(localStorage.getItem(offlineGainsStorageKey) ?? '{}') as Record<string, number | null>
    const value = stored[key]
    if (typeof value === 'number' && Number.isFinite(value)) {
      offlineGains.set(key, value)
      return value
    }
  } catch {
    // Ignore unavailable storage.
  }
  return null
}

/** A playable URL for a downloaded track, or null when it is not on this device. */
export async function offlineSongUrl(songId: string): Promise<string | null> {
  if (usesDiskStorage()) {
    try {
      const url = offlineUrl(`/__offline/songs/${encodeURIComponent(songId)}`)
      const response = await fetch(url, {
        method: 'HEAD',
        headers: offlineHeaders(),
      })
      return response.ok ? url : null
    } catch {
      return null
    }
  }

  const cacheKey = audioKey(songId)
  const cached = memoryUrls.get(cacheKey)
  if (cached) return cached

  const blob = await readImageFromDisk(audioCacheName, cacheKey)
  if (!blob || blob.size === 0) return null
  const url = URL.createObjectURL(blob)
  memoryUrls.set(cacheKey, url)
  return url
}

export async function deleteOfflineSong(songId: string, scope?: OfflineScope): Promise<void> {
  const cacheKey = audioKey(songId, scope?.account, scope?.server)
  offlineGains.delete(cacheKey)
  const cached = memoryUrls.get(cacheKey)
  if (cached) {
    URL.revokeObjectURL(cached)
    memoryUrls.delete(cacheKey)
  }

  if (usesDiskStorage()) {
    try {
      await fetch(offlineUrl(`/__offline/songs/${encodeURIComponent(songId)}`, undefined, scope), {
        method: 'DELETE',
        headers: offlineHeaders(),
      })
    } catch {
      // The index is the source of truth; a missed delete only wastes space.
    }
    return
  }
  await removeImageFromDisk(audioCacheName, cacheKey)
}

export async function deleteOfflineSongs(
  songIds: Iterable<string>,
  scope?: OfflineScope,
): Promise<void> {
  await Promise.all([...songIds].map((id) => deleteOfflineSong(id, scope)))
}

/** Revokes the blob URLs cached for browser offline playback on sign-out. */
export function clearOfflineMemoryUrls(): void {
  for (const url of memoryUrls.values()) {
    URL.revokeObjectURL(url)
  }
  memoryUrls.clear()
}

export async function getOfflineStorage(): Promise<OfflineStorageInfo> {
  if (!usesDiskStorage()) {
    return { configurable: false, location: null, defaultLocation: null }
  }
  try {
    const response = await fetch(offlineUrl('/__offline/config'), {
      headers: offlineHeaders({ Accept: 'application/json' }),
    })
    if (!response.ok) throw new Error('unavailable')
    const body = (await response.json()) as Partial<OfflineStorageInfo> & {
      configurable?: boolean
    }
    return {
      configurable: body.configurable === true,
      location: typeof body.location === 'string' ? body.location : null,
      defaultLocation: typeof body.defaultLocation === 'string' ? body.defaultLocation : null,
    }
  } catch {
    return { configurable: false, location: null, defaultLocation: null }
  }
}

export async function setOfflineStorage(location: string): Promise<OfflineStorageInfo> {
  const response = await fetch(offlineUrl('/__offline/config'), {
    method: 'PUT',
    headers: offlineHeaders({ 'Content-Type': 'application/json' }),
    body: JSON.stringify({ location }),
  })
  if (!response.ok) throw await bridgeError(response)
  const body = (await response.json()) as {
    configurable?: boolean
    location?: string
    defaultLocation?: string
  }
  return {
    configurable: body.configurable === true,
    location: typeof body.location === 'string' ? body.location : null,
    defaultLocation: typeof body.defaultLocation === 'string' ? body.defaultLocation : null,
  }
}

/** Size of the downloaded tracks: exact on desktop, the library's own sizes elsewhere. */
export async function offlineUsageBytes(): Promise<number> {
  if (usesDiskStorage()) {
    try {
      const response = await fetch(offlineUrl('/__offline/usage'), { headers: offlineHeaders() })
      if (response.ok) {
        const body = (await response.json()) as { bytes?: number }
        if (typeof body.bytes === 'number') return body.bytes
      }
    } catch {
      // Fall through to the metadata estimate.
    }
  }
  return getOfflineSongs().reduce((total, song) => total + (song.sizeBytes ?? 0), 0)
}

function fileNameFor(song: Song): string {
  const artist = song.artist?.trim()
  const base = artist ? `${artist} - ${song.title}` : song.title
  const cleaned = [...base]
    .filter((character) => character.charCodeAt(0) >= 32)
    .join('')
    .replace(/[\\/:*?"<>|]/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
    .slice(0, 110)
  const extension = song.format?.trim().toLowerCase() || 'audio'
  // The short id keeps two tracks with the same title and artist from
  // overwriting each other in the download folder.
  return `${cleaned || song.id} [${song.id.slice(0, 8)}].${extension}`
}
