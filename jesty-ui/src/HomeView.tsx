import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import type {
  AlbumRecommendation,
  DailyMix,
  HomeData,
  HomeFilters,
  PlaylistSummary,
  RecommendationFeedback,
  SmartPlaylistSummary,
  Song,
} from './api'
import { AlbumContextMenu } from './AlbumContextMenu'
import { AlbumDialog, type AlbumView } from './AlbumDialog'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { PlaylistCover } from './PlaylistCover'
import { smartPlaylistIcon } from './playlistIcons'
import { Select } from './Select'
import { SongContextMenu } from './SongContextMenu'
import { useLongPress } from './longPress'

const recentlyAddedLimit = 12

/** The same time-of-day greeting the iPhone Home shows. */
function greetingFor(now: Date): string {
  const hour = now.getHours()
  if (hour >= 5 && hour < 12) return 'Good morning'
  if (hour >= 12 && hour < 18) return 'Good afternoon'
  return 'Good evening'
}

function albumView(album: AlbumRecommendation): AlbumView {
  return {
    album: album.album,
    artist: album.artist,
    cover: album.songs[0] ?? null,
    songs: album.songs,
    reason: album.reason,
    // The queue keeps the shelf name rather than the album name: the player's
    // "Playing from" line names where playback started, not what the track is.
    queueName: 'Albums for you',
  }
}

function SongCard({
  song,
  subtitle,
  accessToken,
  disabled,
  onPlay,
  onFeedback,
  onShowMenu,
}: {
  song: Song
  subtitle: string
  accessToken: string
  disabled: boolean
  onPlay: () => void
  onFeedback?: (kind: RecommendationFeedback) => void
  onShowMenu: (song: Song, x: number, y: number) => void
}) {
  const longPress = useLongPress((x, y) => onShowMenu(song, x, y))
  return (
    <div className="song-card-shell">
      <button
        className="song-card"
        type="button"
        aria-label={`Play ${song.title}`}
        disabled={disabled}
        onTouchStart={longPress.onTouchStart}
        onTouchMove={longPress.onTouchMove}
        onTouchEnd={longPress.onTouchEnd}
        onTouchCancel={longPress.onTouchCancel}
        onClick={() => {
          if (longPress.consumeClick()) return
          onPlay()
        }}
        onContextMenu={(event) => {
          event.preventDefault()
          onShowMenu(song, event.clientX, event.clientY)
        }}
      >
        <div className="song-card__artwork">
          <CoverArt song={song} accessToken={accessToken} size="lg" />
          <span className="song-card__play" aria-hidden="true">
            <Icon name="play" size={16} />
          </span>
        </div>
        <strong title={song.title}>{song.title}</strong>
        <span title={subtitle}>{subtitle}</span>
      </button>
      <div className="song-card__feedback">
        {onFeedback && (
          <>
            <button
              className="song-card__feedback-button"
              type="button"
              aria-label={`More like ${song.title}`}
              title="More like this"
              onClick={() => onFeedback('more')}
            >
              <Icon name="plus" size={13} />
            </button>
            <button
              className="song-card__feedback-button"
              type="button"
              aria-label={`Not for me: ${song.title}`}
              title="Not for me"
              onClick={() => onFeedback('less')}
            >
              <Icon name="close" size={13} />
            </button>
          </>
        )}
        <button
          className="song-card__feedback-button"
          type="button"
          aria-label={`More actions for ${song.title}`}
          title="More actions"
          onClick={(event) => {
            event.stopPropagation()
            const rect = event.currentTarget.getBoundingClientRect()
            onShowMenu(song, rect.left, rect.bottom + 6)
          }}
        >
          <Icon name="more" size={14} />
        </button>
      </div>
    </div>
  )
}

