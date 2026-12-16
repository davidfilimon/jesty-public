import { useEffect, useState } from 'react'
import {
  dismissSharedPlaylist,
  getSharedPlaylist,
  getSharedPlaylists,
  importSharedPlaylist,
  restoreSharedPlaylist,
  type SharedPlaylistDetails,
  type SharedPlaylistInfo,
  type WithAccessToken,
} from './api'
import { Icon } from './Icon'

function formatDuration(seconds: number | null): string {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds < 0) return '—'
  const total = Math.round(seconds)
  const minutes = Math.floor(total / 60)
  const rest = total % 60
  return `${minutes}:${rest.toString().padStart(2, '0')}`
}

/**
 * Browses the playlists a synced server offers. A listener can look inside a
 * playlist before deciding: adding copies it into their own library, while
 * "Not for me" keeps it available but stops the bell from asking.
 */
export function SharedPlaylistsDialog({
  withAccessToken,
  initialId,
  onClose,
  onOpenPlaylist,
  onChanged,
}: {
  withAccessToken: WithAccessToken
  initialId: string | null
  onClose: () => void
  onOpenPlaylist: (playlistId: string) => void
  onChanged: () => void
}) {
  const [playlists, setPlaylists] = useState<SharedPlaylistInfo[]>([])
  const [loadingList, setLoadingList] = useState(true)
  const [selectedId, setSelectedId] = useState<string | null>(initialId)
  const [details, setDetails] = useState<SharedPlaylistDetails | null>(null)
  const [loadingDetails, setLoadingDetails] = useState(Boolean(initialId))
  const [busy, setBusy] = useState<{ id: string; kind: 'add' | 'dismiss' | 'restore' } | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    let active = true
    withAccessToken((token) => getSharedPlaylists(token))
      .then((items) => {
        if (!active) return
        setPlaylists(Array.isArray(items) ? items : [])
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load the shared playlists.')
        }
      })
      .finally(() => {
        if (active) setLoadingList(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  useEffect(() => {
    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape' && !busy) onClose()
    }
    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [busy, onClose])

  useEffect(() => {
    if (!selectedId) return

    let active = true
    withAccessToken((token) => getSharedPlaylist(token, selectedId))
      .then((result) => {
        if (!active) return
        setDetails(result)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load that playlist.')
        }
      })
      .finally(() => {
        if (active) setLoadingDetails(false)
      })

    return () => {
      active = false
    }
  }, [selectedId, withAccessToken])

  function selectPlaylist(id: string | null) {
    setSelectedId(id)
    setDetails(null)
    setLoadingDetails(Boolean(id))
    setError('')
  }

  function patchPlaylist(id: string, patch: Partial<SharedPlaylistInfo>) {
    setPlaylists((current) => current.map((item) => (item.id === id ? { ...item, ...patch } : item)))
    setDetails((current) => (current && current.id === id ? { ...current, ...patch } : current))
  }

  async function add(item: SharedPlaylistDetails | SharedPlaylistInfo) {
    if (busy) return
    setBusy({ id: item.id, kind: 'add' })
    setError('')
    setNotice('')
    try {
      const result = await withAccessToken((token) => importSharedPlaylist(token, item.id))
      patchPlaylist(item.id, { imported: true, localPlaylistId: result.playlistId, dismissed: false })
      onChanged()
      onOpenPlaylist(result.playlistId)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not add that playlist.')
    } finally {
      setBusy(null)
    }
  }

  async function dismiss(item: SharedPlaylistDetails | SharedPlaylistInfo) {
    if (busy) return
    setBusy({ id: item.id, kind: 'dismiss' })
    setError('')
    setNotice('')
    try {
      await withAccessToken((token) => dismissSharedPlaylist(token, item.id))
      patchPlaylist(item.id, { dismissed: true })
      setNotice('Hidden from your suggestions.')
      onChanged()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not hide that playlist.')
    } finally {
      setBusy(null)
    }
  }

  async function restore(item: SharedPlaylistDetails | SharedPlaylistInfo) {
    if (busy) return
    setBusy({ id: item.id, kind: 'restore' })
    setError('')
    setNotice('')
    try {
      await withAccessToken((token) => restoreSharedPlaylist(token, item.id))
      patchPlaylist(item.id, { dismissed: false })
      setNotice('Added back to your suggestions.')
      onChanged()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not restore that playlist.')
    } finally {
      setBusy(null)
    }
  }

  const visiblePlaylists = playlists.filter((item) => !item.dismissed)

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !busy) onClose()
      }}
    >
      <section
        className="dialog shared-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="shared-dialog-title"
      >
        <header className="shared-dialog__header">
          <div>
            <h2 id="shared-dialog-title">Playlists from your synced server</h2>
            <p>Listen before copying one into your library.</p>
          </div>
          <button
            className="icon-button"
            type="button"
            disabled={Boolean(busy)}
            onClick={onClose}
            aria-label="Close shared playlists"
          >
            <Icon name="close" size={16} />
          </button>
        </header>

        {selectedId ? (
          <div className="shared-dialog__details">
            <div className="shared-dialog__bar">
              <button
                className="shared-dialog__back"
                type="button"
                disabled={Boolean(busy)}
                onClick={() => selectPlaylist(null)}
              >
                <Icon name="previous" size={14} />
                <span>All playlists</span>
              </button>
              {details && (
                <span className="shared-dialog__count">
                  {details.songCount} {details.songCount === 1 ? 'song' : 'songs'}
                </span>
              )}
            </div>

            {loadingDetails && <p className="dialog__note" role="status">Loading the playlist…</p>}

            {details && (
              <>
                <div className="shared-dialog__hero">
                  <span className="shared-dialog__art" aria-hidden="true">
                    <Icon name="music" size={22} />
                  </span>
                  <div className="shared-dialog__hero-text">
                    <strong>{details.name}</strong>
                    <span>
                      {details.peerName} · {details.availableSongCount} of {details.songCount} songs copied
                    </span>
                  </div>
                </div>

                <div className="shared-dialog__actions">
                  {details.imported && details.localPlaylistId ? (
                    <button
                      className="primary-button"
                      type="button"
                      onClick={() => onOpenPlaylist(details.localPlaylistId ?? '')}
                    >
                      <Icon name="play" size={14} />
                      Open playlist
                    </button>
                  ) : details.imported ? (
                    <span className="shared-dialog__state">
                      <Icon name="check" size={14} />
                      Already in your playlists
                    </span>
                  ) : (
                    <button
                      className="primary-button"
                      type="button"
                      disabled={Boolean(busy) || details.availableSongCount === 0}
                      onClick={() => void add(details)}
                    >
                      <Icon name="plus" size={14} />
                      {busy?.id === details.id && busy.kind === 'add' ? 'Adding…' : 'Add to my library'}
                    </button>
                  )}
                  {!details.imported && (details.dismissed ? (
                    <button
                      className="dialog-secondary"
                      type="button"
                      disabled={Boolean(busy)}
                      onClick={() => void restore(details)}
                    >
                      {busy?.id === details.id && busy.kind === 'restore'
                        ? 'Restoring…'
                        : 'Restore to suggestions'}
                    </button>
                  ) : (
                    <button
                      className="dialog-secondary"
                      type="button"
                      disabled={Boolean(busy)}
                      onClick={() => void dismiss(details)}
                    >
                      {busy?.id === details.id && busy.kind === 'dismiss'
                        ? 'Hiding…'
                        : 'Not for me'}
                    </button>
                  ))}
                </div>

                {details.availableSongCount === 0 && (
                  <p className="dialog__note">
                    None of these tracks could be copied from the server yet. Sync it
                    again from Profile › Server.
                  </p>
                )}

                <ol className="shared-tracks">
                  {details.songs.map((track, index) => (
                    <li
                      key={`${index}-${track.songId ?? track.title}`}
                      className={`shared-track${track.available ? '' : ' shared-track--missing'}`}
                    >
                      <span className="shared-track__index">{index + 1}</span>
                      <div className="shared-track__text">
                        <strong>{track.title}</strong>
                        <span>
                          {track.artist ?? 'Unknown artist'}
                          {track.album ? ` · ${track.album}` : ''}
                          {track.available ? '' : ' · not copied'}
                        </span>
                      </div>
                      <span className="shared-track__time">{formatDuration(track.durationSeconds)}</span>
                    </li>
                  ))}
                </ol>
              </>
            )}
          </div>
        ) : (
          <div className="shared-dialog__list">
            {loadingList && <p className="dialog__note" role="status">Loading playlists…</p>}
            {!loadingList && visiblePlaylists.length === 0 && (
              <p className="dialog__note">
                {playlists.length === 0
                  ? 'No playlists have been shared yet. When an admin syncs another server they appear here.'
                  : 'No playlists waiting for you right now.'}
              </p>
            )}
            <ul className="shared-playlists__list">
              {visiblePlaylists.map((item) => (
                <li key={item.id} className="shared-playlist">
                  <span className="shared-playlist__art" aria-hidden="true">
                    <Icon name="music" size={16} />
                  </span>
                  <button
                    className="shared-playlist__open"
                    type="button"
                    onClick={() => selectPlaylist(item.id)}
                  >
                    <strong>{item.name}</strong>
                    <span>
                      {item.peerName} · {item.availableSongCount} of {item.songCount} songs
                    </span>
                  </button>
                  {item.imported ? (
                    <span className="shared-playlist__badge shared-playlist__badge--added">
                      <Icon name="check" size={12} />
                      Added
                    </span>
                  ) : (
                    <button
                      className="primary-button shared-playlist__add"
                      type="button"
                      disabled={Boolean(busy) || item.availableSongCount === 0}
                      onClick={() => void add(item)}
                    >
                      {busy?.id === item.id && busy.kind === 'add' ? 'Adding…' : 'Add'}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </div>
        )}

        {notice && <p className="dialog__note" role="status">{notice}</p>}
        {error && <p className="dialog__error" role="alert">{error}</p>}
      </section>
    </div>
  )
}
