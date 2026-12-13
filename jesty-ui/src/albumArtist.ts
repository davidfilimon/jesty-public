import type { Song } from './api'

// Splits credited names only on separators that join artists. "and" and a lone
// "x" are left alone because they are common inside band names.
const NAME_SEPARATOR = /\s*(?:&|,|;|\bfeat\.?\b|\bft\.?\b|\bfeaturing\b|\bwith\b)\s*/i
// Cutting at a featured guest keeps the lead credit's punctuation, so
// "Tyler, The Creator feat. X" does not come back as "Tyler & The Creator".
const FEATURED_SEPARATOR = /\s+(?:feat\.?|ft\.?|featuring|with)\s+/i

function splitNames(artist: string | null | undefined): string[] {
  const value = artist?.trim()
  if (!value) return []
  const seen = new Set<string>()
  const names: string[] = []
  for (const piece of value.split(NAME_SEPARATOR)) {
    const name = piece.trim()
    const key = name.toLocaleLowerCase()
    if (!name || seen.has(key)) continue
    seen.add(key)
    names.push(name)
  }
  return names
}

/**
 * The artist(s) credited on every track of the release. A guest that only
 * appears on a few tracks is dropped, so an album by one artist with features is
 * not labelled "Various artists"; a compilation where no artist spans the whole
 * album keeps that label. A two-artist split release names both.
 */
export function resolveAlbumArtist(songs: Song[]): string | null {
  const firstRaw = songs
    .map((song) => song.artist?.trim())
    .find((artist): artist is string => Boolean(artist))
  if (!firstRaw) return null

  const firstNames = splitNames(firstRaw)
  if (firstNames.length === 0) return firstRaw

  let common: Set<string> | null = null
  const credited: string[] = []
  const creditedKeys = new Set<string>()
  for (const song of songs) {
    const names = splitNames(song.artist)
    if (names.length === 0) continue

    for (const name of names) {
      const key = name.toLocaleLowerCase()
      if (creditedKeys.has(key)) continue
      creditedKeys.add(key)
      credited.push(name)
    }

    const keys = new Set<string>(names.map((name) => name.toLocaleLowerCase()))
    if (common === null) {
      common = keys
    } else {
      const intersection = new Set<string>()
      for (const key of common) {
        if (keys.has(key)) intersection.add(key)
      }
      common = intersection
    }
  }

  const shared = common
  if (shared && shared.size > 0) {
    // The first track already lists exactly the shared names: keep its original
    // spelling and separators ("Earth, Wind & Fire").
    const firstKeys = firstNames.map((name) => name.toLocaleLowerCase())
    if (firstKeys.length === shared.size && firstKeys.every((key) => shared.has(key))) {
      return firstRaw
    }

    // Keep the lead artist's own punctuation when only a featured guest was
    // dropped.
    const lead = firstRaw.split(FEATURED_SEPARATOR)[0].trim().replace(/[\s,&;]+$/, '')
    if (lead && lead.length < firstRaw.length) {
      const leadNames = splitNames(lead)
      if (leadNames.length === shared.size
        && leadNames.every((name) => shared.has(name.toLocaleLowerCase()))) {
        return lead
      }
    }

    return firstNames
      .filter((name) => shared.has(name.toLocaleLowerCase()))
      .join(' & ')
  }

  if (credited.length === 0) return null
  if (credited.length === 1) return credited[0]
  if (credited.length === 2) return `${credited[0]} & ${credited[1]}`
  return 'Various artists'
}
