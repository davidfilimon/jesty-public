import { useEffect, useState } from 'react'
import { getSimilarSongs, type Recommendation, type Song } from './api'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { SwipeableSongRow } from './SongSwipe'

function formatDuration(seconds: number | null): string {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds)) return '—'
  const total = Math.max(0, Math.round(seconds))
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`
}

/**
 * A direct "more like this song" list. It asks the server for the tracks whose
 * measured sound is closest to the chosen song, regardless of whether the
 * listener already knows them, and plays the result as its own queue.
 */
export function SimilarSongsDialog({
  seed,
  accessToken,
  currentSongId,
  isPlaying,
  playbackBusy,
  onPlaySong,
  onShufflePlay,
  onAddToQueue,
  onPlayNext,
  onClose,
}: {
  seed: Song
  accessToken: string
  currentSongId: string | null
  isPlaying: boolean
  playbackBusy: boolean
  onPlaySong: (song: Song, queue: Song[], queueName: string, queueIndex: number) => void
  onShufflePlay: (queue: Song[], queueName: string) => void
  onAddToQueue: (song: Song) => void
  onPlayNext: (song: Song) => void
  onClose: () => void
}) {
  const [items, setItems] = useState<Recommendation[] | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    void getSimilarSongs(accessToken, seed.id, 20)
      .then((next) => {
        if (active) setItems(next)
      })
      .catch((cause) => {
        if (!active) return
        setItems([])
        setError(cause instanceof Error ? cause.message : 'Could not load similar songs.')
      })
    return () => {
      active = false
    }
  }, [accessToken, seed.id])

  const songs = items?.map((item) => item.song) ?? []
  const queueName = `Similar to ${seed.title}`
  const busy = playbackBusy || songs.length === 0

  function play(song: Song, index: number) {
    onPlaySong(song, songs, queueName, index)
  }

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog album-dialog similar-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="similar-dialog-title"
      >
        <header className="dialog__header album-dialog__header">
          <p className="album-dialog__artist">{seed.artist || 'Unknown artist'}</p>
          <button
            className="icon-button"
            type="button"
            aria-label="Close similar songs"
            title="Close"
            onClick={onClose}
          >
            <Icon name="close" size={16} />
          </button>
        </header>

        <div className="album-dialog__body">
          <div className="album-dialog__hero">
            <div className="album-dialog__art">
              <CoverArt song={seed} accessToken={accessToken} size="lg" />
            </div>
            <div className="album-dialog__meta">
              <div className="album-dialog__title-row">
                <h2 id="similar-dialog-title" className="album-dialog__title">
                  Similar to {seed.title}
                </h2>
                {items && items.length > 0 && (
                  <span className="album-dialog__count">
                    {items.length} {items.length === 1 ? 'song' : 'songs'}
                  </span>
                )}
              </div>
              <p className="album-dialog__reason">
                Tracks whose sound is closest to this one, whether you know them or not.
              </p>
              <div className="album-dialog__actions">
                <button
                  className="hero-action hero-action--primary"
                  type="button"
                  disabled={busy}
                  onClick={() => {
                    const first = songs[0]
                    if (first) play(first, 0)
                  }}
                >
                  <Icon name="play" size={15} />
                  <span>Play</span>
                </button>
                <button
                  className="hero-action"
                  type="button"
                  disabled={busy || songs.length < 2}
                  onClick={() => onShufflePlay(songs, queueName)}
                >
                  <Icon name="shuffle" size={15} />
                  <span>Shuffle</span>
                </button>
              </div>
            </div>
          </div>

          {items === null ? (
            <p className="album-dialog__reason" role="status">Finding similar songs…</p>
          ) : items.length === 0 ? (
            <p className="album-dialog__reason" role="status">
              {error || 'No similar songs yet. Analyze the audio so sound matching has data to work with.'}
            </p>
          ) : (
            <ol className="album-dialog__tracks">
              {items.map((item, index) => {
                const isCurrent = currentSongId === item.song.id
                return (
                  <li key={item.song.id}>
                    <SwipeableSongRow
                      onQueue={() => onAddToQueue(item.song)}
                      onNext={() => onPlayNext(item.song)}
                    >
                    <button
                      className={`album-dialog__track${isCurrent ? ' album-dialog__track--current' : ''}`}
                      type="button"
                      aria-label={`Play ${item.song.title}`}
                      aria-current={isCurrent ? 'true' : undefined}
                      disabled={playbackBusy}
                      onClick={() => play(item.song, index)}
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
                      <CoverArt song={item.song} accessToken={accessToken} size="sm" />
                      <span className="album-dialog__track-body">
                        <strong title={item.song.title}>{item.song.title}</strong>
                        <small title={item.song.artist || 'Unknown artist'}>
                          {item.song.artist || 'Unknown artist'}
                        </small>
                        <small title={item.reason}>{item.reason}</small>
                      </span>
                      <span className="album-dialog__duration">
                        {formatDuration(item.song.durationSeconds)}
                      </span>
                    </button>
                    </SwipeableSongRow>
                  </li>
                )
              })}
            </ol>
          )}

          {error && items !== null && items.length > 0 && (
            <p className="form-error" role="alert">{error}</p>
          )}
        </div>
      </section>
    </div>
  )
}