function AlbumCard({
  album,
  accessToken,
  disabled,
  onOpen,
  onOpenArtist,
  onShowMenu,
}: {
  album: AlbumRecommendation
  accessToken: string
  disabled: boolean
  onOpen: () => void
  onOpenArtist: (artist: string) => void
  onShowMenu: (album: AlbumRecommendation, x: number, y: number) => void
}) {
  const cover = album.songs[0]
  if (!cover) return null
  const count = album.songs.length

  return (
    <div
      className="song-card"
      onContextMenu={(event) => {
        event.preventDefault()
        onShowMenu(album, event.clientX, event.clientY)
      }}
    >
      <button
        className="song-card__main"
        type="button"
        aria-label={`Open album ${album.album}`}
        aria-haspopup="dialog"
        disabled={disabled}
        onClick={onOpen}
      >
        <div className="song-card__artwork">
          <CoverArt song={cover} accessToken={accessToken} size="lg" />
          <span className="song-card__play song-card__play--open" aria-hidden="true">
            <Icon name="arrow" size={16} />
          </span>
        </div>
        <strong title={album.album}>{album.album}</strong>
      </button>
      <span className="song-card__subtitle">
        {album.artist
          ? (
            <button
              className="song-card__artist"
              type="button"
              title={`Open ${album.artist}`}
              onClick={() => onOpenArtist(album.artist ?? '')}
            >
              {album.artist}
            </button>
          )
          : 'Unknown artist'}
        {` · ${count} ${count === 1 ? 'song' : 'songs'}`}
      </span>
    </div>
  )
}

function PlaylistCard({
  playlist,
  accessToken,
  onOpen,
}: {
  playlist: PlaylistSummary
  accessToken: string
  onOpen: () => void
}) {
  const count = playlist.songCount
  return (
    <button
      className="song-card playlist-card"
      type="button"
      aria-label={`Open playlist ${playlist.name}`}
      onClick={onOpen}
    >
      <div className="song-card__artwork">
        <PlaylistCover
          accessToken={accessToken}
          hasCover={playlist.hasCover ?? false}
          playlistId={playlist.id}
          revision={Date.parse(playlist.updatedAt) || 0}
          size="lg"
        />
        <span className="song-card__play song-card__play--open" aria-hidden="true">
          <Icon name="arrow" size={16} />
        </span>
      </div>
      <strong title={playlist.name}>{playlist.name}</strong>
      <span className="song-card__subtitle" title={playlist.name}>
        {count} {count === 1 ? 'song' : 'songs'}
        {playlist.isShared ? ` · ${playlist.ownerUsername ?? 'Shared'}` : ''}
      </span>
    </button>
  )
}

function DailyMixCard({
  mix,
  accessToken,
  disabled,
  onOpen,
}: {
  mix: DailyMix
  accessToken: string
  disabled: boolean
  onOpen: () => void
}) {
  const cover = mix.songs[0]
  return (
    <button
      className="song-card playlist-card"
      type="button"
      aria-label={`Open ${mix.title}`}
      title={mix.subtitle}
      disabled={disabled}
      onClick={onOpen}
    >
      <div className="song-card__artwork">
        {cover ? (
          <CoverArt song={cover} accessToken={accessToken} size="lg" />
        ) : (
          <div className="cover-art cover-art--lg playlist-card__tile" aria-hidden="true">
            <Icon name="sparkles" size={34} />
          </div>
        )}
        <span className="song-card__play song-card__play--open" aria-hidden="true">
          <Icon name="arrow" size={16} />
        </span>
      </div>
      <strong title={mix.title}>{mix.title}</strong>
      <span className="song-card__subtitle">{mix.songs.length} songs · {mix.subtitle}</span>
    </button>
  )
}

function SmartPlaylistCard({
  playlist,
  onOpen,
}: {
  playlist: SmartPlaylistSummary
  onOpen: () => void
}) {
  const count = playlist.songCount
  return (
    <button
      className="song-card playlist-card"
      type="button"
      aria-label={`Open smart playlist ${playlist.name}`}
      title={playlist.description}
      onClick={onOpen}
    >
      <div className="song-card__artwork">
        <div className="cover-art cover-art--lg playlist-card__tile" aria-hidden="true">
          <Icon name={smartPlaylistIcon(playlist.custom ? 'custom' : playlist.id)} size={34} />
        </div>
        <span className="song-card__play song-card__play--open" aria-hidden="true">
          <Icon name="arrow" size={16} />
        </span>
      </div>
      <strong title={playlist.name}>{playlist.name}</strong>
      <span className="song-card__subtitle" title={playlist.description}>
        {count} {count === 1 ? 'song' : 'songs'}
      </span>
    </button>
  )
}

