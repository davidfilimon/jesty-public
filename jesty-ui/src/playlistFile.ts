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

const AUDIO_EXTENSIONS = new Set([
  'mp3', 'flac', 'm4a', 'aac', 'ogg', 'opus', 'wav', 'wma', 'aiff', 'aif', 'ape', 'alac', 'mp4',
])
const TITLE_HEADERS = ['track name', 'title', 'song', 'song title', 'track', 'name']
const ARTIST_HEADERS = ['artist name s', 'artist names', 'artist name', 'artists', 'artist s', 'artist']
const ALBUM_HEADERS = ['album name', 'album', 'release name', 'release']

function headerKey(value: string): string {
  return value.trim().toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim()
}

function looksLikePlaylistFile(text: string): boolean {
  return /^\s*\[playlist\]\s*$/im.test(text)
}

function looksLikeM3u(text: string): boolean {
  return /^\s*#EXTM3U\b/i.test(text) || /^\s*#EXTINF:/im.test(text)
}

/** Reads a delimited file (comma, semicolon or tab) respecting quoted fields. */
function parseDelimitedRows(text: string, delimiter: string): string[][] {
  const rows: string[][] = []
  let row: string[] = []
  let field = ''
  let quoted = false
  for (let index = 0; index < text.length; index += 1) {
    const char = text[index]
    if (quoted) {
      if (char === '"') {
        if (text[index + 1] === '"') {
          field += '"'
          index += 1
        } else {
          quoted = false
        }
      } else {
        field += char
      }
      continue
    }
    if (char === '"') {
      quoted = true
    } else if (char === delimiter) {
      row.push(field)
      field = ''
    } else if (char === '\n' || char === '\r') {
      if (char === '\r' && text[index + 1] === '\n') index += 1
      row.push(field)
      field = ''
      if (row.some((cell) => cell.trim() !== '')) rows.push(row)
      row = []
    } else {
      field += char
    }
  }
  row.push(field)
  if (row.some((cell) => cell.trim() !== '')) rows.push(row)
  return rows
}

function entryFromDisplay(display: string): PlaylistFileEntry | null {
  const trimmed = display.trim()
  if (!trimmed) return null
  const parts = trimmed.split(' - ').map((part) => part.trim()).filter(Boolean)
  if (parts.length >= 2) {
    return {
      title: parts.slice(1).join(' - '),
      artist: parts[0] ?? null,
      album: null,
    }
  }
  return { title: trimmed, artist: null, album: null }
}

