import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { PlaylistSummary, Song } from './api'
import { Icon } from './Icon'

const menuWidth = 220

/**
 * Right-click menu for a song. Every action is optional: a library row offers
 * playback, likes, playlists and deletion, a Home card also offers recommendation
 * feedback, and a queue row swaps or removes its own entry. "Add to playlist"
 * switches the menu to a list of playlists instead of opening a floating submenu,
 * which also works with a long press on a phone.
 */
export function SongContextMenu({
  song,
  x,
  y,
  onClose,
  onPlay,
  onPlayNext,
  onAddToQueue,
  onOpenAlbum,
  onOpenArtist,
  onSimilarSongs,
  onToggleLike,
  isLiked = false,
  rating = 0,
  onRate,
  playlists,
  onAddToPlaylist,
  onRemoveFromPlaylist,
  onShare,
  onMoreLikeThis,
  onNotForMe,
  onDeleteSong,
  onReplaceInQueue,
  onRemoveFromQueue,
}: {
  song: Song
  x: number
  y: number
  onClose: () => void
  onPlay?: (song: Song) => void
  onPlayNext?: (song: Song) => void
  onAddToQueue?: (song: Song) => void
  onOpenAlbum?: (song: Song) => void
  onOpenArtist?: (song: Song) => void
  onSimilarSongs?: (song: Song) => void
  onToggleLike?: (song: Song) => void
  isLiked?: boolean
  /** Current 1–5 star rating, or 0 when unrated. */
  rating?: number
  /** Set (1–5) or clear (0) this listener's star rating. */
  onRate?: (song: Song, rating: number) => void
  playlists?: PlaylistSummary[]
  onAddToPlaylist?: (song: Song, playlistId: string) => void
  onRemoveFromPlaylist?: (song: Song) => void
  onShare?: (song: Song) => void
  onMoreLikeThis?: (song: Song) => void
  onNotForMe?: (song: Song) => void
  onDeleteSong?: (song: Song) => void
  onReplaceInQueue?: () => void
  onRemoveFromQueue?: () => void
}) {
  const menuRef = useRef<HTMLDivElement>(null)
  const onCloseRef = useRef(onClose)
  // Tied to the song id rather than reset by an effect: opening a menu for another
  // song starts on the actions view automatically.
  const [playlistSongId, setPlaylistSongId] = useState<string | null>(null)
  const showPlaylists = playlistSongId === song.id
  useEffect(() => {
    onCloseRef.current = onClose
  })

  const canAddToPlaylist = onAddToPlaylist !== undefined
    && playlists !== undefined
    && playlists.length > 0

  const actions = [
    onPlay !== undefined,
    onPlayNext !== undefined,
    onAddToQueue !== undefined,
    onToggleLike !== undefined,
    onRate !== undefined,
    canAddToPlaylist,
    Boolean(onOpenAlbum && song.album),
    onOpenArtist !== undefined,
    onSimilarSongs !== undefined,
    onShare !== undefined,
    onMoreLikeThis !== undefined,
    onNotForMe !== undefined,
    onRemoveFromPlaylist !== undefined,
    onDeleteSong !== undefined,
    onReplaceInQueue !== undefined,
    onRemoveFromQueue !== undefined,
  ].filter(Boolean).length

  // Clamp inside the viewport so the menu never opens off-screen. The playlist
  // list is counted separately because switching views changes the height.
  const rows = showPlaylists ? (playlists?.length ?? 0) + 1 : actions
  // The estimate is only a first guess: long playlist names and wrapped labels
  // make the real menu taller, and a menu that starts too low gets clipped.
  const [measuredHeight, setMeasuredHeight] = useState<number | null>(null)
  useLayoutEffect(() => {
    const node = menuRef.current
    if (!node) return
    const height = node.getBoundingClientRect().height
    if (height > 0) setMeasuredHeight(height)
  }, [rows, song.id])
  const menuHeight = measuredHeight ?? 48 + rows * 32
  const left = Math.max(8, Math.min(x, window.innerWidth - menuWidth - 8))
  const top = Math.max(8, Math.min(y, window.innerHeight - menuHeight - 8))

  useEffect(() => {
    // A mobile long-press can nudge the page while the browser UI settles; ignore
    // the first moments so the menu does not close the instant it opens.
    const ignoreUntil = Date.now() + 350
    const close = () => onCloseRef.current()
    const closeOnPointer = (event: PointerEvent) => {
      if (Date.now() < ignoreUntil) return
      if (menuRef.current?.contains(event.target as Node)) return
      close()
    }
    const closeOnScroll = () => {
      if (Date.now() >= ignoreUntil) close()
    }
    const handleKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close()
    }

    window.addEventListener('pointerdown', closeOnPointer, true)
    window.addEventListener('resize', close)
    window.addEventListener('scroll', closeOnScroll, true)
    window.addEventListener('keydown', handleKey)
    return () => {
      window.removeEventListener('pointerdown', closeOnPointer, true)
      window.removeEventListener('resize', close)
      window.removeEventListener('scroll', closeOnScroll, true)
      window.removeEventListener('keydown', handleKey)
    }
  }, [])

  return (
    <div
      className="song-context-menu"
      onMouseDown={(event) => event.stopPropagation()}
      onClick={(event) => event.stopPropagation()}
      onContextMenu={(event) => event.preventDefault()}
      ref={menuRef}
      role="menu"
      aria-label={showPlaylists ? `Add ${song.title} to a playlist` : `Actions for ${song.title}`}
      style={{ left, top }}
    >
      <p className="song-context-menu__title" title={song.title}>
        {showPlaylists ? 'Add to playlist' : song.title}
      </p>

      {showPlaylists ? (
        <>
          <button
            className="song-context-menu__item"
            type="button"
            role="menuitem"
            onClick={() => setPlaylistSongId(null)}
          >
            <Icon name="previous" size={15} />
            <span className="song-context-menu__label">Back</span>
          </button>
          <div className="song-context-menu__list">
            {(playlists ?? []).map((playlist) => (
              <button
                key={playlist.id}
                className="song-context-menu__item"
                type="button"
                role="menuitem"
                onClick={() => {
                  onAddToPlaylist?.(song, playlist.id)
                  onClose()
                }}
              >
                <Icon name="music" size={15} />
                <span className="song-context-menu__label">{playlist.name}</span>
              </button>
            ))}
          </div>
        </>
      ) : (
        <>
          {onPlay && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onPlay(song)
                onClose()
              }}
            >
              <Icon name="play" size={15} />
              <span className="song-context-menu__label">Play</span>
            </button>
          )}
          {onPlayNext && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onPlayNext(song)
                onClose()
              }}
            >
              <Icon name="skipNext" size={15} />
              <span className="song-context-menu__label">Play next</span>
            </button>
          )}
          {onAddToQueue && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onAddToQueue(song)
                onClose()
              }}
            >
              <Icon name="plus" size={15} />
              <span className="song-context-menu__label">Add to queue</span>
            </button>
          )}
          {onToggleLike && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onToggleLike(song)
                onClose()
              }}
            >
              <Icon name="heart" size={15} />
              <span className="song-context-menu__label">
                {isLiked ? 'Remove from liked' : 'Like'}
              </span>
            </button>
          )}
          {onRate && (
            <div
              className="song-context-menu__rating"
              role="group"
              aria-label={`Rating for ${song.title}`}
            >
              <span className="song-context-menu__rating-label">
                {rating > 0 ? `Rated ${rating}/5` : 'Rate'}
              </span>
              <span className="song-context-menu__stars">
                {[1, 2, 3, 4, 5].map((value) => (
                  <button
                    key={value}
                    aria-label={`${value} star${value === 1 ? '' : 's'}`}
                    aria-pressed={rating === value}
                    className={`star-button${value <= rating ? ' star-button--on' : ''}`}
                    onClick={() => {
                      onRate(song, rating === value ? 0 : value)
                      onClose()
                    }}
                    type="button"
                  >
                    ★
                  </button>
                ))}
              </span>
            </div>
          )}
          {canAddToPlaylist && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => setPlaylistSongId(song.id)}
            >
              <Icon name="plus" size={15} />
              <span className="song-context-menu__label">Add to playlist</span>
              <Icon name="next" size={14} />
            </button>
          )}
          {onOpenAlbum && song.album && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onOpenAlbum(song)
                onClose()
              }}
            >
              <Icon name="library" size={15} />
              <span className="song-context-menu__label">Open album</span>
            </button>
          )}
          {onOpenArtist && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onOpenArtist(song)
                onClose()
              }}
            >
              <Icon name="users" size={15} />
              <span className="song-context-menu__label">Open artist</span>
            </button>
          )}
          {onSimilarSongs && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onSimilarSongs(song)
                onClose()
              }}
            >
              <Icon name="music" size={15} />
              <span className="song-context-menu__label">Similar songs</span>
            </button>
          )}
          {onShare && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onShare(song)
                onClose()
              }}
            >
              <Icon name="share" size={15} />
              <span className="song-context-menu__label">Send to a friend</span>
            </button>
          )}
          {onMoreLikeThis && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onMoreLikeThis(song)
                onClose()
              }}
            >
              <Icon name="plus" size={15} />
              <span className="song-context-menu__label">More like this</span>
            </button>
          )}
          {onNotForMe && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onNotForMe(song)
                onClose()
              }}
            >
              <Icon name="close" size={15} />
              <span className="song-context-menu__label">Not for me</span>
            </button>
          )}
          {onRemoveFromPlaylist && (
            <button
              className="song-context-menu__item song-context-menu__item--danger"
              type="button"
              role="menuitem"
              onClick={() => {
                onRemoveFromPlaylist(song)
                onClose()
              }}
            >
              <Icon name="trash" size={15} />
              <span className="song-context-menu__label">Remove from this playlist</span>
            </button>
          )}
          {onDeleteSong && (
            <button
              className="song-context-menu__item song-context-menu__item--danger"
              type="button"
              role="menuitem"
              onClick={() => {
                onDeleteSong(song)
                onClose()
              }}
            >
              <Icon name="trash" size={15} />
              <span className="song-context-menu__label">Delete song</span>
            </button>
          )}
          {onReplaceInQueue && (
            <button
              className="song-context-menu__item"
              type="button"
              role="menuitem"
              onClick={() => {
                onReplaceInQueue()
                onClose()
              }}
            >
              <Icon name="refresh" size={15} />
              <span className="song-context-menu__label">Replace with another</span>
            </button>
          )}
          {onRemoveFromQueue && (
            <button
              className="song-context-menu__item song-context-menu__item--danger"
              type="button"
              role="menuitem"
              onClick={() => {
                onRemoveFromQueue()
                onClose()
              }}
            >
              <Icon name="trash" size={15} />
              <span className="song-context-menu__label">Remove from queue</span>
            </button>
          )}
        </>
      )}
    </div>
  )
}
