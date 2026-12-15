import { useEffect, useRef, useState, type FormEvent } from 'react'
import {
  getArtist,
  getPlaylist,
  searchUsers,
  sendChatMessage,
  type PlaylistSummary,
  type SendMessageInput,
  type Song,
  type UserSearchResult,
} from './api'
import { Avatar } from './Avatar'
import { CoverArt } from './CoverArt'
import { PlaylistCover } from './PlaylistCover'
import { Icon } from './Icon'
import { playlistFileName, serializePlaylistFile } from './playlistFile'

export type ShareTarget =
  | { kind: 'song'; song: Song }
  | { kind: 'artist'; artist: string }
  | { kind: 'album'; album: string; artist: string | null; cover: Song | null; coverUrl: string | null; deezerUrl: string | null }
  | { kind: 'playlist'; playlist: PlaylistSummary; cover: Song | null }

function targetTitle(target: ShareTarget): string {
  switch (target.kind) {
    case 'song': return target.song.title
    case 'artist': return target.artist
    case 'album': return target.album
    case 'playlist': return target.playlist.name
  }
}

function targetLabel(target: ShareTarget): string {
  switch (target.kind) {
    case 'song': return target.song.artist || 'Song'
    case 'artist': return 'Artist'
    case 'album': return target.artist || 'Album'
    case 'playlist': return `Playlist · ${target.playlist.songCount} songs`
  }
}

function targetCover(target: ShareTarget): Song | null {
  if (target.kind === 'song') return target.song
  if (target.kind === 'album') return target.cover
  if (target.kind === 'playlist') return target.cover
  return null
}

