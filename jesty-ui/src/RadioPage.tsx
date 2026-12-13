import { useEffect, useState } from 'react'
import {
  getRadioCountries,
  searchRadioStations,
  type RadioCountry,
  type RadioStation,
  type WithAccessToken,
} from './api'
import { Icon } from './Icon'
import { Select } from './Select'

/** Common Radio Browser tags. The directory matches them exactly, case-insensitively. */
const genres = [
  'pop', 'rock', 'jazz', 'classical', 'electronic', 'dance', 'hip hop', 'news', 'talk',
  'chillout', 'ambient', 'metal', 'folk', 'blues', 'country', 'reggae', 'latin', 'soul',
  'funk', 'house', 'techno', 'oldies', 'top 40',
]

const filtersKey = 'jesty-radio-filters'

/** Keeps the last search/filters so reopening the page feels like coming back. */
function readRadioFilters(): { query: string; country: string; tag: string } {
  try {
    const saved = localStorage.getItem(filtersKey)
    if (!saved) return { query: '', country: '', tag: '' }
    const parsed = JSON.parse(saved) as { query?: unknown; country?: unknown; tag?: unknown }
    return {
      query: typeof parsed.query === 'string' ? parsed.query : '',
      country: typeof parsed.country === 'string' ? parsed.country : '',
      tag: typeof parsed.tag === 'string' ? parsed.tag : '',
    }
  } catch {
    return { query: '', country: '', tag: '' }
  }
}

function stationMeta(station: RadioStation): string {
  const tags = station.tags
    ?.split(',')
    .map((tag) => tag.trim())
    .filter(Boolean)
    .slice(0, 3)
    .join(', ')
  return [
    station.country,
    tags,
    station.bitrate > 0 ? `${station.bitrate} kbps` : null,
  ].filter(Boolean).join(' · ')
}

function StationArt({ station }: { station: RadioStation }) {
  const [failed, setFailed] = useState(false)
  return (
    <span
      className={`radio-card__art${station.favicon && !failed ? ' radio-card__art--loaded' : ''}`}
      aria-hidden="true"
    >
      {station.favicon && !failed
        ? <img src={station.favicon} alt="" loading="lazy" decoding="async" referrerPolicy="no-referrer" onError={() => setFailed(true)} />
        : <Icon name="radio" size={28} />}
    </span>
  )
}

export function RadioPage({
  withAccessToken,
  onPlayStation,
  playingStationId,
  playbackBusy,
}: {
  withAccessToken: WithAccessToken
  onPlayStation: (station: RadioStation) => void
  playingStationId: string | null
  playbackBusy: boolean
}) {
  const [initialFilters] = useState(readRadioFilters)
  const [query, setQuery] = useState(initialFilters.query)
  const [country, setCountry] = useState(initialFilters.country)
  const [tag, setTag] = useState(initialFilters.tag)
  const [stations, setStations] = useState<RadioStation[]>([])
  const [countries, setCountries] = useState<RadioCountry[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  useEffect(() => {
    try {
      localStorage.setItem(filtersKey, JSON.stringify({ query, country, tag }))
    } catch {
      // Storage can be unavailable; the filters then last until reload.
    }
  }, [country, query, tag])

  // The filter list changes rarely; a failure only hides the dropdowns, not the search.
  useEffect(() => {
    let active = true
    void withAccessToken((token) => getRadioCountries(token))
      .then((items) => {
        if (active) setCountries(items)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [withAccessToken])

  // Search as the user types, but only after they pause. Clearing the query (or
  // changing a filter) loads the popular stations again straight away.
  useEffect(() => {
    let active = true
    const timer = window.setTimeout(() => {
      setLoading(true)
      setError('')
      void withAccessToken((token) =>
        searchRadioStations(token, { query, country, tag, limit: 48 }))
        .then((items) => {
          if (!active) return
          setStations(items)
          setLoading(false)
        })
        .catch((failure: unknown) => {
          if (!active) return
          setError(failure instanceof Error ? failure.message : 'Could not load radio stations.')
          setLoading(false)
        })
    }, query.trim() ? 350 : 0)
    return () => {
      active = false
      window.clearTimeout(timer)
    }
  }, [country, query, tag, withAccessToken])

  return (
    <section className="radio-page" aria-labelledby="radio-heading">
      <header className="radio-hero">
        <span className="radio-hero__badge" aria-hidden="true"><Icon name="radio" size={24} /></span>
        <div>
          <h1 id="radio-heading">Radio</h1>
          <p>Stream public stations from around the world. Nothing is saved to your library.</p>
        </div>
      </header>

      <div className="radio-toolbar">
        <label className="search-field radio-search">
          <Icon name="search" size={16} />
          <input
            aria-label="Search radio stations"
            onChange={(event) => setQuery(event.target.value)}
            placeholder="Search stations, cities, genres…"
            type="search"
            value={query}
          />
          {query && (
            <button
              className="search-field__clear"
              type="button"
              aria-label="Clear radio search"
              onClick={() => setQuery('')}
            >
              <Icon name="close" size={13} />
            </button>
          )}
        </label>
        <div className="radio-filters">
          <div className="radio-filter">
            <span>Country</span>
            <Select
              ariaLabel="Filter by country"
              value={country}
              onChange={setCountry}
              options={[
                { value: '', label: 'All countries' },
                ...countries.map((item) => ({
                  value: item.code,
                  label: `${item.name} (${item.stationCount})`,
                })),
              ]}
            />
          </div>
          <div className="radio-filter radio-filter--genre">
            <span>Genre</span>
            <Select
              ariaLabel="Filter by genre"
              value={tag}
              onChange={setTag}
              options={[
                { value: '', label: 'Any genre' },
                ...genres.map((genre) => ({ value: genre, label: genre })),
              ]}
            />
          </div>
        </div>
      </div>
      <div className="radio-genres" role="group" aria-label="Genres">
        {genres.map((genre) => (
          <button
            className={`radio-chip${tag === genre ? ' radio-chip--active' : ''}`}
            key={genre}
            type="button"
            aria-pressed={tag === genre}
            onClick={() => setTag((current) => current === genre ? '' : genre)}
          >
            {genre}
          </button>
        ))}
      </div>

      {error ? (
        <div className="notice notice--error" role="alert">{error}</div>
      ) : loading ? (
        <div className="library-state" role="status">Tuning in…</div>
      ) : stations.length === 0 ? (
        <div className="library-state library-state--empty">
          <span className="empty-note"><Icon name="radio" size={24} /></span>
          <strong>No stations found</strong>
          <span>Try another name, or clear the country and genre filters.</span>
        </div>
      ) : (
        <div className="radio-grid" aria-label="Radio stations">
          {stations.map((station) => {
            const active = station.id === playingStationId
            const meta = stationMeta(station)
            return (
              <article className={`radio-card${active ? ' radio-card--active' : ''}`} key={station.id}>
                <button
                  className="radio-card__play"
                  type="button"
                  onClick={() => onPlayStation(station)}
                  disabled={playbackBusy}
                  aria-label={`Play ${station.name}`}
                >
                  <StationArt station={station} />
                  <span className="radio-card__overlay" aria-hidden="true">
                    <Icon name="play" size={18} />
                  </span>
                  {active && <span className="radio-card__live">LIVE</span>}
                </button>
                <strong className="radio-card__name" title={station.name}>{station.name}</strong>
                <span className="radio-card__meta" title={meta}>{meta || 'Internet radio'}</span>
                {station.hls && <span className="radio-card__badge">HLS</span>}
              </article>
            )
          })}
        </div>
      )}
    </section>
  )
}
