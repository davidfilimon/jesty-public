import { useEffect, useRef, useState } from 'react'
import {
  copyUserPlaylist,
  getUserPlaylist,
  getUserProfile,
  type PlaylistDetails,
  type PlaylistSummary,
  type PublicUserProfile,
  type Song,
  type WithAccessToken,
} from './api'
import { Avatar } from './Avatar'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { PlaylistCover } from './PlaylistCover'
import { SongContextMenu } from './SongContextMenu'

function formatJoined(value: string): string {
  const date = new Date(value)
  return Number.isNaN(date.getTime())
    ? value
    : date.toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' })
}

function formatRelative(value: string): string {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return ''
  const seconds = Math.round((Date.now() - date.getTime()) / 1000)
  if (seconds < 45) return 'just now'
  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `${minutes}m ago`
  const hours = Math.round(minutes / 60)
  if (hours < 24) return `${hours}h ago`
  const days = Math.round(hours / 24)
  if (days < 7) return `${days}d ago`
  return date.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
}

function formatLastSeen(value: string | null): string {
  return value ? `Last seen ${formatRelative(value)}` : 'Offline'
}

export function UserProfileDialog({
  accessToken,
  currentUserId,
  fallbackUsername,
  onClose,
  onPlaylistCopied,
  onPlaySong,
  onPlayNextInQueue,
  onAddToQueue,
  onOpenArtist,
  likedSongIds,
  onToggleLike,
  playlists,
  onAddToPlaylist,
  userId,
  withAccessToken,
}: {
  accessToken: string
  currentUserId: string
  fallbackUsername: string
  onClose: () => void
  onPlaylistCopied: (playlist: PlaylistSummary) => void
  onPlaySong: (song: Song, queue: Song[], queueName: string, queueIndex: number) => void
  onPlayNextInQueue: (song: Song) => void
  onAddToQueue: (song: Song) => void
  onOpenArtist: (artist: string) => void
  likedSongIds: Set<string>
  onToggleLike: (song: Song) => void
  playlists: PlaylistSummary[]
  onAddToPlaylist: (song: Song, playlistId: string) => void
  userId: string
  withAccessToken: WithAccessToken
}) {
  const [profile, setProfile] = useState<PublicUserProfile | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [selectedPlaylist, setSelectedPlaylist] = useState<PlaylistDetails | null>(null)
  const [playlistLoading, setPlaylistLoading] = useState(false)
  const [playlistError, setPlaylistError] = useState('')
  const [copyBusy, setCopyBusy] = useState(false)
  const [copyNotice, setCopyNotice] = useState('')
  const [songMenu, setSongMenu] = useState<{ song: Song; x: number; y: number } | null>(null)
  // Long-press opens the same menu a right click does on a phone.
  const trackPress = useRef<{ timer: number; x: number; y: number } | null>(null)
  const suppressTrackClick = useRef(false)
  useEffect(() => () => {
    if (trackPress.current) window.clearTimeout(trackPress.current.timer)
  }, [])

  function startTrackPress(song: Song, x: number, y: number) {
    endTrackPress()
    suppressTrackClick.current = false
    trackPress.current = {
      x,
      y,
      timer: window.setTimeout(() => {
        trackPress.current = null
        suppressTrackClick.current = true
        setSongMenu({ song, x, y })
      }, 450),
    }
  }

  function moveTrackPress(x: number, y: number) {
    const press = trackPress.current
    if (press && Math.hypot(x - press.x, y - press.y) > 10) endTrackPress()
  }

  function endTrackPress() {
    if (!trackPress.current) return
    window.clearTimeout(trackPress.current.timer)
    trackPress.current = null
  }

  function consumeSuppressedTrackClick() {
    if (!suppressTrackClick.current) return false
    suppressTrackClick.current = false
    return true
  }

  useEffect(() => {
    let active = true
    withAccessToken((token) => getUserProfile(token, userId))
      .then((result) => {
        if (active) setProfile(result)
      })
      .catch((caught: unknown) => {
        if (active) {
          setError(caught instanceof Error ? caught.message : 'Could not load this profile.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [userId, withAccessToken])

  useEffect(() => {
    function handleEscape(event: KeyboardEvent) {
      if (event.key !== 'Escape') return
      if (selectedPlaylist) setSelectedPlaylist(null)
      else onClose()
    }
    window.addEventListener('keydown', handleEscape)
    return () => window.removeEventListener('keydown', handleEscape)
  }, [selectedPlaylist, onClose])

  async function openPlaylist(playlistId: string) {
    if (playlistLoading) return
    setPlaylistLoading(true)
    setPlaylistError('')
    setCopyNotice('')
    try {
      const details = await withAccessToken((token) => getUserPlaylist(token, userId, playlistId))
      setSelectedPlaylist(details)
    } catch (caught) {
      setPlaylistError(caught instanceof Error ? caught.message : 'Could not load this playlist.')
    } finally {
      setPlaylistLoading(false)
    }
  }

  async function savePlaylistToLibrary() {
    if (!selectedPlaylist || copyBusy) return
    setCopyBusy(true)
    setPlaylistError('')
    setCopyNotice('')
    try {
      const copy = await withAccessToken((token) =>
        copyUserPlaylist(token, userId, selectedPlaylist.id))
      onPlaylistCopied(copy)
      setCopyNotice(`Saved \u201c${copy.name}\u201d to your library.`)
    } catch (caught) {
      setPlaylistError(caught instanceof Error
        ? caught.message
        : 'Could not save this playlist to your library.')
    } finally {
      setCopyBusy(false)
    }
  }

  const username = profile?.username ?? fallbackUsername
  const playlistQueueName = selectedPlaylist
    ? `${username} · ${selectedPlaylist.name}`
    : 'Playlist'
  const recentQueue = profile?.recentPlays.map((play) => play.song) ?? []

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <div
        className="dialog user-profile-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="user-profile-title"
      >
        <header className="dialog__header user-profile-dialog__header">
          <div>
            <h2 id="user-profile-title">{selectedPlaylist ? selectedPlaylist.name : username}</h2>
            {!selectedPlaylist && profile && (
              <p className="user-profile-dialog__subtitle">
                <span className={`user-profile__dot${profile.isOnline ? ' user-profile__dot--online' : ''}`} />
                {profile.isOnline ? 'Online now' : formatLastSeen(profile.lastSeenAt)}
              </p>
            )}
          </div>
          <div className="user-profile-dialog__header-actions">
            {selectedPlaylist && (
              <button className="text-button" type="button" onClick={() => setSelectedPlaylist(null)}>
                <Icon name="previous" size={14} />
                Back
              </button>
            )}
            {selectedPlaylist && userId !== currentUserId && (
              <button
                className="text-button user-profile-dialog__save"
                type="button"
                disabled={copyBusy}
                onClick={() => void savePlaylistToLibrary()}
              >
                <Icon name="plus" size={14} />
                {copyBusy ? 'Saving…' : 'Save to my library'}
              </button>
            )}
            <button className="icon-button" type="button" onClick={onClose} aria-label="Close profile">
              <Icon name="close" size={16} />
            </button>
          </div>
        </header>

        <div className="user-profile-dialog__body">
          {selectedPlaylist ? (
            <>
              <div className="user-profile-playlist-head">
                <div className="user-profile-playlist-head__art">
                  <PlaylistCover
                    accessToken={accessToken}
                    fallbackSong={selectedPlaylist.songs[0]}
                    hasCover={selectedPlaylist.hasCover ?? false}
                    ownerUserId={userId}
                    playlistId={selectedPlaylist.id}
                    revision={Date.parse(selectedPlaylist.updatedAt)}
                    size="lg"
                  />
                </div>
                <div className="user-profile-playlist-head__meta">
                  <strong>{selectedPlaylist.name}</strong>
                  <span>
                    {selectedPlaylist.songs.length}{' '}
                    {selectedPlaylist.songs.length === 1 ? 'song' : 'songs'}
                  </span>
                  <button
                    className="primary-button"
                    type="button"
                    disabled={selectedPlaylist.songs.length === 0}
                    onClick={() => onPlaySong(
                      selectedPlaylist.songs[0],
                      selectedPlaylist.songs,
                      playlistQueueName,
                      0,
                    )}
                  >
                    <Icon name="play" size={14} />
                    Play all
                  </button>
                </div>
              </div>
              {copyNotice && <p className="user-profile-dialog__notice" role="status">{copyNotice}</p>}
              {selectedPlaylist.songs.length === 0 ? (
                <p className="user-profile-dialog__empty">This playlist is empty.</p>
              ) : (
                <ul className="user-profile-tracks">
                  {selectedPlaylist.songs.map((song, index) => (
                    <li key={`${selectedPlaylist.id}-${song.id}-${index}`}>
                      <button
                        className="user-profile-track"
                        type="button"
                        onClick={() => {
                          if (consumeSuppressedTrackClick()) return
                          onPlaySong(song, selectedPlaylist.songs, playlistQueueName, index)
                        }}
                        onTouchStart={(event) => {
                          const touch = event.touches[0]
                          if (touch) startTrackPress(song, touch.clientX, touch.clientY)
                        }}
                        onTouchMove={(event) => {
                          const touch = event.touches[0]
                          if (touch) moveTrackPress(touch.clientX, touch.clientY)
                        }}
                        onTouchEnd={endTrackPress}
                        onTouchCancel={endTrackPress}
                        onContextMenu={(event) => {
                          event.preventDefault()
                          setSongMenu({ song, x: event.clientX, y: event.clientY })
                        }}
                      >
                        <CoverArt accessToken={accessToken} size="sm" song={song} />
                        <span className="user-profile-track__body">
                          <strong>{song.title}</strong>
                          <small>{[song.artist, song.album].filter(Boolean).join(' · ') || 'Unknown artist'}</small>
                        </span>
                        <span className="user-profile-track__play" aria-hidden="true">
                          <Icon name="play" size={13} />
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
            </>
          ) : loading ? (
            <p className="user-profile-dialog__empty">Loading profile…</p>
          ) : error ? (
            <p className="dialog__error" role="alert">{error}</p>
          ) : profile ? (
            <>
              <section className="user-profile-hero">
                <Avatar
                  accessToken={accessToken}
                  hasAvatar={profile.hasAvatar}
                  name={profile.username}
                  size={72}
                  userId={profile.userId}
                />
                <div className="user-profile-hero__meta">
                  <div className="user-profile-hero__name">
                    <strong>{profile.username}</strong>
                    <span className={`user-profile-role${profile.role === 'admin' ? ' user-profile-role--admin' : ''}`}>
                      {profile.role === 'admin' ? 'Administrator' : 'User'}
                    </span>
                  </div>
                  <span className="user-profile-hero__joined">Joined {formatJoined(profile.createdAt)}</span>
                  {profile.currentSong && (
                    <span className="user-profile-hero__now">
                      <Icon name="music" size={13} />
                      Listening to {profile.currentSong.title}
                      {profile.currentSong.artist ? ` · ${profile.currentSong.artist}` : ''}
                    </span>
                  )}
                  {!profile.currentSong && profile.radioName && (
                    <span className="user-profile-hero__now">
                      <Icon name="radio" size={13} />
                      Listening to {profile.radioName}
                      {profile.radioDetail ? ` · ${profile.radioDetail}` : ''}
                    </span>
                  )}
                </div>
              </section>

              <section className="user-profile-stats" aria-label="Activity stats">
                <div><strong>{profile.playlistCount}</strong><span>Playlists</span></div>
                <div><strong>{profile.likedSongCount}</strong><span>Liked songs</span></div>
                <div><strong>{profile.playCount}</strong><span>Plays</span></div>
              </section>

              {profile.favoriteArtists.length > 0 && (
                <section className="user-profile-section">
                  <h3>Favourite artists</h3>
                  <div className="user-profile-artists">
                    {profile.favoriteArtists.map((artist) => (
                      <button
                        className="user-profile-artist"
                        key={artist.name}
                        type="button"
                        title={`Open ${artist.name}`}
                        aria-label={`Open ${artist.name}`}
                        onClick={() => onOpenArtist(artist.name)}
                      >
                        {artist.name}
                        <small>{artist.playCount} {artist.playCount === 1 ? 'play' : 'plays'}</small>
                      </button>
                    ))}
                  </div>
                </section>
              )}

              <section className="user-profile-section">
                <h3>Playlists</h3>
                {profile.playlists.length === 0 ? (
                  <p className="user-profile-dialog__empty">No playlists yet.</p>
                ) : (
                  <div className="user-profile-playlists">
                    {profile.playlists.map((playlist) => (
                      <button
                        className="user-profile-playlist"
                        disabled={playlistLoading}
                        key={playlist.id}
                        type="button"
                        onClick={() => void openPlaylist(playlist.id)}
                      >
                        <PlaylistCover
                          accessToken={accessToken}
                          hasCover={playlist.hasCover ?? false}
                          ownerUserId={profile.userId}
                          playlistId={playlist.id}
                          revision={Date.parse(playlist.updatedAt)}
                          size="sm"
                        />
                        <span className="user-profile-playlist__body">
                          <strong>{playlist.name}</strong>
                          <small>
                            {playlist.songCount} {playlist.songCount === 1 ? 'song' : 'songs'}
                          </small>
                        </span>
                        <Icon name="next" size={14} />
                      </button>
                    ))}
                  </div>
                )}
                {playlistError && <p className="dialog__error" role="alert">{playlistError}</p>}
              </section>

              <section className="user-profile-section">
                <h3>Recently played</h3>
                {profile.recentPlays.length === 0 ? (
                  <p className="user-profile-dialog__empty">Nothing played yet.</p>
                ) : (
                  <ul className="user-profile-tracks">
                    {profile.recentPlays.map((play, index) => (
                      <li key={`${play.song.id}-${play.playedAt}-${index}`}>
                        <button
                          className="user-profile-track"
                          type="button"
                          onClick={() => {
                            if (consumeSuppressedTrackClick()) return
                            onPlaySong(
                              play.song,
                              recentQueue,
                              `${profile.username}'s recent plays`,
                              index,
                            )
                          }}
                          onTouchStart={(event) => {
                            const touch = event.touches[0]
                            if (touch) startTrackPress(play.song, touch.clientX, touch.clientY)
                          }}
                          onTouchMove={(event) => {
                            const touch = event.touches[0]
                            if (touch) moveTrackPress(touch.clientX, touch.clientY)
                          }}
                          onTouchEnd={endTrackPress}
                          onTouchCancel={endTrackPress}
                          onContextMenu={(event) => {
                            event.preventDefault()
                            setSongMenu({ song: play.song, x: event.clientX, y: event.clientY })
                          }}
                        >
                          <CoverArt accessToken={accessToken} size="sm" song={play.song} />
                          <span className="user-profile-track__body">
                            <strong>{play.song.title}</strong>
                            <small>
                              {[play.song.artist, play.song.album].filter(Boolean).join(' · ')
                                || 'Unknown artist'}
                            </small>
                          </span>
                          <span className="user-profile-track__meta">{formatRelative(play.playedAt)}</span>
                          <span className="user-profile-track__play" aria-hidden="true">
                            <Icon name="play" size={13} />
                          </span>
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
              </section>
            </>
          ) : null}
        </div>
      </div>
      {songMenu && (
        <SongContextMenu
          song={songMenu.song}
          x={songMenu.x}
          y={songMenu.y}
          onClose={() => setSongMenu(null)}
          onPlay={(song) => onPlaySong(song, [song], fallbackUsername, 0)}
          onPlayNext={onPlayNextInQueue}
          onAddToQueue={onAddToQueue}
          onToggleLike={onToggleLike}
          isLiked={likedSongIds.has(songMenu.song.id)}
          playlists={playlists}
          onAddToPlaylist={onAddToPlaylist}
        />
      )}
    </div>
  )
}