function Shelf({
  id,
  title,
  empty,
  action,
  children,
}: {
  id: string
  title: string
  empty: string | null
  /** An optional small control next to the title, for example Refresh picks. */
  action?: ReactNode
  children: ReactNode
}) {
  const rowRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const node = rowRef.current
    if (!node) return

    // A mouse wheel only scrolls vertically on Windows, and the shelf hides its
    // scrollbar. Ctrl+wheel over the cards moves the shelf sideways instead of
    // zooming the page.
    function onWheel(event: WheelEvent) {
      const element = rowRef.current
      if (!element || !event.ctrlKey || event.deltaY === 0) return
      event.preventDefault()
      element.scrollLeft += event.deltaY
    }

    node.addEventListener('wheel', onWheel, { passive: false })
    return () => node.removeEventListener('wheel', onWheel)
  }, [])

  return (
    <section className="shelf" aria-labelledby={id}>
      <header className="shelf__head">
        <h2 id={id}>{title}</h2>
        {action}
      </header>
      {empty ? <p className="shelf__empty">{empty}</p> : <div className="shelf__row" ref={rowRef}>{children}</div>}
    </section>
  )
}

export function HomeView({
  data,
  loading,
  libraryLoading,
  error,
  notice,
  filters,
  songs,
  accessToken,
  username,
  playbackBusy,
  currentSongId,
  isPlaying,
  onFiltersChange,
  onRecommendationFeedback,
  onRefreshPicks,
  onShareSong,
  onShareAlbum,
  onPlaySong,
  onShufflePlay,
  onPlayNextInQueue,
  onAddToQueue,
  onSimilarSongs,
  likedSongIds,
  onToggleLike,
  ratings = {},
  onRateSong,
  playlists,
  smartPlaylists,
  onOpenPlaylist,
  onOpenSmartPlaylist,
  onAddToPlaylist,
  onOpenArtist,
}: {
  data: HomeData | null
  loading: boolean
  libraryLoading: boolean
  error: string
  notice: string
  filters: HomeFilters
  songs: Song[]
  accessToken: string
  username: string
  playbackBusy: boolean
  currentSongId: string | null
  isPlaying: boolean
  onFiltersChange: (patch: Partial<HomeFilters>) => void
  onRecommendationFeedback: (song: Song, kind: RecommendationFeedback) => void
  /** Re-rolls the Home shelf now instead of waiting for the rotation window. */
  onRefreshPicks?: () => void
  onShareSong?: (song: Song) => void
  onShareAlbum?: (album: AlbumView) => void
  onPlaySong: (song: Song, queue: Song[], queueName: string, queueIndex: number) => void
  onShufflePlay: (queue: Song[], queueName: string) => void
  onPlayNextInQueue: (song: Song) => void
  onAddToQueue: (song: Song) => void
  onSimilarSongs?: (song: Song) => void
  likedSongIds: Set<string>
  onToggleLike: (song: Song) => void
  ratings?: Record<string, number>
  onRateSong?: (song: Song, rating: number) => void
  playlists: PlaylistSummary[]
  smartPlaylists: SmartPlaylistSummary[]
  onOpenPlaylist: (playlistId: string) => void
  onOpenSmartPlaylist: (smartId: string) => void
  onAddToPlaylist: (song: Song, playlistId: string) => void
  onOpenArtist: (artist: string) => void
}) {
  const [openAlbum, setOpenAlbum] = useState<AlbumRecommendation | null>(null)
  const [openMix, setOpenMix] = useState<DailyMix | null>(null)
  const [songMenu, setSongMenu] = useState<{ song: Song; x: number; y: number } | null>(null)
  const [albumMenu, setAlbumMenu] = useState<{ album: AlbumRecommendation; x: number; y: number } | null>(null)
  const [filtersOpen, setFiltersOpen] = useState(false)
  const [familiarity, setFamiliarity] = useState(filters.familiarity)
  const [energy, setEnergy] = useState(filters.energy ?? 0.5)
  const [valence, setValence] = useState(filters.valence ?? 0.5)
  const [yearFromInput, setYearFromInput] = useState(filters.yearFrom?.toString() ?? '')
  const [yearToInput, setYearToInput] = useState(filters.yearTo?.toString() ?? '')
  const familiarityTimer = useRef<number | null>(null)
  const moodTimer = useRef<number | null>(null)
  const filtersWrapRef = useRef<HTMLDivElement | null>(null)
  const greeting = useState(() => greetingFor(new Date()))[0]

  useEffect(() => () => {
    if (familiarityTimer.current) window.clearTimeout(familiarityTimer.current)
    if (moodTimer.current) window.clearTimeout(moodTimer.current)
  }, [])

  // The panel is a popover: Escape or a click anywhere else closes it.
  useEffect(() => {
    if (!filtersOpen) return
    function onPointerDown(event: PointerEvent) {
      const wrap = filtersWrapRef.current
      const target = event.target as Node | null
      // The select menu is portaled to the body, so it is outside the wrapper.
      const insideMenu = target instanceof Element && target.closest('.select__menu') !== null
      if (wrap && !wrap.contains(target) && !insideMenu) setFiltersOpen(false)
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') setFiltersOpen(false)
    }
    // The page scrolling moves the filter button away from the panel, which then
    // floats over different content. Close it instead, but leave the panel's own
    // list and the portaled option menus free to scroll.
    function onScroll(event: Event) {
      const target = event.target
      if (target instanceof Element
        && (target.closest('.filter-panel') || target.closest('.select__menu'))) {
        return
      }
      setFiltersOpen(false)
    }
    window.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('keydown', onKeyDown)
    window.addEventListener('scroll', onScroll, true)
    return () => {
      window.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('keydown', onKeyDown)
      window.removeEventListener('scroll', onScroll, true)
    }
  }, [filtersOpen])

  // Dragging the slider sends one request at the end, not one per step.
  function changeFamiliarity(next: number) {
    setFamiliarity(next)
    if (familiarityTimer.current) window.clearTimeout(familiarityTimer.current)
    familiarityTimer.current = window.setTimeout(() => {
      familiarityTimer.current = null
      onFiltersChange({ familiarity: next })
    }, 250)
  }

  const moodEnabled = filters.energy !== null || filters.valence !== null

  function toggleMood() {
    if (moodEnabled) {
      onFiltersChange({ energy: null, valence: null })
      return
    }
    setEnergy(0.5)
    setValence(0.5)
    onFiltersChange({ energy: 0.5, valence: 0.5 })
  }

  function changeMood(nextEnergy: number, nextValence: number) {
    setEnergy(nextEnergy)
    setValence(nextValence)
    if (moodTimer.current) window.clearTimeout(moodTimer.current)
    moodTimer.current = window.setTimeout(() => {
      moodTimer.current = null
      onFiltersChange({ energy: nextEnergy, valence: nextValence })
    }, 250)
  }

  function applyYears() {
    const from = yearFromInput.trim() ? Number(yearFromInput) : null
    const to = yearToInput.trim() ? Number(yearToInput) : null
    onFiltersChange({
      yearFrom: from !== null && Number.isInteger(from) && from >= 1 ? from : null,
      yearTo: to !== null && Number.isInteger(to) && to >= 1 ? to : null,
    })
  }

  const hasCustomFilters = filters.hideRecent
    || filters.likedArtistsOnly
    || filters.genre !== null
    || filters.origin !== null
    || filters.yearFrom !== null
    || filters.yearTo !== null
    || moodEnabled
    || Math.abs(filters.familiarity - 0.5) > 0.001

  // Only the fine filters live in the panel.
  const activeFilterCount = [
    filters.hideRecent,
    filters.likedArtistsOnly,
    filters.genre !== null,
    filters.origin !== null,
    filters.yearFrom !== null,
    filters.yearTo !== null,
    moodEnabled,
    Math.abs(filters.familiarity - 0.5) > 0.001,
  ].filter(Boolean).length

  function resetFilters() {
    if (familiarityTimer.current) {
      window.clearTimeout(familiarityTimer.current)
      familiarityTimer.current = null
    }
    if (moodTimer.current) {
      window.clearTimeout(moodTimer.current)
      moodTimer.current = null
    }
    setFamiliarity(0.5)
    setEnergy(0.5)
    setValence(0.5)
    setYearFromInput('')
    setYearToInput('')
    onFiltersChange({
      preset: 'for-you',
      familiarity: 0.5,
      hideRecent: false,
      likedArtistsOnly: false,
      genre: null,
      origin: null,
      sameType: false,
      yearFrom: null,
      yearTo: null,
      energy: null,
      valence: null,
    })
  }
  const recentlyAdded = useMemo(
    () => data?.recentlyAdded?.length
      ? data.recentlyAdded.slice(0, recentlyAddedLimit)
      : [...songs]
        .sort((left, right) => Date.parse(right.indexedAt) - Date.parse(left.indexedAt))
        .slice(0, recentlyAddedLimit),
    [data?.recentlyAdded, recentlyAddedLimit, songs],
  )
  const recommended = data?.recommended ?? []
  const recommendedAlbums = data?.recommendedAlbums ?? []
  const community = data?.community ?? []
  const recentlyPlayed = data?.recentlyPlayed ?? []
  const filledSmartPlaylists = smartPlaylists.filter((playlist) => playlist.songCount > 0)
  const dataGenres = data?.genres ?? []
  const dataOrigins = data?.origins ?? []
  const analyzedSongs = data?.analyzedSongs ?? 0
  const yearMin = data?.yearMin ?? undefined
  const yearMax = data?.yearMax ?? undefined
  const showHomeShelves = !error && data !== null

  return (
    <div className="home">
      <div className="home__top">
        <h1>Home</h1>
        {!error && (
          <div className="home__filters-wrap" ref={filtersWrapRef}>
            <button
              className={`home__filters${activeFilterCount > 0 ? ' home__filters--active' : ''}`}
              type="button"
              aria-expanded={filtersOpen}
              aria-haspopup="dialog"
              aria-controls="home-filters"
              onClick={() => setFiltersOpen((open) => !open)}
            >
              <Icon name="filter" size={15} />
              <span>Filters</span>
              {activeFilterCount > 0 && (
                <span className="home__filters-count">{activeFilterCount}</span>
              )}
            </button>
            {filtersOpen && (
              <section
                className="filter-panel"
                id="home-filters"
                role="dialog"
                aria-label="Recommendation filters"
              >
                <header className="filter-panel__header">
                  <div>
                    <h2>Filters</h2>
                    <p>Tune the mix without changing your taste profile.</p>
                  </div>
                  <button
                    className="icon-button"
                    type="button"
                    aria-label="Close filters"
                    onClick={() => setFiltersOpen(false)}
                  >
                    <Icon name="close" size={16} />
                  </button>
                </header>
                <div className="filter-panel__body">
                  <div className="filter-group">
                    <div className="filter-group__head">
                      <span className="filter-group__title">Discovery</span>
                      <span className="filter-group__value">
                        {familiarity < 0.45
                          ? 'More discovery'
                          : familiarity > 0.55
                            ? 'More of your habits'
                            : 'Balanced'}
                      </span>
                    </div>
                    <label className="filter-slider">
                      <span>Discovery</span>
                      <input
                        type="range"
                        min="0"
                        max="1"
                        step="0.1"
                        value={familiarity}
                        aria-label="Familiarity"
                        onChange={(event) => changeFamiliarity(Number(event.target.value))}
                      />
                      <span>Familiar</span>
                    </label>
                  </div>

                  <div className="filter-group">
                    <span className="filter-group__title">Only show</span>
                    <label className="filter-switch">
                      <input
                        type="checkbox"
                        checked={filters.hideRecent}
                        onChange={(event) => onFiltersChange({ hideRecent: event.target.checked })}
                      />
                      <span className="filter-switch__track" aria-hidden="true">
                        <span className="filter-switch__thumb" />
                      </span>
                      <span>Hide recent</span>
                    </label>
                    <label className="filter-switch">
                      <input
                        type="checkbox"
                        checked={filters.likedArtistsOnly}
                        onChange={(event) => onFiltersChange({ likedArtistsOnly: event.target.checked })}
                      />
                      <span className="filter-switch__track" aria-hidden="true">
                        <span className="filter-switch__thumb" />
                      </span>
                      <span>Liked artists</span>
                    </label>
                  </div>

                  <div className="filter-group">
                    <div className="filter-field">
                      <span>Genre</span>
                      <Select
                        ariaLabel="Genre"
                        value={filters.genre ?? ''}
                        onChange={(genre) => onFiltersChange({ genre: genre || null })}
                        options={[
                          { value: '', label: 'Any genre' },
                          ...dataGenres.map((genre) => ({ value: genre, label: genre })),
                        ]}
                      />
                    </div>
                  </div>

                  <div className="filter-group">
                    <div className="filter-field">
                      <span>Origin</span>
                      <Select
                        ariaLabel="Origin"
                        value={filters.origin ?? ''}
                        onChange={(origin) => onFiltersChange({ origin: origin || null })}
                        options={[
                          { value: '', label: 'Any origin' },
                          ...dataOrigins.map((origin) => ({
                            value: origin,
                            label: data?.originLabels?.[origin]
                              ?? (origin.length === 2
                                ? origin.toUpperCase()
                                : origin.charAt(0).toUpperCase() + origin.slice(1)),
                          })),
                        ]}
                      />
                    </div>
                  </div>

                  <div className="filter-group">
                    <span className="filter-group__title">Era</span>
                    <div className="filter-years">
                      <label className="filter-field">
                        <span>From</span>
                        <input
                          type="number"
                          inputMode="numeric"
                          min={yearMin}
                          max={yearMax}
                          placeholder={yearMin ? String(yearMin) : 'Year'}
                          value={yearFromInput}
                          onChange={(event) => setYearFromInput(event.target.value)}
                          onBlur={applyYears}
                          onKeyDown={(event) => {
                            if (event.key === 'Enter') event.currentTarget.blur()
                          }}
                        />
                      </label>
                      <label className="filter-field">
                        <span>To</span>
                        <input
                          type="number"
                          inputMode="numeric"
                          min={yearMin}
                          max={yearMax}
                          placeholder={yearMax ? String(yearMax) : 'Year'}
                          value={yearToInput}
                          onChange={(event) => setYearToInput(event.target.value)}
                          onBlur={applyYears}
                          onKeyDown={(event) => {
                            if (event.key === 'Enter') event.currentTarget.blur()
                          }}
                        />
                      </label>
                    </div>
                  </div>

                  <div className="filter-group">
                    {analyzedSongs > 0 ? (
                      <label className="filter-switch">
                        <input
                          type="checkbox"
                          checked={moodEnabled}
                          onChange={toggleMood}
                        />
                        <span className="filter-switch__track" aria-hidden="true">
                          <span className="filter-switch__thumb" />
                        </span>
                        <span>Mood</span>
                      </label>
                    ) : (
                      <span className="filter-group__title">Mood</span>
                    )}
                    {analyzedSongs === 0 ? (
                      <p className="filter-group__hint">
                        Analyze audio in Profile to unlock mood.
                      </p>
                    ) : moodEnabled ? (
                      <div className="filter-mood">
                        <label className="filter-slider">
                          <span>Calm</span>
                          <input
                            type="range"
                            min="0"
                            max="1"
                            step="0.1"
                            value={energy}
                            aria-label="Energy"
                            onChange={(event) => changeMood(Number(event.target.value), valence)}
                          />
                          <span>Intense</span>
                        </label>
                        <label className="filter-slider">
                          <span>Dark</span>
                          <input
                            type="range"
                            min="0"
                            max="1"
                            step="0.1"
                            value={valence}
                            aria-label="Positivity"
                            onChange={(event) => changeMood(energy, Number(event.target.value))}
                          />
                          <span>Bright</span>
                        </label>
                      </div>
                    ) : (
                      <p className="filter-group__hint">
                        Matches the energy and brightness of the audio itself.
                      </p>
                    )}
                  </div>
                </div>
                <footer className="filter-panel__footer">
                  <button
                    className="filter-panel__reset"
                    type="button"
                    disabled={!hasCustomFilters}
                    onClick={resetFilters}
                  >
                    Reset all
                  </button>
                  <button
                    className="primary-button filter-panel__done"
                    type="button"
                    onClick={() => setFiltersOpen(false)}
                  >
                    Done
                  </button>
                </footer>
              </section>
            )}
          </div>
        )}
      </div>
      <div className="home-greeting">
        <span>{greeting}</span>
        <strong title={username}>{username}</strong>
      </div>
      {!error && (
        <div className="home-mix">
          {notice && <p className="home-mix__notice" role="status">{notice}</p>}
        </div>
      )}
      {error && <p className="home-note">{error}</p>}
      {!error && loading && !data && <p className="home-note" role="status">Loading…</p>}

      {showHomeShelves && (
        <>
          {(data?.dailyMixes?.length ?? 0) > 0 && (
            <Shelf id="shelf-daily-mixes" title="Daily mixes" empty={null}>
              {data!.dailyMixes!.map((mix) => (
                <DailyMixCard
                  key={mix.id}
                  mix={mix}
                  accessToken={accessToken}
                  disabled={playbackBusy}
                  onOpen={() => setOpenMix(mix)}
                />
              ))}
            </Shelf>
          )}
          <Shelf
            id="shelf-recommended-for-you"
            title="Recommended for you"
            empty={recommended.length === 0
              ? hasCustomFilters
                ? 'Nothing matches these filters yet.'
                : 'Play a few songs and suggestions will appear here.'
              : null}
            action={onRefreshPicks ? (
              <button
                className="shelf__action"
                type="button"
                onClick={onRefreshPicks}
                disabled={loading}
              >
                <Icon name="refresh" size={14} />
                <span>Refresh picks</span>
              </button>
            ) : undefined}
          >
            {recommended.map(({ song, reason }) => (
              <SongCard
                key={song.id}
                song={song}
                subtitle={reason}
                accessToken={accessToken}
                disabled={playbackBusy}
                // Only this track is queued: the radio carries on afterwards with
                // fresh recommendations instead of replaying the whole shelf.
                onPlay={() => onPlaySong(song, [song], 'Recommended for you', 0)}
                onFeedback={(kind) => onRecommendationFeedback(song, kind)}
                onShowMenu={(menuSong, x, y) => setSongMenu({ song: menuSong, x, y })}
              />
            ))}
          </Shelf>
          {community.length > 0 && (
            <Shelf id="shelf-listeners-like-you" title="Listeners like you" empty={null}>
              {community.map(({ song, reason }) => (
                <SongCard
                  key={song.id}
                  song={song}
                  subtitle={reason}
                  accessToken={accessToken}
                  disabled={playbackBusy}
                  // Like the personal shelf: only this track is queued so the radio
                  // continues from it instead of replaying the whole shelf.
                  onPlay={() => onPlaySong(song, [song], 'Listeners like you', 0)}
                  onFeedback={(kind) => onRecommendationFeedback(song, kind)}
                  onShowMenu={(menuSong, x, y) => setSongMenu({ song: menuSong, x, y })}
                />
              ))}
            </Shelf>
          )}
          {recommendedAlbums.length > 0 && (
            <Shelf id="shelf-albums-for-you" title="Albums for you" empty={null}>
              {recommendedAlbums.map((album) => (
                <AlbumCard
                  key={`${album.album}:${album.artist ?? ''}`}
                  album={album}
                  accessToken={accessToken}
                  disabled={playbackBusy}
                  onOpen={() => setOpenAlbum(album)}
                  onOpenArtist={onOpenArtist}
                  onShowMenu={(menuAlbum, x, y) => setAlbumMenu({ album: menuAlbum, x, y })}
                />
              ))}
            </Shelf>
          )}
          {playlists.length > 0 && (
            <Shelf id="shelf-your-playlists" title="Your playlists" empty={null}>
              {playlists.map((playlist) => (
                <PlaylistCard
                  key={playlist.id}
                  playlist={playlist}
                  accessToken={accessToken}
                  onOpen={() => onOpenPlaylist(playlist.id)}
                />
              ))}
            </Shelf>
          )}
          {filledSmartPlaylists.length > 0 && (
            <Shelf id="shelf-smart-playlists" title="Smart playlists" empty={null}>
              {filledSmartPlaylists.map((playlist) => (
                <SmartPlaylistCard
                  key={playlist.id}
                  playlist={playlist}
                  onOpen={() => onOpenSmartPlaylist(playlist.id)}
                />
              ))}
            </Shelf>
          )}
          <Shelf
            id="shelf-recently-played"
            title="Recently played"
            empty={recentlyPlayed.length === 0 ? 'Nothing played yet.' : null}
          >
            {recentlyPlayed.map((song) => (
              <SongCard
                key={song.id}
                song={song}
                subtitle={song.artist || 'Unknown artist'}
                accessToken={accessToken}
                disabled={playbackBusy}
                // Only this track is queued: the radio carries on afterwards
                // instead of replaying the whole Recently played shelf.
                onPlay={() => onPlaySong(song, [song], 'Recently played', 0)}
                onShowMenu={(menuSong, x, y) => setSongMenu({ song: menuSong, x, y })}
              />
            ))}
          </Shelf>
        </>
      )}

      <Shelf
        id="shelf-recently-added"
        title="Recently added"
        empty={recentlyAdded.length === 0 ? (libraryLoading ? 'Loading…' : 'No songs in the library yet.') : null}
      >
        {recentlyAdded.map((song, index) => (
          <SongCard
            key={song.id}
            song={song}
            subtitle={song.artist || 'Unknown artist'}
            accessToken={accessToken}
            disabled={playbackBusy}
            onPlay={() => onPlaySong(song, recentlyAdded, 'Recently added', index)}
            onShowMenu={(menuSong, x, y) => setSongMenu({ song: menuSong, x, y })}
          />
        ))}
      </Shelf>

      {openMix && (
        <AlbumDialog
          album={{
            album: openMix.title,
            artist: openMix.subtitle,
            cover: openMix.songs[0] ?? null,
            songs: openMix.songs,
            queueName: openMix.title,
          }}
          accessToken={accessToken}
          playbackBusy={playbackBusy}
          currentSongId={currentSongId}
          isPlaying={isPlaying}
          onPlaySong={onPlaySong}
          onShufflePlay={onShufflePlay}
          onAddToQueue={onAddToQueue}
          onPlayNext={onPlayNextInQueue}
          onClose={() => setOpenMix(null)}
        />
      )}

      {openAlbum && (
        <AlbumDialog
          album={albumView(openAlbum)}
          accessToken={accessToken}
          playbackBusy={playbackBusy}
          currentSongId={currentSongId}
          isPlaying={isPlaying}
          onPlaySong={onPlaySong}
          onShufflePlay={onShufflePlay}
          onAddToQueue={onAddToQueue}
          onPlayNext={onPlayNextInQueue}
          onOpenArtist={(artist) => {
            setOpenAlbum(null)
            onOpenArtist(artist)
          }}
          onShare={onShareAlbum}
          onClose={() => setOpenAlbum(null)}
        />
      )}

      {albumMenu && (
        <AlbumContextMenu
          album={{ album: albumMenu.album.album, artist: albumMenu.album.artist }}
          x={albumMenu.x}
          y={albumMenu.y}
          onClose={() => setAlbumMenu(null)}
          onOpen={() => setOpenAlbum(albumMenu.album)}
          onShare={onShareAlbum
            ? () => onShareAlbum(albumView(albumMenu.album))
            : undefined}
        />
      )}

      {songMenu && (
        <SongContextMenu
          song={songMenu.song}
          x={songMenu.x}
          y={songMenu.y}
          onClose={() => setSongMenu(null)}
          onPlay={(song) => onPlaySong(song, [song], 'Home', 0)}
          onPlayNext={onPlayNextInQueue}
          onAddToQueue={onAddToQueue}
          onSimilarSongs={onSimilarSongs}
          onShare={onShareSong}
          onToggleLike={onToggleLike}
          isLiked={likedSongIds.has(songMenu.song.id)}
          rating={ratings[songMenu.song.id] ?? 0}
          onRate={onRateSong}
          playlists={playlists}
          onAddToPlaylist={onAddToPlaylist}
          onMoreLikeThis={(song) => onRecommendationFeedback(song, 'more')}
          onNotForMe={(song) => onRecommendationFeedback(song, 'less')}
        />
      )}
    </div>
  )
}