export function ShareDialog({
  accessToken,
  currentUserId,
  target,
  onClose,
}: {
  accessToken: string
  currentUserId: string
  target: ShareTarget
  onClose: () => void
}) {
  const [query, setQuery] = useState('')
  const [results, setResults] = useState<UserSearchResult[]>([])
  const [searching, setSearching] = useState(false)
  // Several friends can be picked at once; each gets its own card on send.
  const [selected, setSelected] = useState<UserSearchResult[]>([])
  const [note, setNote] = useState('')
  const [sending, setSending] = useState(false)
  const [error, setError] = useState('')
  const [sent, setSent] = useState(false)
  const [artistPhoto, setArtistPhoto] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState('')
  const inputRef = useRef<HTMLInputElement | null>(null)
  const cover = targetCover(target)
  const artistName = target.kind === 'artist' ? target.artist : null
  const placeholderIcon = target.kind === 'artist'
    ? 'users'
    : target.kind === 'playlist' ? 'library' : 'music'
  const availableResults = results.filter(
    (row) => !selected.some((person) => person.userId === row.userId),
  )

  useEffect(() => {
    inputRef.current?.focus()
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  useEffect(() => {
    if (!artistName) return
    let active = true
    getArtist(accessToken, artistName)
      .then((profile) => {
        if (active) setArtistPhoto(profile.pictureUrl)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [accessToken, artistName])

  useEffect(() => {
    if (query.trim().length < 2) return

    let active = true
    const timer = window.setTimeout(async () => {
      setSearching(true)
      try {
        const rows = await searchUsers(accessToken, query.trim())
        if (active) {
          setResults(rows.filter((row) => row.userId !== currentUserId))
          setError('')
        }
      } catch (cause) {
        if (active) setError(cause instanceof Error ? cause.message : 'Could not search accounts.')
      } finally {
        if (active) setSearching(false)
      }
    }, 220)

    return () => {
      active = false
      window.clearTimeout(timer)
    }
  }, [accessToken, currentUserId, query])

  function addRecipient(person: UserSearchResult) {
    setSelected((current) => current.some((row) => row.userId === person.userId)
      ? current
      : [...current, person])
  }

  function removeRecipient(userId: string) {
    setSelected((current) => current.filter((row) => row.userId !== userId))
  }

  /** Saves the playlist as a plain file another server can import. */
  async function downloadPlaylistFile() {
    if (target.kind !== 'playlist' || exporting) return
    setExporting(true)
    setExportError('')
    try {
      const details = await getPlaylist(accessToken, target.playlist.id)
      const file = serializePlaylistFile(details)
      const blob = new Blob([file], { type: 'application/json' })
      const url = URL.createObjectURL(blob)
      const anchor = document.createElement('a')
      anchor.href = url
      anchor.download = playlistFileName(details.name)
      document.body.append(anchor)
      anchor.click()
      anchor.remove()
      window.setTimeout(() => URL.revokeObjectURL(url), 0)
    } catch (cause) {
      setExportError(cause instanceof Error
        ? cause.message
        : 'Could not prepare the playlist file.')
    } finally {
      setExporting(false)
    }
  }

  async function send(event: FormEvent) {
    event.preventDefault()
    if (selected.length === 0 || sending) return

    const input: SendMessageInput = {
      // Replaced per recipient below; the shared card is built once.
      recipientUserId: '',
      kind: target.kind,
      text: note.trim() || null,
      ...(target.kind === 'song' ? { songId: target.song.id } : {}),
      ...(target.kind === 'artist' ? { artist: target.artist } : {}),
      ...(target.kind === 'album'
        ? {
          album: target.album,
          albumArtist: target.artist,
          songId: target.cover?.id ?? null,
          albumCoverUrl: target.coverUrl,
          albumUrl: target.deezerUrl,
        }
        : {}),
      ...(target.kind === 'playlist' ? { playlistId: target.playlist.id } : {}),
    }

    setSending(true)
    try {
      const outcomes = await Promise.allSettled(
        selected.map((person) => sendChatMessage(accessToken, {
          ...input,
          recipientUserId: person.userId,
        })),
      )
      const failed = selected.filter((_, index) => outcomes[index]?.status === 'rejected')
      if (failed.length === 0) {
        setSent(true)
        setError('')
        window.setTimeout(onClose, 900)
      } else {
        // Keep only the ones that failed so a retry does not resend to everyone.
        setSelected(failed)
        setError(
          failed.length === selected.length
            ? 'Could not send that. Try again.'
            : `Could not send to ${failed.map((person) => person.username).join(', ')}.`,
        )
      }
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not send that.')
    } finally {
      setSending(false)
    }
  }

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog share-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="share-dialog-title"
      >
        <header className="dialog__header share-dialog__header">
          <div>
            <h2 id="share-dialog-title">Send to a friend</h2>
            <p>Everyone you pick gets a card in their messages.</p>
          </div>
          <button className="icon-button" type="button" aria-label="Close share" onClick={onClose}>
            <Icon name="close" size={16} />
          </button>
        </header>

        <div className="share-dialog__body">
          <div className="share-preview">
            {target.kind === 'playlist'
              ? (
                <PlaylistCover
                  accessToken={accessToken}
                  playlistId={target.playlist.id}
                  hasCover={target.playlist.hasCover ?? false}
                  fallbackSong={target.cover ?? undefined}
                  revision={Date.parse(target.playlist.updatedAt) || 0}
                  size="sm"
                />
              )
              : cover
                ? <CoverArt accessToken={accessToken} size="sm" song={cover} />
                : artistName && artistPhoto
                  ? <img className="share-preview__photo" src={artistPhoto} alt="" />
                  : target.kind === 'album' && target.coverUrl
                    ? <img className="share-preview__photo" src={target.coverUrl} alt="" />
                    : (
                      <span className="share-preview__tile">
                        <Icon name={placeholderIcon} size={22} />
                      </span>
                    )}
            <span className="share-preview__text">
              <strong>{targetTitle(target)}</strong>
              <span>{targetLabel(target)}</span>
            </span>
          </div>

          {target.kind === 'playlist' && (
            <p className="share-export">
              <button
                className="text-button"
                type="button"
                disabled={exporting}
                onClick={() => void downloadPlaylistFile()}
              >
                <Icon name="download" size={14} />
                {exporting ? 'Preparing the file…' : 'Download playlist file'}
              </button>
              <span> Import it on another server to copy the songs it has.</span>
            </p>
          )}
          {exportError && <p className="share-dialog__error" role="alert">{exportError}</p>}

          {selected.length > 0 && (
            <div className="share-chosen" aria-label="Recipients">
              {selected.map((person) => (
                <span className="share-chosen__chip" key={person.userId}>
                  <Avatar
                    accessToken={accessToken}
                    hasAvatar={person.hasAvatar}
                    name={person.username}
                    size={22}
                    userId={person.userId}
                  />
                  <span className="share-chosen__name">{person.username}</span>
                  <button
                    className="share-chosen__remove"
                    type="button"
                    aria-label={`Remove ${person.username}`}
                    onClick={() => removeRecipient(person.userId)}
                  >
                    <Icon name="close" size={12} />
                  </button>
                </span>
              ))}
            </div>
          )}

          <label className="search-field share-search-dialog">
            <Icon name="search" size={16} />
            <input
              aria-label="Search friends"
              onChange={(event) => {
                const value = event.target.value
                setQuery(value)
                if (value.trim().length < 2) setResults([])
              }}
              placeholder={selected.length > 0 ? 'Add another friend' : 'Search a friend by username'}
              ref={inputRef}
              type="search"
              value={query}
            />
          </label>

          {query.trim().length >= 2 && (
            <ul className="share-results" aria-label="Friends">
              {availableResults.map((row) => (
                <li key={row.userId}>
                  <button type="button" onClick={() => addRecipient(row)}>
                    <Avatar
                      accessToken={accessToken}
                      hasAvatar={row.hasAvatar}
                      name={row.username}
                      size={30}
                      userId={row.userId}
                    />
                    <span className="share-person__text">
                      <strong>{row.username}</strong>
                      <span>{row.isOnline ? 'Online' : 'Offline'}</span>
                    </span>
                    <Icon name="plus" size={14} />
                  </button>
                </li>
              ))}
              {!searching && availableResults.length === 0 && (
                <li className="share-results__empty">
                  {results.length > 0
                    ? 'Everyone matching is already added.'
                    : 'No account matches that name.'}
                </li>
              )}
            </ul>
          )}

          <form className="share-form" onSubmit={(event) => void send(event)}>
            <input
              aria-label="Add a note"
              maxLength={500}
              onChange={(event) => setNote(event.target.value)}
              placeholder="Add a note (optional)"
              value={note}
            />
            <button className="primary-button" type="submit" disabled={selected.length === 0 || sending || sent}>
              {sent
                ? 'Sent!'
                : sending
                  ? 'Sending…'
                  : selected.length > 1
                    ? `Send to ${selected.length}`
                    : 'Send'}
            </button>
          </form>
          {error && <p className="share-dialog__error" role="alert">{error}</p>}
        </div>
      </section>
    </div>
  )
}