function entryFromPath(line: string): PlaylistFileEntry | null {
  let name = line.trim()
  const cut = name.search(/[?#]/)
  if (cut >= 0) name = name.slice(0, cut)
  name = name.split(/[\\/]/).pop() ?? name
  try {
    name = decodeURIComponent(name)
  } catch {
    // Keep the raw name when the percent escapes are not valid UTF-8.
  }
  const dot = name.lastIndexOf('.')
  if (dot > 0 && AUDIO_EXTENSIONS.has(name.slice(dot + 1).toLowerCase())) {
    name = name.slice(0, dot)
  }
  name = name.replace(/^\d+\s*[-._]\s*/, '').trim()
  return entryFromDisplay(name)
}

function parseCsvPlaylist(text: string, fallbackName: string): PlaylistFile | null {
  const firstLine = text.split(/\r?\n/).find((line) => line.trim() !== '') ?? ''
  let delimiter: string | null = null
  if (firstLine.includes(',')) delimiter = ','
  else if (firstLine.includes(';')) delimiter = ';'
  else if (firstLine.includes('\t')) delimiter = '\t'
  if (!delimiter) return null

  const rows = parseDelimitedRows(text, delimiter)
  if (rows.length === 0) return null
  const header = (rows[0] ?? []).map(headerKey)
  const titleIndex = header.findIndex((cell) => TITLE_HEADERS.includes(cell))
  if (titleIndex < 0) return null
  const artistIndex = header.findIndex((cell) => ARTIST_HEADERS.includes(cell))
  const albumIndex = header.findIndex((cell) => ALBUM_HEADERS.includes(cell))

  const entries: PlaylistFileEntry[] = []
  for (const row of rows.slice(1)) {
    const title = clean(row[titleIndex])
    if (!title) continue
    entries.push({
      title,
      artist: artistIndex >= 0 ? clean(row[artistIndex]) : null,
      album: albumIndex >= 0 ? clean(row[albumIndex]) : null,
    })
  }
  if (entries.length === 0) throw new Error('The file does not list any songs.')
  return { name: fallbackName, songs: entries }
}

function parseM3uPlaylist(text: string, fallbackName: string): PlaylistFile {
  const entries: PlaylistFileEntry[] = []
  let name = fallbackName
  let pending: PlaylistFileEntry | null = null
  const pushPending = () => {
    if (pending) entries.push(pending)
    pending = null
  }

  for (const rawLine of text.split(/\r?\n/)) {
    const line = rawLine.trim()
    if (!line) continue
    if (line.startsWith('#')) {
      const upper = line.toUpperCase()
      if (upper.startsWith('#PLAYLIST:')) {
        const candidate = clean(line.slice('#PLAYLIST:'.length))
        if (candidate) name = candidate
      } else if (upper.startsWith('#EXTINF:')) {
        pushPending()
        const body = line.slice('#EXTINF:'.length)
        const comma = body.indexOf(',')
        const display = comma >= 0
          ? body.slice(comma + 1)
          : body.replace(/^-?\d+(?:\.\d+)?\s*/, '')
        pending = entryFromDisplay(display)
      }
      continue
    }
    if (pending) {
      if (!pending.artist || !pending.album) {
        const fromPath = entryFromPath(line)
        pending = {
          title: pending.title || fromPath?.title || '',
          artist: pending.artist ?? fromPath?.artist ?? null,
          album: pending.album,
        }
      }
      pushPending()
      continue
    }
    const entry = entryFromPath(line)
    if (entry) entries.push(entry)
  }
  pushPending()
  if (entries.length === 0) throw new Error('The file does not list any songs.')
  return { name, songs: entries }
}

function parsePlsPlaylist(text: string, fallbackName: string): PlaylistFile {
  const records = new Map<number, {
    file?: string
    title?: string
    artist?: string
    album?: string
  }>()
  let inPlaylist = false

  for (const rawLine of text.split(/\r?\n/)) {
    const line = rawLine.trim()
    if (!line || line.startsWith(';') || line.startsWith('#')) continue
    if (line.startsWith('[') && line.endsWith(']')) {
      inPlaylist = line.toLowerCase() === '[playlist]'
      continue
    }
    if (!inPlaylist) continue
    const equals = line.indexOf('=')
    if (equals <= 0) continue
    const key = line.slice(0, equals).trim().toLowerCase()
    const value = line.slice(equals + 1).trim()
    const match = /^(file|title|artist|album)(\d+)$/.exec(key)
    if (!match) continue
    const index = Number.parseInt(match[2] ?? '', 10)
    if (!Number.isFinite(index)) continue
    const record = records.get(index) ?? {}
    const field = match[1]
    if (field === 'file') record.file = value
    else if (field === 'title') record.title = value
    else if (field === 'artist') record.artist = value
    else if (field === 'album') record.album = value
    records.set(index, record)
  }

  const entries: PlaylistFileEntry[] = []
  for (const index of [...records.keys()].sort((left, right) => left - right)) {
    const record = records.get(index)
    if (!record) continue
    const derived = record.title ? null : (record.file ? entryFromPath(record.file) : null)
    const title = clean(record.title) ?? derived?.title ?? null
    if (!title) continue
    let artist = clean(record.artist) ?? derived?.artist ?? null
    let finalTitle = title
    if (!artist && title.includes(' - ')) {
      const split = entryFromDisplay(title)
      if (split?.artist) {
        artist = split.artist
        finalTitle = split.title
      }
    }
    entries.push({ title: finalTitle, artist, album: clean(record.album) ?? null })
  }
  if (entries.length === 0) throw new Error('The file does not list any songs.')
  return { name: fallbackName, songs: entries }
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
 * name and the songs; a CSV export (Exportify and similar), an M3U/M3U8 or PLS
 * playlist is read for titles and artists; a plain-text file is read one song
 * per line, written as "Artist - Title" or with the title alone. Only metadata
 * is read: matching against the library happens in `matchPlaylistSongs`.
 */
export function parsePlaylistFile(text: string, fallbackName = 'Imported playlist'): PlaylistFile {
  const raw = text.replace(/^\uFEFF/, '').trim()
  if (!raw) throw new Error('The file is empty.')

  if (looksLikePlaylistFile(raw)) return parsePlsPlaylist(raw, fallbackName)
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

  if (looksLikeM3u(raw)) return parseM3uPlaylist(raw, fallbackName)
  const csv = parseCsvPlaylist(raw, fallbackName)
  if (csv) return csv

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
