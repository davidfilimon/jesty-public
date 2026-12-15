import type { Song } from './api'

/** One track in a portable playlist file: plain text, no ids or paths. */
export interface PlaylistFileEntry {
  title: string
  artist: string | null
  album: string | null
}

export interface PlaylistFile {
  name: string
  songs: PlaylistFileEntry[]
}

export interface PlaylistMatchResult {
  /** Library songs that matched, in the order the file lists them. */
  songs: Song[]
  /** Entries the local library does not have. */
  missing: PlaylistFileEntry[]
}

/** A safe download name for a playlist file. */
export function playlistFileName(name: string): string {
  const slug = name
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
  return `${slug || 'playlist'}.jesty-playlist.json`
}

/** Writes the playlist as portable JSON another server can import. */
export function serializePlaylistFile(playlist: { name: string; songs: Song[] }): string {
  const file: PlaylistFile = {
    name: playlist.name,
    songs: playlist.songs.map((song) => ({
      title: song.title,
      artist: song.artist,
      album: song.album,
    })),
  }
  return JSON.stringify(file, null, 2)
}

function clean(value: unknown): string | null {
  return typeof value === 'string' && value.trim() ? value.trim() : null
}

function toEntry(value: unknown): PlaylistFileEntry | null {
  if (typeof value === 'string') {
    const title = clean(value)
    return title ? { title, artist: null, album: null } : null
  }
  if (!value || typeof value !== 'object') return null
  const record = value as Record<string, unknown>
  const title = clean(record.title)
  if (!title) return null
  return { title, artist: clean(record.artist), album: clean(record.album) }
}

/**
 * Reads a playlist file. The JSON written by `serializePlaylistFile` carries the
 * name and the songs; a plain-text file is read one song per line, written as
 * "Artist - Title" or with the title alone.
 */
export function parsePlaylistFile(text: string, fallbackName = 'Imported playlist'): PlaylistFile {
  const raw = text.replace(/^\uFEFF/, '').trim()
  if (!raw) throw new Error('The file is empty.')

  if (raw.startsWith('{') || raw.startsWith('[')) {
    let parsed: unknown
    try {
      parsed = JSON.parse(raw)
    } catch {
      throw new Error('The file is not valid JSON.')
    }
    const object = Array.isArray(parsed) ? { songs: parsed } : parsed
    if (!object || typeof object !== 'object') {
      throw new Error('The file does not look like a playlist.')
    }
    const record = object as Record<string, unknown>
    const entries = (Array.isArray(record.songs) ? record.songs : [])
      .map(toEntry)
      .filter((entry): entry is PlaylistFileEntry => entry !== null)
    if (entries.length === 0) throw new Error('The file does not list any songs.')
    return { name: clean(record.name) ?? fallbackName, songs: entries }
  }

  const entries: PlaylistFileEntry[] = []
  for (const line of raw.split(/\r?\n/).map((row) => row.trim()).filter(Boolean)) {
    const parts = line.split(' - ').map((part) => part.trim()).filter(Boolean)
    if (parts.length >= 2) {
      entries.push({ title: parts.slice(1).join(' - '), artist: parts[0] ?? null, album: null })
    } else {
      entries.push({ title: line, artist: null, album: null })
    }
  }
  if (entries.length === 0) throw new Error('The file does not list any songs.')
  return { name: fallbackName, songs: entries }
}

/** The form used to pair a file entry with a library song, ignoring case and accents. */
export function normalizePlaylistText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, ' ')
    .trim()
}

/**
 * Pairs the file with the songs this server has. Anything missing is left out
 * instead of failing the import, so a playlist can travel between libraries.
 */
export function matchPlaylistSongs(file: PlaylistFile, library: Song[]): PlaylistMatchResult {
  const byPair = new Map<string, Song>()
  const byTitle = new Map<string, Song[]>()
  const pairKey = (title: string, artist: string | null | undefined): string =>
    `${normalizePlaylistText(title)}|${normalizePlaylistText(artist ?? '')}`

  for (const song of library) {
    const key = pairKey(song.title, song.artist)
    if (!byPair.has(key)) byPair.set(key, song)
    const title = normalizePlaylistText(song.title)
    const list = byTitle.get(title)
    if (list) list.push(song)
    else byTitle.set(title, [song])
  }

  const songs: Song[] = []
  const missing: PlaylistFileEntry[] = []
  for (const entry of file.songs) {
    let match = byPair.get(pairKey(entry.title, entry.artist))
    if (!match && entry.artist && !entry.album) {
      // A plain-text line written as "Title - Artist" is read as "Artist - Title";
      // try the other way around before giving up on the song.
      match = byPair.get(pairKey(entry.artist, entry.title))
    }
    if (!match && !entry.artist) {
      const candidates = byTitle.get(normalizePlaylistText(entry.title))
      if (candidates?.length === 1) match = candidates[0]
    }
    if (match) songs.push(match)
    else missing.push(entry)
  }
  return { songs, missing }
}
