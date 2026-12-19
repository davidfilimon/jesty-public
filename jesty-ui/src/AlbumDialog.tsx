import { useState } from 'react'
import type { Song } from './api'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { SongContextMenu } from './SongContextMenu'
import { SwipeableSongRow } from './SongSwipe'

/** The data an album dialog needs, whether it came from Home or from a row. */
export interface AlbumView {
  album: string
  artist: string | null
  cover: Song | null
  songs: Song[]
  /** Why the album was recommended; absent for albums opened from the library. */
  reason?: string
  /** The collection name shown in the player's "Playing from" line. */
  queueName: string
}

function formatDuration(seconds: number | null): string {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds)) return '—'
  const total = Math.max(0, Math.round(seconds))
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`
}

/**
 * An album sheet: cover, title, Play/Shuffle and the full track list. It stays
 * open after a track starts, like the queue panel, and marks the playing track
 * so the album works as a place to pick songs from.
 */
export function AlbumDialog({
  album,
  accessToken,
  playbackBusy,
  currentSongId,
  isPlaying,
  onPlaySong,
  onShufflePlay,
  onAddToQueue,
  onPlayNext,
  onOpenArtist,
  onShare,
  onDeleteSong,
  onClose,
}: {
  album: AlbumView
  accessToken: string
  playbackBusy: boolean
  currentSongId: string | null
  isPlaying: boolean
  onPlaySong: (song: Song, queue: Song[], queueName: string, queueIndex: number) => void
  onShufflePlay: (queue: Song[], queueName: string) => void
  onAddToQueue: (song: Song) => void
  onPlayNext: (song: Song) => void
  onOpenArtist?: (artist: string) => void
  onShare?: (album: AlbumView) => void
  onDeleteSong?: (song: Song) => void
  onClose: () => void
}) {
  const [menu, setMenu] = useState<{ song: Song; index: number; x: number; y: number } | null>(null)
  const count = album.songs.length
  const busy = playbackBusy || count === 0
  const countLabel = `${count} ${count === 1 ? 'song' : 'songs'}`

  // Keep the dialog open: like the queue panel, it is a place to pick tracks
  // from, and the highlighted row shows which one is playing now.
  function play(song: Song, index: number) {
    onPlaySong(song, album.songs, album.queueName, index)
  }

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog album-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="album-dialog-title"
      >
        <header className="dialog__header album-dialog__header">
          {onOpenArtist && album.artist
            ? (
              <button
                className="album-dialog__artist album-dialog__artist--button"
                type="button"
                onClick={() => onOpenArtist(album.artist ?? '')}
              >
                {album.artist}
              </button>
            )
            : <p className="album-dialog__artist">{album.artist || 'Unknown artist'}</p>}
          <div className="dialog__header-actions">
            {onShare && (
              <button
                className="icon-button"
                type="button"
                aria-label="Share album"
                title="Share album"
                onClick={() => onShare(album)}
              >
                <Icon name="share" size={16} />
              </button>
            )}
            <button className="icon-button" type="button" aria-label="Close album" title="Close" onClick={onClose}>
              <Icon name="close" size={16} />
            </button>
          </div>
        </header>

        <div className="album-dialog__body">
          <div className="album-dialog__hero">
            {album.cover && (
              <div className="album-dialog__art">
                <CoverArt song={album.cover} accessToken={accessToken} size="lg" />
              </div>
            )}
            <div className="album-dialog__meta">
              <div className="album-dialog__title-row">
                <h2 id="album-dialog-title" className="album-dialog__title">{album.album}</h2>
                <span className="album-dialog__count">{countLabel}</span>
              </div>
              {album.reason && <p className="album-dialog__reason">{album.reason}</p>}
              <div className="album-dialog__actions">
                <button
                  className="hero-action hero-action--primary"
                  type="button"
                  disabled={busy}
                  onClick={() => {
                    const first = album.songs[0]
                    if (first) play(first, 0)
                  }}
                >
                  <Icon name="play" size={15} />
                  <span>Play</span>
                </button>
                <button
                  className="hero-action"
                  type="button"
                  disabled={busy}
                  onClick={() => onShufflePlay(album.songs, album.queueName)}
                >
                  <Icon name="shuffle" size={15} />
                  <span>Shuffle</span>
                </button>
              </div>
            </div>
          </div>

          <ol className="album-dialog__tracks">
            {album.songs.map((song, index) => {
              const isCurrent = currentSongId === song.id
              return (
                <li
                  key={`${song.id}:${index}`}
                  onContextMenu={(event) => {
                    event.preventDefault()
                    setMenu({ song, index, x: event.clientX, y: event.clientY })
                  }}
                >
                  <SwipeableSongRow
                    onQueue={() => onAddToQueue(song)}
                    onNext={() => onPlayNext(song)}
                  >
                  <button
                    className={`album-dialog__track${isCurrent ? ' album-dialog__track--current' : ''}`}
                    type="button"
                    aria-label={`Play ${song.title}`}
                    aria-current={isCurrent ? 'true' : undefined}
                    disabled={playbackBusy}
                    onClick={() => play(song, index)}
                  >
                    <span
                      className={`album-dialog__index${isCurrent ? ' album-dialog__index--current' : ''}`}
                      aria-hidden="true"
                    >
                      {isCurrent ? (
                        <span className={`album-dialog__bars${isPlaying ? ' album-dialog__bars--live' : ''}`}>
                          <i /><i /><i />
                        </span>
                      ) : index + 1}
                    </span>
                    <CoverArt song={song} accessToken={accessToken} size="sm" />
                    <span className="album-dialog__track-body">
                      <strong title={song.title}>{song.title}</strong>
                      <small title={song.artist || 'Unknown artist'}>
                        {song.artist || album.artist || 'Unknown artist'}
                      </small>
                    </span>
                    <span className="album-dialog__duration">{formatDuration(song.durationSeconds)}</span>
                  </button>
                  </SwipeableSongRow>
                </li>
              )
            })}
          </ol>
        </div>
      </section>
      {menu && (
        <SongContextMenu
          song={menu.song}
          x={menu.x}
          y={menu.y}
          onClose={() => setMenu(null)}
          onPlay={(song) => play(song, menu.index)}
          onPlayNext={onPlayNext}
          onAddToQueue={onAddToQueue}
          onDeleteSong={onDeleteSong}
        />
      )}
    </div>
  )
}
