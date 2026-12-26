/**
 * Search folds accents and punctuation, treats "feat"/"ft" as the same credit
 * marker, and matches every query word across the song's combined fields. This
 * lets a query mix the artist and title ("j balvin x", "smiley acasa") instead
 * of only matching a single field verbatim.
 */
export function normalizeSearchText(value: string): string {
  const base = value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLocaleLowerCase()
    .replace(/[^\p{L}\p{N}\s]+/gu, '')
    .replace(/\s+/gu, ' ')
    .trim()
  if (!base) return ''
  return base
    .split(' ')
    .flatMap((token) => (
      token === 'feat' || token === 'ft' || token === 'featuring'
        ? ['feat', 'ft']
        : [token]
    ))
    .join(' ')
}

export interface SearchQuery {
  normalized: string
  tokens: string[]
}

export interface SongSearchRecord {
  title: string
  artist: string
  album: string
  haystack: string
}

export function searchTokens(query: string): string[] {
  const normalized = normalizeSearchText(query)
  return normalized ? normalized.split(' ') : []
}

export function prepareSearchQuery(query: string): SearchQuery {
  const normalized = normalizeSearchText(query)
  return {
    normalized,
    tokens: normalized ? normalized.split(' ') : [],
  }
}

export function buildSongSearchText(
  values: Array<string | null | undefined>,
): string {
  return normalizeSearchText(values.filter((value): value is string => Boolean(value)).join(' '))
}

export function buildSongSearchRecord(input: {
  title: string
  artist?: string | null
  album?: string | null
  extra?: Array<string | null | undefined>
}): SongSearchRecord {
  const title = normalizeSearchText(input.title)
  const artist = normalizeSearchText(input.artist ?? '')
  const album = normalizeSearchText(input.album ?? '')
  const extra = normalizeSearchText(
    (input.extra ?? []).filter((value): value is string => Boolean(value)).join(' '),
  )
  return {
    title,
    artist,
    album,
    haystack: [title, artist, album, extra].filter(Boolean).join(' '),
  }
}

export function matchesSongSearch(haystack: string, tokens: string[]): boolean {
  return tokens.length === 0 || tokens.every((token) => haystack.includes(token))
}

function wordScore(field: string, token: string): number {
  if (!field) return 0
  if (field === token) return 4
  if (field.split(' ').some((word) => word.startsWith(token))) return 2
  return field.includes(token) ? 1 : 0
}

/**
 * A relevance score for ordering search results: exact/prefix title matches
 * lead, then artist matches, then album/extra fields. Returns 0 when the
 * record does not match every query word.
 */
export function scoreSongSearch(record: SongSearchRecord, query: SearchQuery): number {
  if (query.tokens.length === 0) return 1
  if (!matchesSongSearch(record.haystack, query.tokens)) return 0

  let score = 1
  if (record.title === query.normalized) score += 120
  else if (record.title.startsWith(query.normalized)) score += 85
  else if (record.title.includes(query.normalized)) score += 60

  if (record.artist === query.normalized) score += 70
  else if (record.artist.startsWith(query.normalized)) score += 40
  else if (record.artist.includes(query.normalized)) score += 30
  else if (query.tokens.every((token) => record.artist.includes(token))) score += 25

  if (record.album === query.normalized) score += 30
  else if (record.album.includes(query.normalized)) score += 15

  for (const token of query.tokens) {
    score += wordScore(record.title, token) * 6
    score += wordScore(record.artist, token) * 4
    score += wordScore(record.album, token) * 2
  }

  return score
}
