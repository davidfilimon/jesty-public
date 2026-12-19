/**
 * Search folds accents and splits on punctuation, then requires every query
 * word to appear somewhere in the song's combined fields. This lets a query
 * mix the artist and title ("j balvin x", "smiley acasa") instead of only
 * matching a single field verbatim.
 */
export function normalizeSearchText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLocaleLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim()
}

export function searchTokens(query: string): string[] {
  const normalized = normalizeSearchText(query)
  return normalized ? normalized.split(' ') : []
}

export function buildSongSearchText(
  values: Array<string | null | undefined>,
): string {
  return normalizeSearchText(values.filter((value): value is string => Boolean(value)).join(' '))
}

export function matchesSongSearch(haystack: string, tokens: string[]): boolean {
  return tokens.length === 0 || tokens.every((token) => haystack.includes(token))
}
