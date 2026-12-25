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
const commaBandNames = new Set(['tyler, the creator'])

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

  // A band name can join its members with an ampersand or "and" ("Earth, Wind
  // & Fire", "Crosby, Stills, Nash & Young"). Everything else with commas is a
  // list of collaborators, and the page belongs to the first name
  // ("T.I., Young Thug" -> "T.I."), with the few comma stage names kept whole.
  if (/[&+]/.test(lead) || /\band\b/i.test(lead)) {
    return lead
  }

  if (commaBandNames.has(lead.replace(/\s+/g, ' ').trim().toLowerCase())) {
    return lead
  }

  const segments = lead
    .split(/\s*[,;]\s*/)
    .map((part) => part.trim())
    .filter(Boolean)
  return segments[0] ?? lead
}
