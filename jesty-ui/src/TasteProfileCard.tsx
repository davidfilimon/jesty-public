import { useEffect, useState } from 'react'
import {
  getTasteProfile,
  updateTasteProfile,
  type TasteProfile,
  type WithAccessToken,
} from './api'
import { TastePickerDialog, type TasteSelection } from './TastePicker'

/**
 * Profile card for the taste allow-lists. It edits the same profile the
 * first-run onboarding writes, so the listener can change restrictions later.
 */
export function TasteProfileCard({
  withAccessToken,
  onSaved,
}: {
  withAccessToken: WithAccessToken
  onSaved?: () => void
}) {
  const [profile, setProfile] = useState<TasteProfile | null>(null)
  const [loading, setLoading] = useState(true)
  const [editing, setEditing] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    let active = true
    withAccessToken((accessToken) => getTasteProfile(accessToken))
      .then((result) => {
        if (!active) return
        setProfile(result)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load your taste profile.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  async function save(selection: TasteSelection) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const next = await withAccessToken((accessToken) => updateTasteProfile(accessToken, selection))
      setProfile(next)
      setEditing(false)
      setNotice('Your taste is updated. Recommendations follow it now.')
      onSaved?.()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not save your taste.')
    } finally {
      setBusy(false)
    }
  }

  const hasLibrary = profile !== null
    && (profile.availableGenres.length > 0
      || profile.availableOrigins.length > 0
      || profile.availableArtists.length > 0)
  const genreLabels = new Map((profile?.availableGenres ?? []).map((facet) => [facet.id, facet.label]))
  const originLabels = new Map((profile?.availableOrigins ?? []).map((facet) => [facet.id, facet.label]))
  const selectedGenres = (profile?.genres ?? []).map((id) => genreLabels.get(id) ?? id)
  const selectedOrigins = (profile?.origins ?? []).map((id) => originLabels.get(id) ?? id)
  const selectedArtists = profile?.artists ?? []
  const hasSelections = selectedGenres.length > 0
    || selectedOrigins.length > 0
    || selectedArtists.length > 0

  return (
    <section className="profile-card profile-form" aria-labelledby="taste-profile-heading">
      <div>
        <h2 id="taste-profile-heading">Your taste</h2>
        <p>
          Choose the genres, languages and artists you want in recommendations, smart
          playlists and Daily mixes. Leave it empty to hear everything on the server.
        </p>
      </div>
      {error && <div className="notice notice--error" role="alert">{error}</div>}
      {notice && <div className="notice notice--success" role="status">{notice}</div>}
      {loading ? (
        <div className="library-state" role="status">Loading your taste…</div>
      ) : profile ? (
        <>
          {!hasLibrary ? (
            <p className="dialog__note">
              Add some songs to the server first, then you can pick genres, languages
              and artists here.
            </p>
          ) : (
            <div className="taste-summary">
              {!hasSelections ? (
                <span>Everything is welcome right now.</span>
              ) : (
                <>
                  {selectedGenres.length > 0 && (
                    <span><strong>Genres:</strong> {selectedGenres.join(', ')}</span>
                  )}
                  {selectedOrigins.length > 0 && (
                    <span><strong>Languages:</strong> {selectedOrigins.join(', ')}</span>
                  )}
                  {selectedArtists.length > 0 && (
                    <span>
                      <strong>Artists:</strong>{' '}
                      {selectedArtists.slice(0, 5).join(', ')}
                      {selectedArtists.length > 5 ? ` +${selectedArtists.length - 5}` : ''}
                    </span>
                  )}
                </>
              )}
            </div>
          )}
          <div className="profile-form__actions">
            <button
              className="primary-button"
              type="button"
              disabled={!hasLibrary || busy}
              onClick={() => setEditing(true)}
            >
              Edit taste
            </button>
          </div>
        </>
      ) : null}
      {editing && profile && (
        <TastePickerDialog
          busy={busy}
          error={error}
          mode="profile"
          onClose={() => {
            if (!busy) setEditing(false)
          }}
          onSave={(selection) => void save(selection)}
          profile={profile}
        />
      )}
    </section>
  )
}
