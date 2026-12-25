/**
 * Splits a credit like "Metro Boomin feat. The Weeknd" into the artists it
 * credits, keeping the separators so the UI can render each name as its own
 * link. Only the explicit feature markers split: a band called "Simon &
 * Garfunkel" is one act, not two.
 */
const featureMarker = /(\s+(?:feat\.?|ft\.?|featuring|with)\s+)/i
// Comma-separated credits are collaborators, apart from a tiny list of stage
// names that genuinely contain a comma (otherwise "Travis Scott, The Weeknd,
// Future" would show up as one artist profile in search).
const commaBandNames = new Set([
  'tyler, the creator',
  'earth, wind & fire',
  'crosby, stills & nash',
  'crosby, stills, nash & young',
  'emerson, lake & palmer',
  'blood, sweat & tears',
  'peter, paul and mary',
])

export interface ArtistCreditPart {
  /** The artist name, or the separator text between two names. */
  text: string
  isArtist: boolean
}

export function splitArtistCredit(credit: string | null | undefined): ArtistCreditPart[] {
  const raw = credit?.trim()
  if (!raw) {
    return []
  }

  return raw
    .split(featureMarker)
    .map((part, index) => (index % 2 === 0
      ? { text: part.trim(), isArtist: true }
      : { text: part, isArtist: false }))
    .filter((part) => (part.isArtist ? part.text.length > 0 : part.text.trim().length > 0))
}

/** The distinct artist names a credit mentions, main act first. */
export function artistNames(credit: string | null | undefined): string[] {
  return splitArtistCredit(credit)
    .filter((part) => part.isArtist)
    .map((part) => part.text)
}

/** The artist a page or a search should open for this credit: the main act. */
export function primaryArtist(credit: string | null | undefined): string {
  const raw = credit?.trim()
  if (!raw) {
    return ''
  }

  // The lead act is what comes before an explicit feature marker.
  const lead = raw.split(featureMarker)[0]?.trim() ?? ''
  if (!lead) {
    return raw
  }

  // A band name can join its members with an ampersand or "and" ("Simon &
  // Garfunkel"), which stays whole because there is no comma. A comma list is
  // a set of collaborators and opens its first name ("T.I., Young Thug" ->
  // "T.I."), even when the last act contains a connector ("The Weeknd, Travis
  // Scott, Florence + The Machine" -> "The Weeknd"). The few comma stage names
  // are kept whole.
  if (commaBandNames.has(lead.replace(/\s+/g, ' ').trim().toLowerCase())) {
    return lead
  }

  const segments = lead
    .split(/\s*[,;]\s*/)
    .map((part) => part.trim())
    .filter(Boolean)
  return segments[0] ?? lead
}
