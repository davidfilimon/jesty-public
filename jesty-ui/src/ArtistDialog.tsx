import { useEffect, useMemo, useState } from 'react'
import { getArtist, blockArtist, getBlockedArtists, unblockArtist, type ArtistProfile, type Song, type WithAccessToken } from './api'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { artistNames, primaryArtist } from './artists'
import { formatCompactPopularity } from './popularity'

function albumKey(value: string): string {
  return value
    .normalize('NFKC')
    .toLocaleLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim()
}

function formatDuration(seconds: number | null): string {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds < 0) return '—'
  const total = Math.round(seconds)
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`
}

function songSubtitle(song: Song): string {
  const parts: string[] = []
  if (song.album) parts.push(song.album)
  const features = artistNames(song.artist).slice(1)
  if (features.length > 0) parts.push(`feat. ${features.join(', ')}`)
  return parts.join(' · ') || 'Unknown album'
}

interface LocalAlbum {
  album: string
  cover: Song
  count: number
}

/**
 * An artist sheet: their photo, the albums on a shelf and the tracks in the
 * library below, so the page reads like a music service rather than a grid.
 * Opening a local album hands back to the album sheet.
 */
export function ArtistDialog({
  artist,
  songs,
  accessToken,
  withAccessToken,
  onOpenAlbum,
  onShareAlbum,
  onPlaySong,
  onShufflePlay,
  onShare,
  onClose,
}: {
  artist: string
  songs: Song[]
  accessToken: string
  withAccessToken: WithAccessToken
  onOpenAlbum: (song: Song) => void
  onShareAlbum?: (album: {
    title: string
    artist: string
    coverUrl: string | null
    deezerUrl: string | null
    cover: Song | null
  }) => void
  onPlaySong?: (song: Song, queue: Song[], queueName: string, queueIndex: number) => void
  onShufflePlay?: (queue: Song[], queueName: string) => void
  onShare?: (artist: string) => void
  onClose: () => void
}) {
  const [profile, setProfile] = useState<ArtistProfile | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  // Whether this artist is currently kept out of Home and the radio, plus the
  // in-flight state of the toggle so a double click cannot race itself.
  const [blocked, setBlocked] = useState(false)
  const [blockPending, setBlockPending] = useState(false)
  const [blockError, setBlockError] = useState('')

  useEffect(() => {
    let active = true
    withAccessToken((token) => getArtist(token, artist))
      .then((result) => {
        if (active) {
          setProfile(result)
          setError('')
        }
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not look up this artist.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [artist, withAccessToken])

  useEffect(() => {
    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [onClose])

  useEffect(() => {
    let active = true
    withAccessToken((token) => getBlockedArtists(token))
      .then((names) => {
        if (!active) return
        const key = albumKey(artist)
        setBlocked(names.some((name) => albumKey(name) === key))
      })
      .catch(() => {
        // The button keeps its default "hide" state if the list can't load; the
        // action itself still works when pressed.
      })
    return () => {
      active = false
    }
  }, [artist, withAccessToken])

  async function toggleBlock() {
    if (blockPending) return
    setBlockPending(true)
    setBlockError('')
    try {
      await withAccessToken((token) =>
        blocked ? unblockArtist(token, artist) : blockArtist(token, artist))
      setBlocked((value) => !value)
    } catch (cause) {
      setBlockError(cause instanceof Error ? cause.message : 'Could not update the recommendation block.')
    } finally {
      setBlockPending(false)
    }
  }

  // The tracks this artist leads. A guest appearance ("A feat. B") belongs to
  // A's page only: otherwise every guest would get a page with a single song.
  const localSongs = useMemo(() => {
    const key = albumKey(artist)
    return songs
      .map((song, index) => ({ song, index }))
      .filter(({ song }) => albumKey(primaryArtist(song.artist)) === key)
      // Hits first from Deezer's rank; tracks without a rank stay in the order
      // the library returned them instead of being sorted to zero.
      .sort((left, right) => {
        const leftRank = left.song.externalPopularity ?? -1
        const rightRank = right.song.externalPopularity ?? -1
        return rightRank - leftRank || left.index - right.index
      })
      .map(({ song }) => song)
  }, [artist, songs])

  const localPopularity = useMemo(
    () => localSongs.reduce((sum, song) => sum + Math.max(0, song.externalPopularity ?? 0), 0),
    [localSongs],
  )

  const localAlbums = useMemo(() => {
    const groups = new Map<string, LocalAlbum>()
    for (const song of localSongs) {
      const album = song.album?.trim()
      if (!album) continue
      const mapKey = albumKey(album)
      const existing = groups.get(mapKey)
      if (existing) {
        existing.count += 1
      } else {
        groups.set(mapKey, { album, cover: song, count: 1 })
      }
    }
    return [...groups.values()].sort((left, right) => left.album.localeCompare(right.album))
  }, [localSongs])

  // Deezer's discography, with the local copy marked; albums only in the library
  // are prepended so nothing the listener owns is hidden.
  const albums = useMemo(() => {
    const localByKey = new Map(localAlbums.map((item) => [albumKey(item.album), item]))
    const used = new Set<string>()
    const seen = new Set<string>()
    const remote = (profile?.albums ?? [])
      .flatMap((album) => {
        const key = albumKey(album.title)
        const identity = `${key}|${album.recordType}`
        // Deezer lists the same release twice with different dates.
        if (seen.has(identity)) return []
        seen.add(identity)
        const local = localByKey.get(key)
        if (local) used.add(key)
        return [{
          key,
          title: album.title,
          coverUrl: album.coverUrl,
          year: album.releaseDate?.slice(0, 4) ?? '',
          recordType: album.recordType,
          link: album.link,
          local,
        }]
      })

    const localOnly = localAlbums
      .filter((item) => !used.has(albumKey(item.album)))
      .map((item) => ({
        key: albumKey(item.album),
        title: item.album,
        coverUrl: null,
        year: '',
        recordType: 'album',
        link: null,
        local: item,
      }))

    return [...localOnly, ...remote]
  }, [localAlbums, profile])

  const typeLabel = (recordType: string) =>
    recordType === 'single' ? 'Single' : recordType === 'ep' ? 'EP' : 'Album'

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog artist-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="artist-dialog-title"
      >
        <button
          className="icon-button artist-dialog__close"
          type="button"
          aria-label="Close artist"
          title="Close"
          onClick={onClose}
        >
          <Icon name="close" size={16} />
        </button>

        <div className="artist-dialog__hero">
          <div className="artist-dialog__intro">
            <h2 id="artist-dialog-title" className="artist-dialog__name">{artist}</h2>
            <div className="artist-dialog__meta">
              <p>
                {localSongs.length} {localSongs.length === 1 ? 'song' : 'songs'} in your library
                {' · '}
                {localAlbums.length} {localAlbums.length === 1 ? 'album' : 'albums'}
                {formatCompactPopularity(localPopularity)
                  ? ` · ${formatCompactPopularity(localPopularity)} popularity`
                  : ''}
              </p>
              {loading && <p className="artist-dialog__note" role="status">Looking up the artist…</p>}
              {!loading && profile && profile.albums.length > 0 && (
                <p className="artist-dialog__note">
                  {profile.albums.length} releases on Deezer
                  {typeof profile.fans === 'number'
                    ? ` · ${formatCompactPopularity(profile.fans) ?? profile.fans.toLocaleString()} fans`
                    : ''}
                </p>
              )}
              {!loading && error && <p className="artist-dialog__note">{error}</p>}
              {profile?.deezerUrl && /^https?:\/\//i.test(profile.deezerUrl) && (
                <a
                  className="artist-dialog__link"
                  href={profile.deezerUrl}
                  target="_blank"
                  rel="noreferrer"
                >
                  Open on Deezer
                </a>
              )}
            </div>

            <div className="artist-dialog__actions">
              {localSongs.length > 0 && (
                <>
                  <button
                    className="hero-action hero-action--primary"
                    type="button"
                    onClick={() => {
                      const first = localSongs[0]
                      if (first) onPlaySong?.(first, localSongs, artist, 0)
                    }}
                  >
                    <Icon name="play" size={15} />
                    <span>Play</span>
                  </button>
                  <button
                    className="hero-action"
                    type="button"
                    onClick={() => onShufflePlay?.(localSongs, artist)}
                  >
                    <Icon name="shuffle" size={15} />
                    <span>Shuffle</span>
                  </button>
                </>
              )}
              {onShare && (
                <button
                  className="hero-action"
                  type="button"
                  onClick={() => onShare(artist)}
                >
                  <Icon name="share" size={15} />
                  <span>Share</span>
                </button>
              )}
              <button
                className="hero-action"
                type="button"
                aria-pressed={blocked}
                disabled={blockPending}
                onClick={() => { void toggleBlock() }}
                title={blocked
                  ? 'Allow this artist in recommendations again'
                  : 'Keep this artist out of recommendations'}
              >
                <Icon name={blocked ? 'eye' : 'eyeOff'} size={15} />
                <span>{blocked ? 'Show in recommendations' : 'Hide from recommendations'}</span>
              </button>
            </div>
            {blockError && <p className="artist-dialog__note" role="alert">{blockError}</p>}
          </div>

          {profile?.pictureUrl
            ? <img className="artist-dialog__photo" src={profile.pictureUrl} alt="" />
            : (
              <div className="artist-dialog__photo artist-dialog__photo--empty" aria-hidden="true">
                <Icon name="users" size={40} />
              </div>
            )}
        </div>

        {albums.length > 0 && (
          <section className="artist-section" aria-label="Albums">
            <h3 className="artist-section__title">Albums</h3>
            <div className="artist-shelf">
              {albums.map((album) => {
                const meta = [
                  album.year,
                  !album.local ? typeLabel(album.recordType) : null,
                  album.local ? `${album.local.count} here` : null,
                ].filter(Boolean).join(' · ')

                const art = album.local
                  ? <CoverArt song={album.local.cover} accessToken={accessToken} size="lg" />
                  : album.coverUrl
                    ? <img src={album.coverUrl} alt="" loading="lazy" />
                    : (
                      <span className="artist-shelf__empty" aria-hidden="true">
                        <Icon name="music" size={22} />
                      </span>
                    )

                return (
                  <div key={`${album.key}-${album.recordType}`} className="artist-shelf__item">
                    {album.local ? (
                      <button
                        className="artist-shelf__cover artist-shelf__cover--button"
                        type="button"
                        onClick={() => onOpenAlbum(album.local!.cover)}
                        title={`Open ${album.title}`}
                      >
                        {art}
                      </button>
                    ) : (
                      <span className="artist-shelf__cover artist-shelf__cover--remote" title="Not in your library">
                        {art}
                      </span>
                    )}
                    <strong className="artist-shelf__title" title={album.title}>{album.title}</strong>
                    <small className={`artist-shelf__meta${album.local ? ' artist-shelf__meta--local' : ''}`}>
                      {meta || typeLabel(album.recordType)}
                    </small>
                    {onShareAlbum && (
                      <button
                        className="artist-shelf__share"
                        type="button"
                        aria-label={`Share ${album.title}`}
                        title="Share album"
                        onClick={() => onShareAlbum({
                          title: album.title,
                          artist,
                          coverUrl: album.coverUrl,
                          deezerUrl: album.link,
                          cover: album.local?.cover ?? null,
                        })}
                      >
                        <Icon name="share" size={13} />
                      </button>
                    )}
                  </div>
                )
              })}
            </div>
          </section>
        )}

        {localSongs.length > 0 && (
          <section className="artist-section" aria-label="Songs">
            <h3 className="artist-section__title">Songs</h3>
            <ol className="artist-songs">
              {localSongs.map((song, index) => (
                <li key={song.id}>
                  <button
                    className="artist-song"
                    type="button"
                    onClick={() => onPlaySong?.(song, localSongs, artist, index)}
                    aria-label={`Play ${song.title}`}
                  >
                    <span className="artist-song__index" aria-hidden="true">{index + 1}</span>
                    <CoverArt song={song} accessToken={accessToken} size="sm" />
                    <span className="artist-song__text">
                      <strong title={song.title}>{song.title}</strong>
                      <small>{songSubtitle(song)}</small>
                    </span>
                    <span
                      className="artist-song__time"
                      title={formatCompactPopularity(song.externalPopularity)
                        ? `Deezer popularity rank ${(song.externalPopularity ?? 0).toLocaleString()}`
                        : undefined}
                    >
                      {formatCompactPopularity(song.externalPopularity)
                        ? `${formatCompactPopularity(song.externalPopularity)} · `
                        : ''}
                      {formatDuration(song.durationSeconds)}
                    </span>
                  </button>
                </li>
              ))}
            </ol>
          </section>
        )}

        {albums.length === 0 && localSongs.length === 0 && !loading && (
          <p className="dialog__note">No albums or songs to show for this artist.</p>
        )}
      </section>
    </div>
  )
}
