import { useEffect, useMemo, useState } from 'react'
import {
  createSmartPlaylist,
  deleteSmartPlaylist,
  getTasteProfile,
  updateSmartPlaylist,
  type SmartPlaylistDetails,
  type SmartPlaylistRules,
  type SmartPlaylistSummary,
  type TasteProfile,
  type WithAccessToken,
} from './api'
import { Icon } from './Icon'

const sortOptions: { value: SmartPlaylistRules['sort']; label: string }[] = [
  { value: 'newest', label: 'Recently added first' },
  { value: 'title', label: 'Title A–Z' },
  { value: 'artist', label: 'Artist A–Z' },
  { value: 'year', label: 'Newest year first' },
  { value: 'rating', label: 'Highest rated first' },
]

/**
 * Create or edit a listener-defined smart playlist. Only the rules are saved;
 * the server evaluates them against the current library every time it opens.
 */
export function SmartPlaylistDialog({
  withAccessToken,
  initial,
  onClose,
  onSaved,
  onDeleted,
}: {
  withAccessToken: WithAccessToken
  initial: SmartPlaylistSummary | null
  onClose: () => void
  onSaved: (details: SmartPlaylistDetails) => void
  onDeleted?: (id: string) => void
}) {
  const existingRules = initial?.rules ?? null
  const [name, setName] = useState(initial?.name ?? '')
  const [genres, setGenres] = useState<Set<string>>(() => new Set(existingRules?.genres ?? []))
  const [origins, setOrigins] = useState<Set<string>>(() => new Set(existingRules?.origins ?? []))
  const [artists, setArtists] = useState<Set<string>>(() => new Set(existingRules?.artists ?? []))
  const [yearFrom, setYearFrom] = useState(existingRules?.yearFrom?.toString() ?? '')
  const [yearTo, setYearTo] = useState(existingRules?.yearTo?.toString() ?? '')
  const [minRating, setMinRating] = useState(existingRules?.minRating?.toString() ?? '')
  const [likedOnly, setLikedOnly] = useState(existingRules?.likedOnly ?? false)
  const [unplayedOnly, setUnplayedOnly] = useState(existingRules?.unplayedOnly ?? false)
  const [sort, setSort] = useState<SmartPlaylistRules['sort']>(existingRules?.sort ?? 'newest')
  const [artistQuery, setArtistQuery] = useState('')
  const [facets, setFacets] = useState<TasteProfile | null>(null)
  const [loadingFacets, setLoadingFacets] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    withAccessToken((accessToken) => getTasteProfile(accessToken))
      .then((profile) => {
        if (active) setFacets(profile)
      })
      .catch(() => {
        if (active) setFacets(null)
      })
      .finally(() => {
        if (active) setLoadingFacets(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape' && !busy) onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [busy, onClose])

  const artistMatches = useMemo(() => {
    const query = artistQuery.trim().toLocaleLowerCase()
    const list = query
      ? (facets?.availableArtists ?? []).filter((artist) =>
        artist.name.toLocaleLowerCase().includes(query))
      : facets?.availableArtists ?? []
    return list.slice(0, 120)
  }, [artistQuery, facets])

  function toggle(current: Set<string>, value: string, setter: (next: Set<string>) => void) {
    const next = new Set(current)
    if (next.has(value)) next.delete(value)
    else next.add(value)
    setter(next)
  }

  function parseYear(value: string): number | null {
    const parsed = Number(value.trim())
    return value.trim() && Number.isInteger(parsed) && parsed >= 1 && parsed <= 3000
      ? parsed
      : null
  }

  async function save() {
    if (busy || !name.trim()) return
    setBusy(true)
    setError('')
    const rules: SmartPlaylistRules = {
      genres: [...genres],
      origins: [...origins],
      artists: [...artists],
      yearFrom: parseYear(yearFrom),
      yearTo: parseYear(yearTo),
      minRating: minRating ? Number(minRating) : null,
      likedOnly,
      unplayedOnly,
      sort,
    }
    try {
      const details = initial
        ? await withAccessToken((token) =>
          updateSmartPlaylist(token, initial.id, name.trim(), rules))
        : await withAccessToken((token) =>
          createSmartPlaylist(token, name.trim(), rules))
      onSaved(details)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not save this smart playlist.')
    } finally {
      setBusy(false)
    }
  }

  async function remove() {
    if (!initial || busy) return
    setBusy(true)
    setError('')
    try {
      await withAccessToken((token) => deleteSmartPlaylist(token, initial.id))
      onDeleted?.(initial.id)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not delete this smart playlist.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !busy) onClose()
      }}
    >
      <section
        className="dialog smart-editor"
        role="dialog"
        aria-modal="true"
        aria-labelledby="smart-editor-title"
      >
        <header className="dialog__header smart-editor__header">
          <div>
            <h2 id="smart-editor-title">
              {initial ? 'Edit smart playlist' : 'New smart playlist'}
            </h2>
            <p className="dialog__note">
              Rules are evaluated live, so the playlist updates itself as your library changes.
            </p>
          </div>
          <button
            className="icon-button"
            type="button"
            aria-label="Close smart playlist editor"
            disabled={busy}
            onClick={onClose}
          >
            <Icon name="close" size={16} />
          </button>
        </header>

        <div className="smart-editor__body">
          <label className="smart-editor__field" htmlFor="smart-playlist-name">
            <span>Name</span>
            <input
              autoFocus
              id="smart-playlist-name"
              maxLength={100}
              onChange={(event) => setName(event.target.value)}
              placeholder="For example: Sunday morning"
              value={name}
            />
          </label>

          {loadingFacets ? (
            <p className="dialog__note" role="status">Loading your library tags…</p>
          ) : (
            <>
              <fieldset className="taste-group">
                <legend>Genres</legend>
                {(facets?.availableGenres.length ?? 0) === 0 ? (
                  <p className="dialog__note">No genre tags in the library yet.</p>
                ) : (
                  <div className="taste-chips">
                    {facets!.availableGenres.map((facet) => (
                      <label className="taste-chip" key={facet.id}>
                        <input
                          checked={genres.has(facet.id)}
                          onChange={() => toggle(genres, facet.id, setGenres)}
                          type="checkbox"
                        />
                        <span>{facet.label}</span>
                        <small>{facet.songCount}</small>
                      </label>
                    ))}
                  </div>
                )}
              </fieldset>

              <fieldset className="taste-group">
                <legend>Languages &amp; scenes</legend>
                {(facets?.availableOrigins.length ?? 0) === 0 ? (
                  <p className="dialog__note">No language or scene tags yet.</p>
                ) : (
                  <div className="taste-chips">
                    {facets!.availableOrigins.map((facet) => (
                      <label className="taste-chip" key={facet.id}>
                        <input
                          checked={origins.has(facet.id)}
                          onChange={() => toggle(origins, facet.id, setOrigins)}
                          type="checkbox"
                        />
                        <span>{facet.label}</span>
                        <small>{facet.songCount}</small>
                      </label>
                    ))}
                  </div>
                )}
              </fieldset>

              <fieldset className="taste-group">
                <legend>Artists</legend>
                <input
                  aria-label="Search artists for smart playlist"
                  className="taste-artist-search"
                  onChange={(event) => setArtistQuery(event.target.value)}
                  placeholder="Search artists"
                  type="search"
                  value={artistQuery}
                />
                {artists.size > 0 && (
                  <p className="dialog__note">
                    {artists.size} {artists.size === 1 ? 'artist' : 'artists'} selected
                  </p>
                )}
                <div className="taste-chip-list taste-chip-list--artists">
                  {artistMatches.map((artist) => (
                    <label className="taste-chip" key={artist.name}>
                      <input
                        checked={artists.has(artist.name)}
                        onChange={() => toggle(artists, artist.name, setArtists)}
                        type="checkbox"
                      />
                      <span>{artist.name}</span>
                      <small>{artist.songCount}</small>
                    </label>
                  ))}
                </div>
              </fieldset>
            </>
          )}

          <div className="smart-editor__row">
            <label className="smart-editor__field">
              <span>From year</span>
              <input
                inputMode="numeric"
                maxLength={4}
                onChange={(event) => setYearFrom(event.target.value)}
                placeholder="Any"
                value={yearFrom}
              />
            </label>
            <label className="smart-editor__field">
              <span>To year</span>
              <input
                inputMode="numeric"
                maxLength={4}
                onChange={(event) => setYearTo(event.target.value)}
                placeholder="Any"
                value={yearTo}
              />
            </label>
            <label className="smart-editor__field">
              <span>Minimum rating</span>
              <select
                onChange={(event) => setMinRating(event.target.value)}
                value={minRating}
              >
                <option value="">Any</option>
                <option value="1">1★ or higher</option>
                <option value="2">2★ or higher</option>
                <option value="3">3★ or higher</option>
                <option value="4">4★ or higher</option>
                <option value="5">5★ only</option>
              </select>
            </label>
            <label className="smart-editor__field">
              <span>Order</span>
              <select onChange={(event) => setSort(event.target.value as SmartPlaylistRules['sort'])} value={sort}>
                {sortOptions.map((option) => (
                  <option key={option.value} value={option.value}>{option.label}</option>
                ))}
              </select>
            </label>
          </div>

          <div className="smart-editor__checks">
            <label className="checkbox-row">
              <input
                checked={likedOnly}
                onChange={(event) => setLikedOnly(event.target.checked)}
                type="checkbox"
              />
              <span>Only songs I liked</span>
            </label>
            <label className="checkbox-row">
              <input
                checked={unplayedOnly}
                onChange={(event) => setUnplayedOnly(event.target.checked)}
                type="checkbox"
              />
              <span>Only songs I have not played yet</span>
            </label>
          </div>
        </div>

        {error && <p className="dialog__error" role="alert">{error}</p>}

        <footer className="dialog__footer smart-editor__footer">
          {initial?.custom && (
            <button
              className="danger-button smart-editor__delete"
              type="button"
              disabled={busy}
              onClick={() => void remove()}
            >
              Delete
            </button>
          )}
          <button
            className="dialog-secondary"
            type="button"
            disabled={busy}
            onClick={onClose}
          >
            Cancel
          </button>
          <button
            className="primary-button"
            type="button"
            disabled={busy || !name.trim()}
            onClick={() => void save()}
          >
            {busy ? 'Saving…' : initial ? 'Save changes' : 'Create smart playlist'}
          </button>
        </footer>
      </section>
    </div>
  )
}
