import { useEffect, useState } from 'react'
import { CoverArt } from './CoverArt'
import { getRecap, type YearRecap, type WithAccessToken } from './api'

const monthLabels = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

function formatListening(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds <= 0) return '0 min'
  const hours = Math.floor(seconds / 3600)
  const minutes = Math.round((seconds % 3600) / 60)
  return hours > 0 ? `${hours} h ${minutes} min` : `${minutes} min`
}

/**
 * A year-in-review built from the listening log: totals, the busiest months and
 * the top songs, artists and genres. Nothing is stored; the server recomputes
 * it for the selected year.
 */
export function RecapPage({
  accessToken,
  withAccessToken,
}: {
  accessToken: string
  withAccessToken: WithAccessToken
}) {
  const currentYear = new Date().getFullYear()
  const [year, setYear] = useState(currentYear)
  const [recap, setRecap] = useState<YearRecap | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    setLoading(true)
    setError('')
    withAccessToken((token) => getRecap(token, year))
      .then((result) => {
        if (!active) return
        setRecap(result)
      })
      .catch((cause: unknown) => {
        if (!active) return
        setError(cause instanceof Error ? cause.message : 'Could not load your year in review.')
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [accessToken, year, withAccessToken])

  const maxMonth = Math.max(1, ...(recap?.monthlyPlays ?? [0]))

  return (
    <section className="recap-page" aria-labelledby="recap-heading">
      <header className="recap-hero">
        <span className="collection-hero__kind">Year in review</span>
        <h1 id="recap-heading">{year} wrapped</h1>
        <div className="recap-year-picker" role="group" aria-label="Choose a year">
          <button
            className="hero-action"
            type="button"
            onClick={() => setYear((value) => value - 1)}
            aria-label="Previous year"
          >
            {year - 1}
          </button>
          <button
            className="hero-action hero-action--primary"
            type="button"
            disabled={year >= currentYear}
            onClick={() => setYear((value) => Math.min(currentYear, value + 1))}
            aria-label="Next year"
          >
            {year < currentYear ? year + 1 : 'Current'}
          </button>
        </div>
      </header>

      {error && <div className="notice notice--error" role="alert">{error}</div>}

      {loading && !recap ? (
        <div className="library-state" role="status">Loading your year…</div>
      ) : recap && (
        <>
          <div className="recap-stats">
            <div className="recap-stat">
              <strong>{recap.totalPlays}</strong>
              <span>plays</span>
            </div>
            <div className="recap-stat">
              <strong>{formatListening(recap.listeningSeconds)}</strong>
              <span>listened</span>
            </div>
            <div className="recap-stat">
              <strong>{recap.uniqueSongs}</strong>
              <span>different songs</span>
            </div>
            <div className="recap-stat">
              <strong>{recap.uniqueArtists}</strong>
              <span>artists</span>
            </div>
          </div>

          <section className="recap-section" aria-labelledby="recap-months-heading">
            <h2 id="recap-months-heading">By month</h2>
            <div className="recap-months" role="img" aria-label="Plays per month">
              {recap.monthlyPlays.map((count, index) => (
                <div className="recap-month" key={monthLabels[index]}>
                  <div className="recap-month__track">
                    <span
                      className="recap-month__bar"
                      style={{ height: `${Math.round((count / maxMonth) * 100)}%` }}
                    />
                  </div>
                  <span className="recap-month__count">{count > 0 ? count : ''}</span>
                  <span className="recap-month__label">{monthLabels[index]}</span>
                </div>
              ))}
            </div>
          </section>

          <div className="recap-grid">
            <section className="recap-section" aria-labelledby="recap-songs-heading">
              <h2 id="recap-songs-heading">Top songs</h2>
              {recap.topSongs.length === 0 ? (
                <p className="recap-empty">No plays in {recap.year}.</p>
              ) : (
                <ol className="recap-list">
                  {recap.topSongs.map((item, index) => (
                    <li key={item.song.id} className="recap-list__item">
                      <span className="recap-list__rank">{index + 1}</span>
                      <CoverArt song={item.song} accessToken={accessToken} size="sm" />
                      <span className="recap-list__text">
                        <strong>{item.song.title}</strong>
                        <span>{item.song.artist || 'Unknown artist'}</span>
                      </span>
                      <span className="recap-list__meta">
                        {item.playCount} {item.playCount === 1 ? 'play' : 'plays'}
                      </span>
                    </li>
                  ))}
                </ol>
              )}
            </section>

            <section className="recap-section" aria-labelledby="recap-artists-heading">
              <h2 id="recap-artists-heading">Top artists</h2>
              {recap.topArtists.length === 0 ? (
                <p className="recap-empty">No artists yet.</p>
              ) : (
                <ol className="recap-list">
                  {recap.topArtists.map((artist, index) => (
                    <li key={artist.name} className="recap-list__item">
                      <span className="recap-list__rank">{index + 1}</span>
                      <span className="recap-list__text">
                        <strong>{artist.name}</strong>
                        <span>{formatListening(artist.listeningSeconds)}</span>
                      </span>
                      <span className="recap-list__meta">
                        {artist.playCount} {artist.playCount === 1 ? 'play' : 'plays'}
                      </span>
                    </li>
                  ))}
                </ol>
              )}
            </section>

            <section className="recap-section" aria-labelledby="recap-genres-heading">
              <h2 id="recap-genres-heading">Top genres</h2>
              {recap.topGenres.length === 0 ? (
                <p className="recap-empty">No genre tags on the songs played this year.</p>
              ) : (
                <ol className="recap-list">
                  {recap.topGenres.map((genre, index) => (
                    <li key={genre.name} className="recap-list__item">
                      <span className="recap-list__rank">{index + 1}</span>
                      <span className="recap-list__text">
                        <strong>{genre.name}</strong>
                      </span>
                      <span className="recap-list__meta">
                        {genre.playCount} {genre.playCount === 1 ? 'play' : 'plays'}
                      </span>
                    </li>
                  ))}
                </ol>
              )}
            </section>
          </div>
        </>
      )}
    </section>
  )
}
