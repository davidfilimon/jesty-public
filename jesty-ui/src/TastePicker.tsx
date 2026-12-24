import { useEffect, useMemo, useState } from 'react'
import { createPortal } from 'react-dom'
import type { TasteProfile } from './api'
import { Icon } from './Icon'

export interface TasteSelection {
  genres: string[]
  origins: string[]
  artists: string[]
}

/**
 * Shared genre/language/artist picker used by the first-run onboarding and by
 * the Profile taste card. Every section is optional: leaving it empty keeps
 * everything in the library welcome.
 */
const tasteSteps = ['Genres', 'Languages & scenes', 'Artists'] as const

export function TastePickerDialog({
  profile,
  mode = 'profile',
  busy = false,
  error = '',
  onSave,
  onSkip,
  onClose,
}: {
  profile: TasteProfile
  mode?: 'onboarding' | 'profile'
  busy?: boolean
  error?: string
  onSave: (selection: TasteSelection) => void
  onSkip?: () => void
  onClose?: () => void
}) {
  const [step, setStep] = useState(0)
  const [genres, setGenres] = useState<Set<string>>(() => new Set(profile.genres))
  const [origins, setOrigins] = useState<Set<string>>(() => new Set(profile.origins))
  const [artists, setArtists] = useState<Set<string>>(() => new Set(profile.artists))
  const [artistQuery, setArtistQuery] = useState('')
  const lastStep = tasteSteps.length - 1

  useEffect(() => {
    if (typeof document === 'undefined') return
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && onClose && !busy) {
        event.preventDefault()
        onClose()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => {
      document.body.style.overflow = previousOverflow
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [busy, onClose])

  const artistMatches = useMemo(() => {
    const query = artistQuery.trim().toLocaleLowerCase()
    const list = query
      ? profile.availableArtists.filter((artist) =>
        artist.name.toLocaleLowerCase().includes(query))
      : profile.availableArtists
    return list.slice(0, 120)
  }, [artistQuery, profile.availableArtists])

  function toggle(
    current: Set<string>,
    value: string,
    setter: (next: Set<string>) => void,
  ) {
    const next = new Set(current)
    if (next.has(value)) next.delete(value)
    else next.add(value)
    setter(next)
  }

  const content = (
    <div
      className="dialog-scrim dialog-scrim--taste"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && onClose && !busy) onClose()
      }}
    >
      <section
        className="dialog taste-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="taste-dialog-title"
      >
        <header className="dialog__header taste-dialog__header">
          <div>
            <h2 id="taste-dialog-title">
              {mode === 'onboarding' ? 'Pick what you want to hear' : 'Your taste'}
            </h2>
            <p className="dialog__note">
              Choose genres, languages or artists you want in recommendations, smart
              playlists and Daily mixes. Leave a section empty to keep everything.
            </p>
            <p className="dialog__note taste-dialog__step">
              Step {step + 1} of {tasteSteps.length} · {tasteSteps[step]}
            </p>
          </div>
          {onClose && (
            <button
              className="icon-button"
              type="button"
              aria-label="Close taste picker"
              disabled={busy}
              onClick={onClose}
            >
              <Icon name="close" size={16} />
            </button>
          )}
        </header>

        <nav className="taste-dialog__steps" aria-label="Taste sections">
          {tasteSteps.map((label, index) => (
            <button
              key={label}
              className={`taste-dialog__step-button${step === index ? ' taste-dialog__step-button--active' : ''}`}
              type="button"
              disabled={busy}
              aria-current={step === index ? 'step' : undefined}
              onClick={() => setStep(index)}
            >
              {index + 1}. {label}
            </button>
          ))}
        </nav>

        <div className="taste-dialog__body">
          {step === 0 && (
            <fieldset className="taste-group">
              <legend>Genres</legend>
              {profile.availableGenres.length === 0 ? (
                <p className="dialog__note">No genre tags have been found in the library yet.</p>
              ) : (
                <div className="taste-chips">
                  {profile.availableGenres.map((facet) => (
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
          )}

          {step === 1 && (
            <fieldset className="taste-group">
              <legend>Languages &amp; scenes</legend>
              {profile.availableOrigins.length === 0 ? (
                <p className="dialog__note">No language or scene tags have been found yet.</p>
              ) : (
                <div className="taste-chips">
                  {profile.availableOrigins.map((facet) => (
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
          )}

          {step === 2 && (
            <fieldset className="taste-group">
              <legend>Artists</legend>
              {profile.availableArtists.length === 0 ? (
                <p className="dialog__note">Artists appear here once songs are indexed.</p>
              ) : (
                <>
                  <input
                    aria-label="Search artists"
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
                    {artistMatches.length === 0 && (
                      <p className="dialog__note">No artists match that search.</p>
                    )}
                  </div>
                </>
              )}
            </fieldset>
          )}
        </div>

        {error && <p className="dialog__error" role="alert">{error}</p>}

        <footer className="dialog__footer taste-dialog__footer">
          {onSkip && (
            <button
              className="dialog-secondary"
              type="button"
              disabled={busy}
              onClick={onSkip}
            >
              Skip — show everything
            </button>
          )}
          {onClose && (
            <button
              className="dialog-secondary"
              type="button"
              disabled={busy}
              onClick={onClose}
            >
              Cancel
            </button>
          )}
          {step > 0 && (
            <button
              className="dialog-secondary"
              type="button"
              disabled={busy}
              onClick={() => setStep((current) => Math.max(0, current - 1))}
            >
              Back
            </button>
          )}
          {step < lastStep ? (
            <button
              className="primary-button"
              type="button"
              disabled={busy}
              onClick={() => setStep((current) => Math.min(lastStep, current + 1))}
            >
              Next
            </button>
          ) : (
            <button
              className="primary-button"
              type="button"
              disabled={busy}
              onClick={() => onSave({
                genres: [...genres],
                origins: [...origins],
                artists: [...artists],
              })}
            >
              {busy
                ? 'Saving…'
                : mode === 'onboarding' ? 'Save and start listening' : 'Save taste'}
            </button>
          )}
        </footer>
      </section>
    </div>
  )

  return typeof document !== 'undefined' ? createPortal(content, document.body) : content
}
