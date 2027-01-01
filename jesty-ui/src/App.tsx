import { lazy, memo, Suspense, useCallback, useDeferredValue, useEffect, useLayoutEffect, useMemo, useRef, useState, type ChangeEvent, type FormEvent, type MouseEvent as ReactMouseEvent, type Ref, type RefObject } from 'react'
import {
  ApiError,
  addPlaylistMember,
  addSongToPlaylist,
  cancelAudioAnalysis,
  clearRating,
  changeAccountPassword,
  createPlaylist,
  deleteAccount,
  deleteAvatar,
  deleteCollectionCover,
  deleteSong,
  deletePlaylist,
  deletePlaylistCover,
  fetchRadioDjClipUrl,
  generateRadioDjIntro,
  getAccountProfile,
  getAudioAnalysis,
  getCollectionCoverState,
  getDevices,
  getHome,
  getGenreLookup,
  getServerUpdateState,
  getSimilarSongs,
  getRadioRecommendations,
  getSharedPlaylists,
  getLikedSongs,
  clearPresence,
  getLibraryMeta,
  getLibraryStatus,
  getLibraryRoot,
  getPlaybackTicket,
  getPlaylist,
  getPlaylists,
  getRatings,
  getSmartPlaylist,
  getSmartPlaylists,
  getTasteProfile,
  getSong,
  getSongs,
  getSongsPage,
  getSongCoverUrl,
  getUnreadMessageCount,
  playbackUrlFor,
  importSongs,
  leavePlaylist,
  login,
  likeSong,
  logout,
  rateSong,
  recordPlay,
  recordListened,
  removeSongFromPlaylist,
  refreshTokens,
  rememberAuthTokens,
  registerAccount,
  removePlaylistMember,
  scanSongsIfNeeded,
  searchLibrary,
  sendPresence,
  sendRecommendationFeedback,
  setPlaylistVisibility,
  transferPlayback,
  updateAccountEmail,
  updateTasteProfile,
  updateSong,
  uploadAvatar,
  uploadCollectionCover,
  uploadPlaylistCover,
  unlikeSong,
  type AuthTokens,
  type AccountProfile,
  type ArtistSearchResult,
  type AudioAnalysisStatus,
  type CollectionCoverScope,
  type DeviceCommand,
  type DeviceInfo,
  type DevicesResponse,
  type GenreLookupStatus,
  type GenreMatch,
  type HomeData,
  type HomeFilters,
  type LibraryMeta,
  type MessagePerson,
  type RecommendationFeedback,
  type SongEdit,
  type PlaylistDetails,
  type PlaylistSummary,
  type SmartPlaylistDetails,
  type SmartPlaylistSummary,
  type TasteProfile,
  type PlayResult,
  type RadioStation,
  type Song,
  type SharedPlaylistInfo,
  type UnifiedSearchResponse,
  type UserSearchResult,
  type PlayStart,
  type PartySongMode,
  type PartyCommandInfo,
  type PartyCommandInput,
  type WithAccessToken,
} from './api'
import { apiUrl, getServerUrl, rememberUsername, setServerUrl } from './serverUrl'
import { checkDesktopUpdate, installDesktopUpdate, type DesktopUpdateCheck } from './desktopUpdate'
import { Icon } from './Icon'
import { JestyLogo, JestySplash } from './Logo'
import { WhatsNewDialog } from './WhatsNewDialog'
import {
  buildSongSearchRecord,
  normalizeSearchText,
  prepareSearchQuery,
  scoreSongSearch,
  type SongSearchRecord,
} from './songSearch'
import {
  isPrefixExtension,
  narrowSearchResponse,
  normalizeSearchResponse,
  SEARCH_DEBOUNCE_MS,
  SearchCache,
} from './searchCache'
import {
  markWhatsNewSeen,
  pendingWhatsNewVersion,
  resolveClientVersion,
} from './whatsNew'
import { Lyrics } from './Lyrics'
import { reportPlaybackTime } from './playbackClock'
import {
  clearMediaSession,
  setMediaSessionHandlers,
  setMediaSessionPlaybackState,
  setMediaSessionPosition,
  setMediaSessionTrack,
} from './mediaSession'
import { CoverArt } from './CoverArt'
import { resolveAlbumArtist } from './albumArtist'
import { LoginScreen, type AuthMode, type Theme } from './AuthScreen'
import type { TasteSelection } from './TastePicker'
import { SongContextMenu } from './SongContextMenu'
import { usePlaybackSettings } from './playbackSettings'
import { RADIO_DJ_DUCK_RATIO, playRadioDjClip, radioDjHostVolume, type ActiveDjPlayback } from './radioDj'
import { type EqualizerSettings } from './equalizerSettings'
import { useDesktopEqualizer } from './equalizerEngine'
import { useEqualizerProfile } from './deviceEqualizer'
import { useKeybindSettings } from './keybinds'
import { createId, getClientId } from './clientId'
import { getDeviceName } from './deviceName'
import { Avatar } from './Avatar'
import { clearAvatarCache } from './avatarCache'
import {
  clearCovers,
  coverKeys,
  getCachedMediaArtwork,
  invalidateCovers,
  loadMediaArtwork,
  loadSongCover,
} from './coverCache'
import {
  audioCacheGeneration,
  audioPrefetchAhead,
  audioPrefetchBehind,
  clearAudioCache,
  getCachedAudioGain,
  getCachedAudioUrl,
  isCachedAudioUrl,
  loadCachedAudioUrl,
  markPlayingSong,
  setProtectedAudioSongs,
  storeCachedAudio,
} from './audioCache'
import {
  desktopShellAvailable,
  nativeMediaAvailable,
  syncNativeMediaPosition,
  syncNativeMediaState,
} from './nativeMedia'
import { useMiniPlayerHost } from './miniPlayerHost'
import { formatCompactPopularity } from './popularity'
import { useParty } from './useParty'
import { useOfflineDownloads } from './offlineDownloads'
import { useDismissableMenus } from './menus'
import {
  clearOfflineMemoryUrls,
  currentServerKey,
  getOfflinePlaylist,
  getOfflinePlaylists,
  getOfflineSongs,
  getOfflineSummaries,
  isSongDownloaded,
  offlineDownloadsSupported,
  offlinePlaylistDetails,
  offlineSongGain,
  offlineSongUrl,
  removeOfflinePlaylist,
  setOfflineAccount,
} from './offline'
import {
  forgetPendingPlays,
  pendingPlays,
  queuePendingPlay,
} from './pendingPlays'
import { HomeView } from './HomeView'
import type { ShareTarget } from './ShareDialog'
import { matchPlaylistSongs, parsePlaylistFile } from './playlistFile'
import { formatReleaseDate, useReleaseNotifications } from './notifications'
import { AlbumDialog, type AlbumView } from './AlbumDialog'
import { SwipeableSongRow } from './SongSwipe'
import { primaryArtist, splitArtistCredit } from './artists'
import { PlaylistCover, CollectionCover } from './PlaylistCover'
import { smartPlaylistIcon } from './playlistIcons'
import { DevicesMenu } from './DevicesMenu'
import './App.css'

// Large dialogs and secondary pages are loaded on first use so the initial
// library screen stays small and fast to parse.
const MessagesView = lazy(() => import('./MessagesView').then((module) => ({ default: module.MessagesView })))
const ProfilePage = lazy(() => import('./ProfilePage').then((module) => ({ default: module.ProfilePage })))
const RadioPage = lazy(() => import('./RadioPage').then((module) => ({ default: module.RadioPage })))
const RecapPage = lazy(() => import('./RecapPage').then((module) => ({ default: module.RecapPage })))
const ServerActivity = lazy(() => import('./ServerActivity').then((module) => ({ default: module.ServerActivity })))
const UserProfileDialog = lazy(() => import('./UserProfileDialog').then((module) => ({ default: module.UserProfileDialog })))
const PartyDialog = lazy(() => import('./PartyDialog').then((module) => ({ default: module.PartyDialog })))
const QuickChat = lazy(() => import('./QuickChat').then((module) => ({ default: module.QuickChat })))
const ArtistDialog = lazy(() => import('./ArtistDialog').then((module) => ({ default: module.ArtistDialog })))
const ShareDialog = lazy(() => import('./ShareDialog').then((module) => ({ default: module.ShareDialog })))
const SimilarSongsDialog = lazy(() => import('./SimilarSongsDialog').then((module) => ({ default: module.SimilarSongsDialog })))
const SharedPlaylistsDialog = lazy(() => import('./SharedPlaylistsDialog').then((module) => ({ default: module.SharedPlaylistsDialog })))
const EditSongDialog = lazy(() => import('./EditSongDialog').then((module) => ({ default: module.EditSongDialog })))
const SmartPlaylistDialog = lazy(() => import('./SmartPlaylistDialog').then((module) => ({ default: module.SmartPlaylistDialog })))
const TastePickerDialog = lazy(() => import('./TastePicker').then((module) => ({ default: module.TastePickerDialog })))

type SongSortField = 'title' | 'album' | 'added'
const pageSize = 30
const searchResultLimit = 50
// Intl.Collator is reused for every comparison instead of building a fresh
// options object inside localeCompare; sorting thousands of songs on each
// search keystroke otherwise dominates the interaction time.
const textCollator = new Intl.Collator(undefined, { sensitivity: 'base' })
const naturalCollator = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true })
/** How many recommendations the radio keeps queued after the current song. */
const RADIO_TAIL = 10
const defaultHomeFilters: HomeFilters = {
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
}

/** The Up Next tuner: one tap reshapes the radio from the track that is playing. */
type UpNextTuner = 'all' | 'similar' | 'same' | 'familiar' | 'discover'

/** The Up Next tuner: one tap reshapes the radio from the track that is playing. */
const upNextTuners: { id: UpNextTuner; label: string }[] = [
  { id: 'all', label: 'All' },
  { id: 'similar', label: 'Similar' },
  { id: 'same', label: 'Same type' },
  { id: 'familiar', label: 'Familiar' },
  { id: 'discover', label: 'Discover' },
]

/** Only the tuner's own knobs change; the rest of the mix the user picked stays. */
const upNextFilters = (filters: HomeFilters, tuner: UpNextTuner): HomeFilters => {
  const base = { ...filters, sameType: tuner === 'same' }
  switch (tuner) {
    case 'similar':
      // The similar queue comes from the sound-alike endpoint instead of these
      // knobs, but the rest of the Home mix still applies when the radio resumes.
      return base
    case 'familiar':
      return { ...base, familiarity: 1 }
    case 'discover':
      return { ...base, familiarity: 0 }
    default:
      return base
  }
}
const smartCollectionPrefix = 'smart:'
const isSmartCollection = (collection: string) => collection.startsWith(smartCollectionPrefix)
const isPlaylistCollection = (collection: string) =>
  !['home', 'library', 'liked', 'radio', 'recap'].includes(collection)
  && !isSmartCollection(collection)

const RADIO_SONG_PREFIX = 'radio:'

/** Internet radio streams through a synthetic Song so it can reuse the player. */
const isRadioSong = (song: Song | null | undefined): boolean =>
  song?.id.startsWith(RADIO_SONG_PREFIX) ?? false
const emptySongs: Song[] = []
const supportedAudioExtensions = new Set(['.aac', '.flac', '.m4a', '.mp3', '.ogg', '.opus', '.wav'])
const maximumImportSizeBytes = 250_000_000

const sessionKey = 'jesty-session'
const themeKey = 'jesty-theme'
const activityKey = 'jesty-show-activity'
const volumeKey = 'jesty-volume'
const sidebarModeKey = 'jesty-sidebar-mode'
const smartPlaylistsHiddenKey = 'jesty-smart-playlists-hidden'

/** Width at which the desktop sidebar folds into its icon rail on its own. */
const sidebarRailQuery = '(max-width: 1100px)'

const desktopShell =
  (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
  || '__TAURI_INTERNALS__' in window
// The OS media stack can replay the last transport command for a few seconds
// after the lid opens while the audio route reconnects.
const WAKE_MEDIA_SESSION_GUARD_MS = 8_000

/** Lets the keybind recorder claim a media button before it controls playback. */
function captureKeybindCode(code: string): boolean {
  const capture = (window as Window & {
    __jestyKeybindCapture?: (code: string) => boolean
  }).__jestyKeybindCapture
  return typeof capture === 'function' && capture(code) === true
}

// The desktop shell overlays the macOS traffic lights on the webview, so the
// sidebar needs some extra room at the top for them.
if (desktopShell) {
  document.documentElement.dataset.desktop = 'true'
}

/** A transparent strip that lets the user drag the desktop window. */
function startWindowDrag(event: ReactMouseEvent<HTMLElement>) {
  if (!desktopShell || event.button !== 0) return
  // Only start the native drag when the background itself was pressed, not a
  // button/input inside it.
  if (event.target !== event.currentTarget) return
  const internals = (window as unknown as {
    __TAURI_INTERNALS__?: {
      invoke?: (command: string, args?: Record<string, unknown>) => Promise<unknown>
    }
  }).__TAURI_INTERNALS__
  void internals?.invoke?.('plugin:window|start_dragging', { label: 'main' })
}

function WindowDragRegion() {
  return (
    <div
      className="window-drag-region"
      data-tauri-drag-region
      onMouseDown={startWindowDrag}
    />
  )
}

/**
 * The session lives in localStorage so closing the tab, the browser or the
 * desktop window no longer signs the user out; it is only dropped on sign out.
 * Private mode and locked-down webviews can refuse it, so sessionStorage is the
 * fallback for the lifetime of the current tab.
 */
function sessionArea(): Storage {
  try {
    // Probe first: localStorage can be unavailable (private mode, storage off).
    localStorage.setItem('__jesty_probe__', '1')
    localStorage.removeItem('__jesty_probe__')
    return localStorage
  } catch {
    return sessionStorage
  }
}

function readSession(): AuthTokens | null {
  try {
    // Older builds kept the session in sessionStorage; still honour it so an
    // upgrade does not sign anybody out.
    const saved = sessionArea().getItem(sessionKey) ?? sessionStorage.getItem(sessionKey)
    if (!saved) return null
    const tokens = JSON.parse(saved) as AuthTokens
    // Sessions stored before roles existed have no role; treat them as plain users until
    // the first token refresh (see the effect in App) fetches the real one.
    return { ...tokens, role: tokens.role === 'admin' ? 'admin' : 'user' }
  } catch {
    return null
  }
}

function sessionNeedsRoleRefresh(): boolean {
  try {
    const saved = sessionArea().getItem(sessionKey) ?? sessionStorage.getItem(sessionKey)
    return saved !== null && !('role' in (JSON.parse(saved) as object))
  } catch {
    return false
  }
}

function readTheme(): Theme {
  return localStorage.getItem(themeKey) === 'light' ? 'light' : 'dark'
}

function readShowActivity(): boolean {
  try {
    return localStorage.getItem(activityKey) !== 'false'
  } catch {
    return true
  }
}

function readSmartPlaylistsHidden(): boolean {
  try {
    return localStorage.getItem(smartPlaylistsHiddenKey) === 'true'
  } catch {
    return false
  }
}

/** The volume the player starts at; 0..1, resetting to full when unreadable. */
function readVolume(): number {
  try {
    const raw = localStorage.getItem(volumeKey)
    if (raw === null) return 1
    const stored = Number(raw)
    return Number.isFinite(stored) && stored > 0 && stored <= 1 ? stored : 1
  } catch {
    return 1
  }
}

/** 'auto' follows the window width; the others are the user's own choice. */
type SidebarMode = 'auto' | 'open' | 'rail'

function readSidebarMode(): SidebarMode {
  try {
    const stored = localStorage.getItem(sidebarModeKey)
    return stored === 'open' || stored === 'rail' ? stored : 'auto'
  } catch {
    return 'auto'
  }
}

function windowIsNarrow(): boolean {
  return typeof window.matchMedia === 'function'
    && window.matchMedia(sidebarRailQuery).matches
}

function getFolderName(filePath: string): string {
  const parts = filePath.split(/[\\/]/).filter(Boolean)
  return parts.at(-2) ?? 'Local file'
}

/** True when the file sits directly in the library root, not in an album folder. */
function isInLibraryRoot(filePath: string, libraryRoot: string): boolean {
  if (!libraryRoot) return false
  const normalize = (value: string) => value.replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase()
  const parts = filePath.replace(/\\/g, '/').split('/')
  parts.pop()
  return normalize(parts.join('/')) === normalize(libraryRoot)
}

function getSongBylineParts(
  song: Song,
  playlistNames: ReadonlySet<string>,
  libraryRoot = '',
): { artist: string; suffix: string } {
  const artist = song.artist || 'Unknown artist'
  const folder = getFolderName(song.filePath)
  const folderIsAlbum = textCollator.compare(folder, song.album ?? '') === 0
  // "Unknown Album" is the neutral folder for untagged files, a folder named
  // after a playlist is what older library layouts produced, and a file
  // loose in the library root has no album folder to name; all three are noise
  // next to the album and artist columns.
  const folderIsPlaylist = playlistNames.has(folder.toLocaleLowerCase())
  const folderIsRoot = isInLibraryRoot(song.filePath, libraryRoot)
  const hidden = folder === 'Local file'
      || folder === 'Unknown Album'
      || folderIsAlbum
      || folderIsPlaylist
      || folderIsRoot
  return { artist, suffix: hidden ? '' : ` · ${folder}` }
}

function getSongByline(
  song: Song,
  playlistNames: ReadonlySet<string>,
  libraryRoot = '',
): string {
  const { artist, suffix } = getSongBylineParts(song, playlistNames, libraryRoot)
  return `${artist}${suffix}`
}

function compareSongs(left: Song, right: Song): number {
  return naturalCollator.compare(left.title, right.title)
    || naturalCollator.compare(left.artist ?? '', right.artist ?? '')
    || naturalCollator.compare(left.album ?? '', right.album ?? '')
    || naturalCollator.compare(left.filePath, right.filePath)
}

function shuffleSongs(songs: Song[]): Song[] {
  const next = [...songs]
  for (let index = next.length - 1; index > 0; index -= 1) {
    const swapIndex = Math.floor(Math.random() * (index + 1))
    const current = next[index]
    const swap = next[swapIndex]
    if (current === undefined || swap === undefined) continue
    next[index] = swap
    next[swapIndex] = current
  }
  return next
}

function buildArtistSearchResults(
  source: Iterable<Song>,
  needle: string,
): ArtistSearchResult[] {
  const normalized = normalizeSearchText(needle)
  if (!normalized) return []
  const grouped = new Map<string, ArtistSearchResult>()
  for (const song of source) {
    const lead = primaryArtist(song.artist)
    if (!lead) continue
    const key = normalizeSearchText(lead)
    if (!key.includes(normalized)) continue
    const existing = grouped.get(key)
    if (existing) {
      existing.songCount += 1
      existing.popularity = (existing.popularity ?? 0) + Math.max(0, song.externalPopularity ?? 0)
      if (!existing.coverSongId && song.id) existing.coverSongId = song.id
    } else {
      grouped.set(key, {
        name: lead,
        songCount: 1,
        coverSongId: song.id,
        popularity: Math.max(0, song.externalPopularity ?? 0),
      })
    }
  }
  return [...grouped.entries()]
    .sort(([keyA, a], [keyB, b]) => {
      const rankA = keyA === normalized ? 0 : keyA.startsWith(normalized) ? 1 : 2
      const rankB = keyB === normalized ? 0 : keyB.startsWith(normalized) ? 1 : 2
      return rankA - rankB
        || b.songCount - a.songCount
        || (b.popularity ?? 0) - (a.popularity ?? 0)
        || a.name.localeCompare(b.name)
    })
    .slice(0, 8)
    .map(([, entry]) => entry)
}

function formatTime(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return '0:00'
  return `${Math.floor(seconds / 60)}:${Math.floor(seconds % 60).toString().padStart(2, '0')}`
}

function formatFileSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return 'Unknown size'
  const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
  let value = bytes
  let unitIndex = 0
  while (value >= 1000 && unitIndex < units.length - 1) {
    value /= 1000
    unitIndex += 1
  }
  const formattedValue = unitIndex === 0
    ? Math.round(value).toString()
    : Number(value.toFixed(1)).toString()
  return `${formattedValue} ${units[unitIndex]}`
}

/** Identifies a dropped file so the same song is not added twice. */
function fileKey(file: File): string {
  return `${file.name}:${file.size}:${file.lastModified}`
}

function formatPlaylistDuration(totalSeconds: number): string {
  if (totalSeconds === 0) return '0 min'

  const hours = Math.floor(totalSeconds / 3600)
  const minutes = Math.floor((totalSeconds % 3600) / 60)
  const seconds = totalSeconds % 60
  if (hours > 0) return minutes > 0 ? `${hours} hr ${minutes} min` : `${hours} hr`
  if (minutes > 0) return seconds > 0 ? `${minutes} min ${seconds} sec` : `${minutes} min`
  return `${seconds} sec`
}

type DesktopUpdatePhase =
  | { phase: 'idle' }
  | { phase: 'checking' }
  | { phase: 'current' }
  | { phase: 'available'; version: string }
  | { phase: 'installing' }
  | { phase: 'error'; message: string }
  | { phase: 'unsupported' }

function updatePhaseFrom(status: DesktopUpdateCheck | null): DesktopUpdatePhase {
  if (!status || !status.supported) return { phase: 'unsupported' }
  if (status.available) return { phase: 'available', version: status.version ?? '' }
  if (status.error) return { phase: 'error', message: status.error }
  return { phase: 'current' }
}

function MetadataBanner({
  job,
  notice,
  matchCount,
  onShowMatches,
}: {
  job: GenreLookupStatus | null
  notice: string | null
  matchCount: number
  onShowMatches: () => void
}) {
  const running = job?.running ?? false
  const percent = running && job && job.total > 0
    ? Math.round((job.processed / job.total) * 100)
    : null
  // Before the total is known the bar has no width; make it sweep instead of
  // sitting empty.
  const indeterminate = running && percent === null
  const detail = running
    ? job && job.total > 0
      ? `${job.processed} of ${job.total} songs · genres, albums, covers and titles`
      : 'Reading the library…'
    : notice ?? ''

  return (
    <section className={`job-banner${running ? '' : ' job-banner--done'}`} role="status" aria-live="polite">
      <div className="job-banner__head">
        {running
          ? <span className="job-banner__spinner" aria-hidden="true" />
          : <Icon name="check" size={15} />}
        <div className="job-banner__text">
          <strong>{running ? 'Updating library metadata' : 'Library metadata updated'}</strong>
          {detail && <span className="job-banner__detail">{detail}</span>}
        </div>
        {percent !== null && <span className="job-banner__percent">{percent}%</span>}
        <div className="job-banner__actions">
          {!running && matchCount > 0 && (
            <button className="job-banner__button" type="button" onClick={onShowMatches}>
              See what was found
            </button>
          )}
        </div>
      </div>
      {running && (
        <div
          className={`job-banner__track${indeterminate ? ' job-banner__track--indeterminate' : ''}`}
          role="progressbar"
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={percent ?? undefined}
          aria-label="Metadata progress"
        >
          <div className="job-banner__fill" style={percent !== null ? { width: `${percent}%` } : undefined} />
        </div>
      )}
    </section>
  )
}

function ActivityCenter({
  analysisJob,
  serverUpdating,
  metadataJob,
  metadataNotice,
  metadataVisible,
  matchCount,
  onCancelAnalysis,
  onShowMatches,
}: {
  analysisJob: AudioAnalysisStatus | null
  serverUpdating: boolean
  metadataJob: GenreLookupStatus | null
  metadataNotice: string | null
  metadataVisible: boolean
  matchCount: number
  onCancelAnalysis: () => void
  onShowMatches: () => void
}) {
  const [open, setOpen] = useState(false)
  const centerRef = useRef<HTMLDivElement | null>(null)

  // Same behaviour as the filters panel: Escape or a click outside closes it.
  // Mounted only while something is running, so a new job opens it closed.
  useEffect(() => {
    if (!open) return
    function onPointerDown(event: PointerEvent) {
      const node = centerRef.current
      const target = event.target as Node | null
      if (node && target && !node.contains(target)) setOpen(false)
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') setOpen(false)
    }
    window.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('keydown', onKeyDown)
    return () => {
      window.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [open])

  const metadataRunning = Boolean(metadataJob?.running)
  const metadataPercent = metadataRunning && metadataJob && metadataJob.total > 0
    ? Math.round((metadataJob.processed / metadataJob.total) * 100)
    : null
  const analysisRunning = analysisJob?.running === true
  const analysisPercent = analysisRunning && analysisJob && analysisJob.total > 0
    ? Math.round((analysisJob.processed / analysisJob.total) * 100)
    : null
  const running = analysisRunning || metadataRunning || serverUpdating
  const label = analysisRunning
    ? analysisPercent !== null ? `Analyzing ${analysisPercent}%` : 'Analyzing…'
    : metadataRunning
      ? metadataPercent !== null ? `Metadata ${metadataPercent}%` : 'Metadata'
      : serverUpdating ? 'Updating…' : 'Metadata ready'
  const detail = analysisRunning
    ? 'Analyzing the audio'
    : metadataRunning
      ? 'Updating library metadata'
      : serverUpdating ? 'Updating the server' : 'Library metadata updated'
  const title = detail

  return (
    <div className="activity-center" ref={centerRef}>
      {open && (
        <div
          className="activity-popover"
          id="activity-popover"
          role="dialog"
          aria-label="Background activity"
        >
          {analysisRunning && analysisJob && (
            <section className="job-banner" role="status" aria-live="polite">
              <div className="job-banner__head">
                <span className="job-banner__spinner" aria-hidden="true" />
                <div className="job-banner__text">
                  <strong>Analyzing the audio</strong>
                  <span className="job-banner__detail">
                    {analysisJob.total > 0
                      ? `${analysisJob.processed} of ${analysisJob.total} songs · tempo, energy and mood`
                      : 'Reading the library…'}
                  </span>
                </div>
                {analysisPercent !== null && (
                  <span className="job-banner__percent">{analysisPercent}%</span>
                )}
                <button
                  className="text-button job-banner__stop"
                  type="button"
                  onClick={onCancelAnalysis}
                >
                  Stop
                </button>
              </div>
              <div
                className="job-banner__track"
                role="progressbar"
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={analysisPercent ?? undefined}
                aria-label="Audio analysis progress"
              >
                <div
                  className="job-banner__fill"
                  style={analysisPercent !== null ? { width: `${analysisPercent}%` } : undefined}
                />
              </div>
            </section>
          )}
          {metadataVisible && (
            <MetadataBanner
              job={metadataJob}
              notice={metadataNotice}
              matchCount={matchCount}
              onShowMatches={onShowMatches}
            />
          )}
          {serverUpdating && (
            <section className="job-banner" role="status" aria-live="polite">
              <div className="job-banner__head">
                <span className="job-banner__spinner" aria-hidden="true" />
                <div className="job-banner__text">
                  <strong>Updating the server</strong>
                  <span className="job-banner__detail">
                    It restarts on its own when it is ready.
                  </span>
                </div>
              </div>
            </section>
          )}
        </div>
      )}

      <button
        className={`activity-fab${open ? ' activity-fab--open' : ''}`}
        type="button"
        aria-expanded={open}
        aria-haspopup="dialog"
        aria-controls="activity-popover"
        aria-label={`Background activity: ${title}. ${open ? 'Hide the details' : 'Show the details'}`}
        title={title}
        onClick={() => setOpen((value) => !value)}
      >
        {running
          ? <span className="activity-fab__spinner" aria-hidden="true" />
          : <Icon name="check" size={15} />}
        <span className="activity-fab__label">{label}</span>
        <Icon name="chevronUp" size={14} />
      </button>
    </div>
  )
}

function MetadataMatchesDialog({
  matches,
  onClose,
}: {
  matches: GenreMatch[]
  onClose: () => void
}) {
  return (
    <div className="dialog-scrim" onClick={onClose}>
      <section
        className="matches-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="metadata-matches-title"
        onClick={(event) => event.stopPropagation()}
      >
        <header className="matches-dialog__head">
          <div>
            <h2 id="metadata-matches-title">What the lookup found</h2>
            <p>
              {matches.length} song{matches.length === 1 ? '' : 's'} changed just now.
            </p>
          </div>
          <button className="icon-button" type="button" onClick={onClose} aria-label="Close matches">
            <Icon name="close" size={14} />
          </button>
        </header>
        <ul className="matches-dialog__list">
          {matches.map((match) => (
            <li key={`${match.songId}:${match.title}`} className="matches-dialog__row">
              <div className="matches-dialog__song">
                <strong>{match.title}</strong>
                <small>{match.artist ?? 'Unknown artist'}</small>
              </div>
              <div className="matches-dialog__found">
                {match.album && <span className="matches-badge">{match.album}</span>}
                {match.genre && <span className="matches-badge matches-badge--genre">{match.genre}</span>}
                {match.cover && (
                  <span className="matches-badge matches-badge--cover">
                    <Icon name="check" size={11} /> Cover
                  </span>
                )}
                {match.moved && (
                  <span className="matches-badge">
                    <Icon name="check" size={11} /> Moved
                  </span>
                )}
                {!match.album && !match.genre && !match.cover && (
                  <span className="matches-badge matches-badge--title">Title fixed</span>
                )}
              </div>
              {match.previousTitle && match.previousTitle !== match.title && (
                <small className="matches-dialog__previous">was “{match.previousTitle}”</small>
              )}
            </li>
          ))}
        </ul>
      </section>
    </div>
  )
}

interface LibraryData {
  songs: Song[]
  likedSongs: Song[]
  playlists: PlaylistSummary[]
  ratings: Record<string, number>
  smartPlaylists: SmartPlaylistSummary[]
  meta: LibraryMeta
}

interface CollectionCoverInfo {
  hasCover: boolean
  /** When the image last changed; part of the cache key so a new cover is
   *  fetched after a reload instead of reusing the previous one from disk. */
  updatedAt: number
}

function coverUpdatedAt(value: string | null | undefined): number {
  const parsed = value ? Date.parse(value) : Number.NaN
  return Number.isFinite(parsed) ? parsed : 0
}

interface DuplicatePrompt {
  song: Song
  playlistId: string
}

async function loadLibraryForSession(tokens: AuthTokens): Promise<LibraryData & { tokens: AuthTokens }> {
  const load = async (accessToken: string) => {
    // ?libraryMode=paged|full (or localStorage for the desktop shell) lets a
    // large-library client be tested on any server without changing the threshold.
    let forced: string | null = null
    if (typeof window !== 'undefined') {
      forced = new URLSearchParams(window.location.search).get('libraryMode')
      if (forced !== 'paged' && forced !== 'full') {
        try {
          forced = window.localStorage.getItem('jesty-library-mode')
        } catch {
          forced = null
        }
      }
    }
    const modeOverride = forced === 'paged' || forced === 'full' ? forced : undefined
    const meta = await getLibraryMeta(accessToken, modeOverride).catch(() => null)
    if (meta?.libraryVersion) {
      // A new library version can mean fresh covers or artwork fetched by the
      // server's metadata lookup; every listener must drop the old cover cache,
      // not only admins polling the lookup status.
      try {
        const storedVersion = window.localStorage.getItem('jesty-library-version')
        if (storedVersion !== meta.libraryVersion) invalidateCovers()
        window.localStorage.setItem('jesty-library-version', meta.libraryVersion)
      } catch {
        // Storage can be refused; the covers still refresh for this session.
      }
    }
    const paged = meta?.searchMode === 'paged'
    const [songs, likedSongs, playlists, ratingList, smartPlaylists] = await Promise.all([
      paged ? Promise.resolve([] as Song[]) : getSongs(accessToken),
      getLikedSongs(accessToken),
      getPlaylists(accessToken),
      // Older servers do not have ratings or smart playlists; the library still loads.
      getRatings(accessToken).catch(() => []),
      getSmartPlaylists(accessToken).catch(() => []),
    ])
    const ratings: Record<string, number> = {}
    for (const item of ratingList) ratings[item.songId] = item.rating
    const resolvedMeta: LibraryMeta = meta ?? {
      songCount: songs.length,
      libraryVersion: '',
      searchMode: 'full',
      threshold: 0,
    }
    return { songs, likedSongs, playlists, ratings, smartPlaylists, meta: resolvedMeta }
  }

  try {
    return { ...await load(tokens.accessToken), tokens }
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 401) throw error

    const refreshed = await refreshTokens(tokens.refreshToken)
    return { ...await load(refreshed.accessToken), tokens: refreshed }
  }
}

async function scanAsAdmin(tokens: AuthTokens): Promise<void> {
  if (tokens.role !== 'admin') return
  try {
    await scanSongsIfNeeded(tokens.accessToken)
  } catch (error) {
    // Scanning is a convenience; a forbidden scan, or one refused because an
    // import is writing files (409), must never block loading the library.
    if (error instanceof ApiError && (error.status === 403 || error.status === 409)) return
    throw error
  }
}

/// A request only means "offline" when the browser could not reach the server.
/// A 5xx or a 409 from a busy server is an error, not a lost connection.
function isOfflineError(error: unknown): boolean {
  if (error instanceof ApiError && error.status === 0) return true
  return typeof navigator !== 'undefined' && navigator.onLine === false
}

async function scanLibraryForSession(tokens: AuthTokens): Promise<AuthTokens> {
  try {
    await scanAsAdmin(tokens)
    return tokens
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 401) throw error
    const refreshedTokens = await refreshTokens(tokens.refreshToken)
    await scanAsAdmin(refreshedTokens)
    return refreshedTokens
  }
}

/// Opening the library must not hang on the server-side scan. A metadata job or
/// a big rescan can keep that POST busy for minutes; load what the server has
/// now and let the next Refresh pick up files the scan eventually finds.
async function scanLibraryWithTimeout(
  tokens: AuthTokens,
  timeoutMs: number,
): Promise<AuthTokens> {
  let timer: number | undefined
  const scan = scanLibraryForSession(tokens).catch(() => null)
  const timeout = new Promise<null>((resolve) => {
    timer = window.setTimeout(() => resolve(null), timeoutMs)
  })
  try {
    return await Promise.race([scan, timeout]) ?? tokens
  } finally {
    if (timer !== undefined) window.clearTimeout(timer)
  }
}

function replaceSong(list: Song[], updated: Song): Song[] {
  return list.map((song) => song.id === updated.id ? updated : song)
}

const QueueItem = memo(function QueueItem({
  song,
  index,
  isCurrent,
  isDragging,
  isDropTarget,
  isLast,
  accessToken,
  canReorder,
  onPlay,
  onMove,
  onDragStart,
  onDragOver,
  onDragLeave,
  onDrop,
  onDragEnd,
  onMenu,
  onOpenArtist,
  itemRef,
}: {
  song: Song
  index: number
  isCurrent: boolean
  isDragging: boolean
  isDropTarget: boolean
  isLast: boolean
  accessToken: string
  canReorder: boolean
  onPlay: (index: number) => void
  onMove: (fromIndex: number, toIndex: number) => void
  onDragStart: (index: number) => void
  onDragOver: (index: number) => void
  onDragLeave: (index: number) => void
  onDrop: (index: number) => void
  onDragEnd: () => void
  onMenu: (song: Song, index: number, x: number, y: number) => void
  onOpenArtist: (artist: string) => void
  itemRef?: Ref<HTMLLIElement>
}) {
  // Long-press opens the same menu a right click does. The timer lives per row,
  // and the flag swallows the click the browser fires when the finger lifts.
  const pressRef = useRef<{ timer: number; x: number; y: number } | null>(null)
  const suppressPlayRef = useRef(false)

  const cancelPress = useCallback(() => {
    if (!pressRef.current) return
    window.clearTimeout(pressRef.current.timer)
    pressRef.current = null
  }, [])

  useEffect(() => cancelPress, [cancelPress])

  const startPress = (x: number, y: number) => {
    cancelPress()
    suppressPlayRef.current = false
    pressRef.current = {
      x,
      y,
      timer: window.setTimeout(() => {
        pressRef.current = null
        suppressPlayRef.current = true
        onMenu(song, index, x, y)
      }, 450),
    }
  }

  const movePress = (x: number, y: number) => {
    const press = pressRef.current
    if (!press) return
    if (Math.hypot(x - press.x, y - press.y) > 10) cancelPress()
  }

  // A long press outside the play button emits no click to swallow, so the flag
  // is cleared on the next task instead of leaking into the following tap.
  const finishPress = useCallback(() => {
    cancelPress()
    if (!suppressPlayRef.current) return
    window.setTimeout(() => {
      suppressPlayRef.current = false
    }, 0)
  }, [cancelPress])

  const play = () => {
    if (suppressPlayRef.current) {
      suppressPlayRef.current = false
      return
    }
    onPlay(index)
  }

  return (
    <li
      className={`queue-item${isCurrent ? ' queue-item--current' : ''}${isDragging ? ' queue-item--dragging' : ''}${isDropTarget ? ' queue-item--drop' : ''}`}
      ref={itemRef}
      draggable={canReorder}
      onContextMenu={(event) => {
        event.preventDefault()
        onMenu(song, index, event.clientX, event.clientY)
      }}
      onTouchStart={(event) => {
        const touch = event.touches[0]
        if (touch) startPress(touch.clientX, touch.clientY)
      }}
      onTouchMove={(event) => {
        const touch = event.touches[0]
        if (touch) movePress(touch.clientX, touch.clientY)
      }}
      onTouchEnd={finishPress}
      onTouchCancel={finishPress}
      onDragStart={(event) => {
        event.dataTransfer.effectAllowed = 'move'
        event.dataTransfer.setData('text/plain', String(index))
        onDragStart(index)
      }}
      onDragOver={(event) => {
        event.preventDefault()
        event.dataTransfer.dropEffect = 'move'
        onDragOver(index)
      }}
      onDragLeave={() => onDragLeave(index)}
      onDrop={(event) => {
        event.preventDefault()
        onDrop(index)
      }}
      onDragEnd={onDragEnd}
    >
      {canReorder && (
        <span className="queue-item__handle" aria-hidden="true"><Icon name="dragHandle" size={16} /></span>
      )}
      <span className="queue-item__index">{index + 1}</span>
      <CoverArt song={song} accessToken={accessToken} size="sm" />
      <div className="queue-item__info">
        <button
          className="queue-item__title"
          type="button"
          aria-label={`Play ${song.title}`}
          onClick={play}
          title={`Play ${song.title}`}
        >
          <strong>{song.title}</strong>
        </button>
        {song.artist ? (
          <button
            className="queue-item__artist"
            type="button"
            aria-label={`Open ${song.artist}`}
            title={`Open ${song.artist}`}
            onClick={() => onOpenArtist(song.artist ?? '')}
          >
            <small>{song.artist}</small>
          </button>
        ) : (
          <small>Unknown artist</small>
        )}
      </div>
      <span className="queue-item__actions">
        <button
          className="icon-button queue-item__move"
          type="button"
          aria-label={`Move ${song.title} up`}
          title="Move up"
          disabled={!canReorder || index === 0}
          onClick={() => onMove(index, index - 1)}
        >
          <Icon name="chevronUp" size={16} />
        </button>
        <button
          className="icon-button queue-item__move"
          type="button"
          aria-label={`Move ${song.title} down`}
          title="Move down"
          disabled={!canReorder || isLast}
          onClick={() => onMove(index, index + 1)}
        >
          <Icon name="chevronDown" size={16} />
        </button>
      </span>
    </li>
  )
})

function NowPlayingPanel({
  currentSong,
  queue,
  queueIndex,
  queueName,
  accessToken,
  radioTuner,
  onTuneRadio,
  onPlayIndex,
  onReorder,
  onRemoveQueueItem,
  onReplaceQueueItem,
  onShareSong,
  canReorder,
  canEditQueue,
  onOpenArtist,
  onOpenAlbum,
  playlists,
  onAddToPlaylist,
  ratings,
  onRateSong,
  onClose,
}: {
  currentSong: Song
  queue: Song[]
  queueIndex: number
  queueName: string
  accessToken: string
  radioTuner: UpNextTuner
  onTuneRadio: (tuner: UpNextTuner) => void
  onPlayIndex: (index: number) => void
  onReorder: (fromIndex: number, toIndex: number) => void
  onRemoveQueueItem: (index: number) => void
  onReplaceQueueItem: (index: number) => void
  onShareSong?: (song: Song) => void
  canReorder: boolean
  /** A party guest can reorder (via commands) but not remove or replace. */
  canEditQueue: boolean
  onOpenArtist: (artist: string) => void
  onOpenAlbum: (song: Song) => void
  playlists: PlaylistSummary[]
  onAddToPlaylist: (song: Song, playlistId: string) => void
  ratings: Record<string, number>
  onRateSong: (song: Song, rating: number) => void
  onClose: () => void
}) {
  const [draggingIndex, setDraggingIndex] = useState<number | null>(null)
  const [dropIndex, setDropIndex] = useState<number | null>(null)
  const [queueMenu, setQueueMenu] = useState<{ song: Song; index: number; x: number; y: number } | null>(null)
  const currentItemRef = useRef<HTMLLIElement>(null)
  const draggingIndexRef = useRef<number | null>(null)
  // Keep the latest handlers in refs so the memoized rows never need to re-render.
  const onPlayIndexRef = useRef(onPlayIndex)
  const onReorderRef = useRef(onReorder)

  useEffect(() => {
    onPlayIndexRef.current = onPlayIndex
    onReorderRef.current = onReorder
  })

  useEffect(() => {
    currentItemRef.current?.scrollIntoView?.({ block: 'nearest' })
  }, [])

  // Stable keys for the queue list: a song's occurrence number, not its position,
  // so shuffling or dragging does not remount (and re-flash) every row.
  const queueKeys = useMemo(() => {
    const seen = new Map<string, number>()
    return queue.map((song) => {
      const occurrence = (seen.get(song.id) ?? 0) + 1
      seen.set(song.id, occurrence)
      return `${song.id}#${occurrence}`
    })
  }, [queue])

  // Highlight the track that is actually playing. After a shuffle the stored index
  // can point at another song for a moment, which made the wrong row turn red as
  // if it had just been played.
  const playingIndex = queue[queueIndex]?.id === currentSong.id
    ? queueIndex
    : queue.findIndex((song) => song.id === currentSong.id)

  const handlePlay = useCallback((index: number) => onPlayIndexRef.current(index), [])
  const handleMenu = useCallback((song: Song, index: number, x: number, y: number) => {
    setQueueMenu({ song, index, x, y })
  }, [])
  const handleMove = useCallback(
    (fromIndex: number, toIndex: number) => onReorderRef.current(fromIndex, toIndex),
    [],
  )
  const handleDragStart = useCallback((index: number) => {
    draggingIndexRef.current = index
    setDraggingIndex(index)
  }, [])
  const handleDragOver = useCallback((index: number) => {
    if (draggingIndexRef.current !== null && draggingIndexRef.current !== index) {
      // Bail out when the target did not change; drag-over fires continuously.
      setDropIndex((current) => (current === index ? current : index))
    }
  }, [])
  const handleDragLeave = useCallback((index: number) => {
    setDropIndex((current) => (current === index ? null : current))
  }, [])
  const handleDrop = useCallback((index: number) => {
    const from = draggingIndexRef.current
    if (from !== null && from !== index) onReorderRef.current(from, index)
    draggingIndexRef.current = null
    setDraggingIndex(null)
    setDropIndex(null)
  }, [])
  const handleDragEnd = useCallback(() => {
    draggingIndexRef.current = null
    setDraggingIndex(null)
    setDropIndex(null)
  }, [])

  return (
    <div
      className="dialog-scrim dialog-scrim--now-playing"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section className="now-playing" role="dialog" aria-modal="true" aria-labelledby="now-playing-title">
        <header className="now-playing__header">
          <div className="now-playing__heading">
            <p className="now-playing__eyebrow">Now playing</p>
            <h2 id="now-playing-title">{queueName}</h2>
          </div>
          <button className="icon-button" type="button" aria-label="Close now playing" title="Close" onClick={onClose}>
            <Icon name="close" size={18} />
          </button>
        </header>
        <div className="now-playing__body">
          <div className="now-playing__current">
            <CoverArt song={currentSong} accessToken={accessToken} size="lg" eager />
            <div className="now-playing__meta">
              <strong>{currentSong.title}</strong>
              {isRadioSong(currentSong) || !currentSong.artist
                ? <span>{currentSong.artist || 'Unknown artist'}</span>
                : (
                  <button
                    className="now-playing__link"
                    type="button"
                    title={`Open ${currentSong.artist}`}
                    onClick={() => onOpenArtist(currentSong.artist ?? '')}
                  >
                    {currentSong.artist}
                  </button>
                )}
              {currentSong.album && (
                isRadioSong(currentSong)
                  ? <span className="now-playing__album">{currentSong.album}</span>
                  : (
                    <button
                      className="now-playing__link now-playing__album"
                      type="button"
                      title={`Open ${currentSong.album}`}
                      onClick={() => onOpenAlbum(currentSong)}
                    >
                      {currentSong.album}
                    </button>
                  )
              )}
            </div>
            <Lyrics key={currentSong.id} song={currentSong} accessToken={accessToken} />
          </div>
          <div className="now-playing__queue">
            {!isRadioSong(currentSong) && (
              <div className="now-playing__tuners" role="group" aria-label="Tune up next">
                {upNextTuners.map((tuner) => (
                  <button
                    key={tuner.id}
                    className={`home-mix__preset${radioTuner === tuner.id ? ' home-mix__preset--active' : ''}`}
                    type="button"
                    aria-pressed={radioTuner === tuner.id}
                    onClick={() => onTuneRadio(tuner.id)}
                  >
                    {tuner.label}
                  </button>
                ))}
              </div>
            )}
            <div className="now-playing__queue-head">
              <h3>Queue</h3>
              <span>{queue.length} {queue.length === 1 ? 'song' : 'songs'}</span>
            </div>
            {queue.length === 0 ? (
              <p className="now-playing__empty">Nothing queued yet.</p>
            ) : (
              <ol className="queue-list">
                {queue.map((song, index) => (
                  <QueueItem
                    // Duplicates are legal in a queue, so the key counts occurrences.
                    // It must not include the position: keying by index remounted every
                    // row on shuffle or reorder, which made the list flicker.
                    key={queueKeys[index]}
                    song={song}
                    index={index}
                    isCurrent={index === playingIndex}
                    isDragging={draggingIndex === index}
                    isDropTarget={dropIndex === index && draggingIndex !== null && draggingIndex !== index}
                    isLast={index === queue.length - 1}
                    accessToken={accessToken}
                    canReorder={canReorder}
                    onPlay={handlePlay}
                    onMove={handleMove}
                    onMenu={handleMenu}
                    onOpenArtist={onOpenArtist}
                    onDragStart={handleDragStart}
                    onDragOver={handleDragOver}
                    onDragLeave={handleDragLeave}
                    onDrop={handleDrop}
                    onDragEnd={handleDragEnd}
                    itemRef={index === playingIndex ? currentItemRef : undefined}
                  />
                ))}
              </ol>
            )}
          </div>
        </div>
      </section>
      {queueMenu && (
        <SongContextMenu
          song={queueMenu.song}
          x={queueMenu.x}
          y={queueMenu.y}
          onClose={() => setQueueMenu(null)}
          playlists={isRadioSong(queueMenu.song) ? undefined : playlists}
          onAddToPlaylist={isRadioSong(queueMenu.song) ? undefined : onAddToPlaylist}
          rating={ratings[queueMenu.song.id] ?? 0}
          onRate={isRadioSong(queueMenu.song) ? undefined : onRateSong}
          onOpenAlbum={isRadioSong(queueMenu.song) ? undefined : onOpenAlbum}
          onOpenArtist={isRadioSong(queueMenu.song)
            ? undefined
            : (song) => onOpenArtist(song.artist ?? '')}
          onReplaceInQueue={canEditQueue && queueMenu.index !== playingIndex
            ? () => onReplaceQueueItem(queueMenu.index)
            : undefined}
          onShare={onShareSong}
          onRemoveFromQueue={canEditQueue && queueMenu.index !== playingIndex
            ? () => onRemoveQueueItem(queueMenu.index)
            : undefined}
        />
      )}
    </div>
  )
}

function ScrollToTopButton({ target }: { target: RefObject<HTMLElement | null> }) {
  const [visible, setVisible] = useState(false)

  useEffect(() => {
    const container = target.current
    const update = () => {
      // Desktop scrolls the main column; the phone scrolls the window itself.
      const containerTop = container?.scrollTop ?? 0
      const windowTop = window.scrollY
        || document.scrollingElement?.scrollTop
        || document.documentElement.scrollTop
        || document.body.scrollTop
        || 0
      // Phones have a much shorter viewport, so the button should show sooner.
      const mobile = typeof window.matchMedia === 'function'
        && window.matchMedia('(max-width: 900px)').matches
      const threshold = mobile ? 160 : 480
      setVisible(Math.max(containerTop, windowTop) > threshold)
    }
    update()
    container?.addEventListener('scroll', update, { passive: true })
    window.addEventListener('scroll', update, { passive: true })
    window.addEventListener('resize', update)
    return () => {
      container?.removeEventListener('scroll', update)
      window.removeEventListener('scroll', update)
      window.removeEventListener('resize', update)
    }
  }, [target])

  if (!visible) return null

  return (
    <button
      className="scroll-to-top"
      type="button"
      onClick={() => {
        const container = target.current
        if (container) {
          try {
            container.scrollTo({ top: 0, behavior: 'smooth' })
          } catch {
            // Some embedded/test webviews do not implement scrolling.
          }
        }
        window.scrollTo({ top: 0, behavior: 'smooth' })
      }}
      aria-label="Scroll to top"
      title="Back to top"
    >
      <Icon name="chevronUp" size={18} />
    </button>
  )
}

/** Audio ready to start in the idle deck while the current track is still audible. */
interface PreparedCrossfadeTrack {
  song: Song
  index: number
  url: string
  gainDb: number | null
  /** When the streaming ticket behind `url` stops working; absent for blobs. */
  expiresAt?: string
}

function preparedTrackExpired(track: PreparedCrossfadeTrack): boolean {
  if (!track.expiresAt) return false
  const expiresAt = Date.parse(track.expiresAt)
  return Number.isNaN(expiresAt) || expiresAt <= Date.now() + 15_000
}

interface VolumeFadeStep {
  audio: HTMLAudioElement
  from: number
  to: number
  /** Crossfade decks use an equal-power pair so the middle does not dip. */
  curve?: 'linear' | 'cosine' | 'sine'
  /** The incoming crossfade deck keeps its target even when muted to 0. */
  incoming?: boolean
}

interface VolumeFade {
  steps: VolumeFadeStep[]
  startedAt: number
  durationMs: number
  timer: number | null
  timeout: number | null
  onDone: (() => void) | undefined
}

function LibraryScreen({
  tokens,
  songs,
  libraryPaged,
  libraryTotal,
  libraryVersion,
  searchRevision,
  sharedPlaylistsVersion,
  messagesVersion,
  likedSongs,
  ratings,
  smartPlaylists,
  selectedSmart,
  onRefreshSmartPlaylists,
  playbackGainDb,
  playlists,
  selectedPlaylist,
  activeCollection,
  loading,
  playlistLoading,
  offlineMode,
  error,
  actionError,
  playlistNotice,
  onDismissPlaylistNotice,
  query,
  setQuery,
  onRefresh,
  onLibraryChanged,
  onLogout,
  onSelectCollection,
  onCreatePlaylist,
  onImportPlaylist,
  onImportSongs,
  onDeleteSong,
  onUpdateSong,
  homeData,
  homeLoading,
  homeError,
  homeNotice,
  showMessages,
  onSelectMessages,
  messageUnread,
  messageUnreadVersion,
  onMessagesRead,
  messagePeer,
  quickChat,
  onCloseQuickChat,
  onMessageUser,
  homeFilters,
  onHomeFiltersChange,
  onRefreshHome,
  onRecommendationFeedback,
  onDeletePlaylist,
  onLeavePlaylist,
  onSetPlaylistVisibility,
  onUploadPlaylistCover,
  onRemovePlaylistCover,
  onPlaylistCopied,
  onInvitePlaylistMember,
  onRemovePlaylistMember,
  playlistCoverVersion,
  onClearActionError,
  onSetActionError,
  onPlaySong,
  onPlayNextInQueue,
  onAddToQueue,
  onShufflePlay,
  onPlayRadio,
  onPlayPrevious,
  onPlayNext,
  onToggleShuffle,
  onToggleLike,
  onRateSong,
  onAddToPlaylist,
  onAddSongsToPlaylist,
  onRemoveFromPlaylist,
  currentSong,
  playbackQueue,
  playbackQueueIndex,
  playbackSource,
  playbackUrl,
  playbackRevision,
  playbackBusy,
  playbackError,
  onPrepareCrossfadeNext,
  onCrossfadeActivate,
  onPlaybackTime,
  onPlaybackEnded,
  canPlayNext,
  shuffleEnabled,
  shuffleAvailable,
  isRadio,
  playingRadioId,
  radioFavicon,
  onPlayQueueIndex,
  onSyncQueue,
  onReorderQueue,
  onRemoveQueueItem,
  onReplaceQueueItem,
  radioTuner,
  onTuneRadio,
  duplicatePrompt,
  duplicateBusy,
  onConfirmDuplicate,
  onCancelDuplicate,
  showProfile,
  profile,
  profileLoading,
  profileError,
  profileNotice,
  onOpenProfile,
  onUpdateEmail,
  onChangePassword,
  onUploadAvatar,
  onRemoveAvatar,
  onDeleteAccount,
  withAccessToken,
  theme,
  onToggleTheme,
}: {
  tokens: AuthTokens
  songs: Song[]
  libraryPaged: boolean
  libraryTotal: number
  libraryVersion: string
  searchRevision: number
  sharedPlaylistsVersion: string
  messagesVersion: string
  likedSongs: Song[]
  ratings: Record<string, number>
  smartPlaylists: SmartPlaylistSummary[]
  selectedSmart: SmartPlaylistDetails | null
  onRefreshSmartPlaylists: () => void
  playbackGainDb: number | null
  playlists: PlaylistSummary[]
  selectedPlaylist: PlaylistDetails | null
  activeCollection: string
  loading: boolean
  playlistLoading: boolean
  offlineMode: boolean
  error: string
  actionError: string
  playlistNotice: string
  query: string
  setQuery: (query: string) => void
  onRefresh: () => void
  onLibraryChanged: () => void
  onLogout: () => void
  onSelectCollection: (collection: string) => void
  onCreatePlaylist: (name: string) => Promise<void>
  onImportPlaylist: (file: File) => Promise<void>
  onImportSongs: (files: File[]) => Promise<boolean>
  onDeleteSong: (songId: string) => Promise<boolean>
  onUpdateSong: (songId: string, edit: SongEdit) => Promise<void>
  homeData: HomeData | null
  homeLoading: boolean
  homeError: string
  homeNotice: string
  showMessages: boolean
  onSelectMessages: () => void
  messageUnread: number
  messageUnreadVersion: number
  onMessagesRead: () => void
  messagePeer: MessagePerson | null
  quickChat: MessagePerson | null
  onCloseQuickChat: () => void
  onMessageUser: (person: MessagePerson) => void
  homeFilters: HomeFilters
  onHomeFiltersChange: (patch: Partial<HomeFilters>) => void
  /** Re-rolls the Home shelf with a fresh sampling seed. */
  onRefreshHome: () => void
  onRecommendationFeedback: (song: Song, kind: RecommendationFeedback) => void
  onDeletePlaylist: (playlistId: string) => void
  onLeavePlaylist: (playlistId: string) => void
  onSetPlaylistVisibility: (playlistId: string, isPublic: boolean) => void
  onUploadPlaylistCover: (playlistId: string, file: File) => Promise<boolean>
  onRemovePlaylistCover: (playlistId: string) => Promise<boolean>
  onPlaylistCopied: (playlist: PlaylistSummary) => void
  onInvitePlaylistMember: (playlistId: string, username: string) => Promise<void>
  onRemovePlaylistMember: (playlistId: string, memberUserId: string) => Promise<void>
  playlistCoverVersion: number
  onClearActionError: () => void
  onSetActionError: (message: string) => void
  onDismissPlaylistNotice: () => void
  onPlaySong: (
    song: Song,
    queue: Song[],
    queueName: string,
    queueIndex: number,
    seedRadio?: boolean,
    radioQueue?: Song[],
  ) => void
  onPlayNextInQueue: (song: Song) => void
  onAddToQueue: (song: Song) => void
  onShufflePlay: (queue: Song[], queueName: string) => void
  onPlayRadio: (station: RadioStation) => void
  onPlayPrevious: () => void
  onPlayNext: () => void
  onToggleShuffle: () => void
  onToggleLike: (song: Song) => void
  onRateSong: (song: Song, rating: number) => void
  onAddToPlaylist: (song: Song, playlistId: string) => Promise<void>
  onAddSongsToPlaylist: (songs: Song[], playlistId: string) => Promise<boolean>
  onRemoveFromPlaylist: (songId: string, playlistId: string) => void
  currentSong: Song | null
  playbackQueue: Song[]
  playbackQueueIndex: number
  playbackSource: string
  playbackUrl: string
  playbackRevision: number
  playbackBusy: boolean
  playbackError: string
  /** Resolves the next queued track's audio without changing playback state. */
  onPrepareCrossfadeNext: () => Promise<PreparedCrossfadeTrack | null>
  /** Commits a prepared next track once its deck is actually playing. */
  onCrossfadeActivate: (prepared: PreparedCrossfadeTrack) => boolean
  /** Reports the playback position so the listening log can count the seconds heard. */
  onPlaybackTime: (position: number) => void
  /** Called when the track reached its end, before the next one starts. */
  onPlaybackEnded: () => void
  canPlayNext: boolean
  shuffleEnabled: boolean
  /** Whether the queue playing has an order the listener can shuffle. */
  shuffleAvailable: boolean
  isRadio: boolean
  playingRadioId: string | null
  radioFavicon: string | null
  onPlayQueueIndex: (index: number) => void
  onSyncQueue: (queue: Song[], index: number, name: string) => void
  onReorderQueue: (fromIndex: number, toIndex: number) => void
  onRemoveQueueItem: (index: number) => void
  onReplaceQueueItem: (index: number) => void
  radioTuner: UpNextTuner
  onTuneRadio: (tuner: UpNextTuner) => void
  duplicatePrompt: DuplicatePrompt | null
  duplicateBusy: boolean
  onConfirmDuplicate: () => void
  onCancelDuplicate: () => void
  showProfile: boolean
  profile: AccountProfile | null
  profileLoading: boolean
  profileError: string
  profileNotice: string
  onOpenProfile: () => void
  onUpdateEmail: (email: string) => Promise<boolean>
  onChangePassword: (currentPassword: string, newPassword: string) => Promise<boolean>
  onUploadAvatar: (file: File) => Promise<boolean>
  onRemoveAvatar: () => Promise<boolean>
  onDeleteAccount: () => Promise<boolean>
  withAccessToken: WithAccessToken
  theme: Theme
  onToggleTheme: () => void
}) {
  const [page, setPage] = useState(1)
  const [pagedSongs, setPagedSongs] = useState<Song[]>([])
  const [pagedTotal, setPagedTotal] = useState(libraryTotal)
  const [pagedHasMore, setPagedHasMore] = useState(false)
  const [pagedSearchHasMore, setPagedSearchHasMore] = useState(false)
  const [pagedLoading, setPagedLoading] = useState(false)
  const [pagedError, setPagedError] = useState('')
  const pagedPageRef = useRef(1)
  const pagedRequestSeq = useRef(0)
  const [pagedAddSongs, setPagedAddSongs] = useState<Song[]>([])
  const [pagedAddPage, setPagedAddPage] = useState(1)
  const [pagedAddHasMore, setPagedAddHasMore] = useState(false)
  const [pagedAddLoading, setPagedAddLoading] = useState(false)
  const [pagedAddLoadingMore, setPagedAddLoadingMore] = useState(false)
  const [pagedAddError, setPagedAddError] = useState('')
  const [pagedAddReload, setPagedAddReload] = useState(0)
  const pagedAddSeq = useRef(0)
  const albumRequestSeq = useRef(0)
  const selectedAddSongsRef = useRef(new Map<string, Song>())
  const [pagedArtistSongs, setPagedArtistSongs] = useState<Song[]>([])
  const pagedArtistRequestSeq = useRef(0)
  const [pagedEditArtistSongs, setPagedEditArtistSongs] = useState<Song[]>([])
  const pagedEditRequestSeq = useRef(0)
  const [showActivity, setShowActivity] = useState(readShowActivity)
  const [sidebarMode, setSidebarMode] = useState<SidebarMode>(readSidebarMode)
  const [narrowWindow, setNarrowWindow] = useState(windowIsNarrow)
  // Phones get an inline search experience on Home: the field stays pinned at
  // the top and the results render under it instead of behind the keyboard.
  const [phoneWindow, setPhoneWindow] = useState(
    () => typeof window.matchMedia === 'function'
      && window.matchMedia('(max-width: 900px)').matches,
  )
  const mobileSearchInputRef = useRef<HTMLInputElement>(null)
  const offline = useOfflineDownloads(tokens, withAccessToken)
  useDismissableMenus()

  // A playlist kept on this device must pick up a song the moment it is added,
  // not only on the next background sync.
  async function addToPlaylistWithSync(song: Song, playlistId: string) {
    await onAddToPlaylist(song, playlistId)
    await offline.syncPlaylist(playlistId)
  }
  // New albums by the artists this listener plays. The server checks Deezer once a
  // day, so this hook only reads its cache and keeps the bell in sync.
  const releases = useReleaseNotifications(tokens.userId, withAccessToken)
  // Playlists the admin pulled from a synced server. Each listener picks the ones
  // they want; the bell shows the ones nobody added yet.
  const [sharedPlaylists, setSharedPlaylists] = useState<SharedPlaylistInfo[]>([])
  const [sharedDialogOpen, setSharedDialogOpen] = useState(false)
  const [sharedDialogId, setSharedDialogId] = useState<string | null>(null)
  const refreshSharedPlaylists = useCallback(() => {
    void withAccessToken((token) => getSharedPlaylists(token))
      .then((items) => setSharedPlaylists(Array.isArray(items) ? items : []))
      .catch(() => setSharedPlaylists([]))
  }, [withAccessToken])
  useEffect(() => {
    refreshSharedPlaylists()
  }, [refreshSharedPlaylists, sharedPlaylistsVersion])
  // A message that arrived while the app was in the background should show up
  // in an open chat at once instead of waiting for its poll tick.
  useEffect(() => {
    if (!messagesVersion) return
    setMessageRevision((value) => value + 1)
  }, [messagesVersion])
  const visibleSharedPlaylists = sharedPlaylists.filter((item) => !item.dismissed)
  const pendingSharedPlaylists = visibleSharedPlaylists.filter((item) => !item.imported)
  const notificationCount = releases.unread + pendingSharedPlaylists.length
  const [releasesOpen, setReleasesOpen] = useState(false)
  const releasesRef = useRef<HTMLDivElement>(null)
  // The user's own choice wins; 'auto' only folds the sidebar when the desktop
  // window is too narrow to show its labels.
  const sidebarRail = desktopShell
    && (sidebarMode === 'rail' || (sidebarMode === 'auto' && narrowWindow))
  const [selectedUser, setSelectedUser] = useState<{ userId: string; username: string } | null>(null)
  const [accountResults, setAccountResults] = useState<UserSearchResult[]>([])
  const [artistResults, setArtistResults] = useState<ArtistSearchResult[]>([])
  const [accountSearchError, setAccountSearchError] = useState('')
  const [accountResultsOpen, setAccountResultsOpen] = useState(false)
  const accountSearchSeq = useRef(0)
  const [searchCache] = useState(() => new SearchCache())
  const lastSearchRef = useRef<{ query: string; response: UnifiedSearchResponse } | null>(null)

  // The account list hangs off the fixed search bar, so page scrolling would
  // leave it floating over unrelated content. Close it, but ignore scrolling of
  // the list itself.
  useEffect(() => {
    if (!accountResultsOpen) return
    const closeOnScroll = (event: Event) => {
      const target = event.target
      if (target instanceof Element && target.closest('.search-shell')) return
      setAccountResultsOpen(false)
    }
    window.addEventListener('scroll', closeOnScroll, true)
    return () => window.removeEventListener('scroll', closeOnScroll, true)
  }, [accountResultsOpen])

  // The releases popover behaves like a menu: a click outside or Escape closes it.
  useEffect(() => {
    if (!releasesOpen) return
    const closeOnPointer = (event: MouseEvent) => {
      if (!releasesRef.current?.contains(event.target as Node)) setReleasesOpen(false)
    }
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setReleasesOpen(false)
    }
    // Scrolling moves the bell away, so the popover would float over other rows.
    const closeOnScroll = (event: Event) => {
      const target = event.target
      if (target instanceof Node && releasesRef.current?.contains(target)) return
      setReleasesOpen(false)
    }
    window.addEventListener('mousedown', closeOnPointer)
    window.addEventListener('keydown', closeOnEscape)
    window.addEventListener('scroll', closeOnScroll, true)
    return () => {
      window.removeEventListener('mousedown', closeOnPointer)
      window.removeEventListener('keydown', closeOnEscape)
      window.removeEventListener('scroll', closeOnScroll, true)
    }
  }, [releasesOpen])
  const [newPlaylistName, setNewPlaylistName] = useState('')
  const [showPlaylistForm, setShowPlaylistForm] = useState(false)
  const [showImportDialog, setShowImportDialog] = useState(false)
  const [sortField, setSortField] = useState<SongSortField>('title')
  const [sortDirection, setSortDirection] = useState<'asc' | 'desc'>('asc')
  const [importFiles, setImportFiles] = useState<File[]>([])
  const [importingSongs, setImportingSongs] = useState(false)
  const [importDragActive, setImportDragActive] = useState(false)
  const [importError, setImportError] = useState('')
  const [editingSong, setEditingSong] = useState<Song | null>(null)
  const [pendingSongDeletion, setPendingSongDeletion] = useState<Song | null>(null)
  const [deletingSong, setDeletingSong] = useState(false)
  const [showAddSongDialog, setShowAddSongDialog] = useState(false)
  const [addSongQuery, setAddSongQuery] = useState('')
  const [selectedAddSongIds, setSelectedAddSongIds] = useState<Set<string>>(() => new Set())
  const [addSongLimit, setAddSongLimit] = useState(40)
  const [addingSelectedSongs, setAddingSelectedSongs] = useState(false)
  const [playerNotice, setPlayerNotice] = useState('')
  const [showNowPlaying, setShowNowPlaying] = useState(false)
  // Bumped when either chat surface sends, so the full view and the quick-chat
  // sheet reload each other immediately instead of waiting for the poll.
  const [messageRevision, setMessageRevision] = useState(0)
  const [showParty, setShowParty] = useState(false)
  // Host seeks are not React state changes in the player, so bump this to
  // publish the new position immediately instead of waiting for the heartbeat.
  const [partySeekRevision, setPartySeekRevision] = useState(0)
  const [albumDialog, setAlbumDialog] = useState<AlbumView | null>(null)
  const [smartEditor, setSmartEditor] = useState<{ summary: SmartPlaylistSummary | null } | null>(null)
  const [smartPlaylistsHidden, setSmartPlaylistsHidden] = useState(readSmartPlaylistsHidden)
  const [artistDialog, setArtistDialog] = useState<string | null>(null)
  // The song/artist/album/playlist the Share dialog is sending.
  const [shareTarget, setShareTarget] = useState<ShareTarget | null>(null)
  const [similarSeed, setSimilarSeed] = useState<Song | null>(null)
  const mainScrollRef = useRef<HTMLElement>(null)
  const loadMoreRef = useRef<HTMLButtonElement>(null)
  const [animatingLikeId, setAnimatingLikeId] = useState<string | null>(null)
  const [coverUploading, setCoverUploading] = useState(false)
  const [collectionCovers, setCollectionCovers] = useState<
    Record<CollectionCoverScope, CollectionCoverInfo>
  >({
    library: { hasCover: false, updatedAt: 0 },
    liked: { hasCover: false, updatedAt: 0 },
  })
  const [collectionCoverVersion, setCollectionCoverVersion] = useState(0)
  const [isPlaying, setIsPlaying] = useState(false)
  const [showMembers, setShowMembers] = useState(false)
  const [memberName, setMemberName] = useState('')
  const [membersBusy, setMembersBusy] = useState(false)
  const [membersError, setMembersError] = useState('')
  const [membersNotice, setMembersNotice] = useState('')
  const [songMenu, setSongMenu] = useState<{ song: Song; x: number; y: number } | null>(null)
  const [metadataJob, setMetadataJob] = useState<GenreLookupStatus | null>(null)
  const [metadataNotice, setMetadataNotice] = useState<string | null>(null)
  const [analysisJob, setAnalysisJob] = useState<AudioAnalysisStatus | null>(null)
  const [serverUpdating, setServerUpdating] = useState(false)
  const [showMetadataMatches, setShowMetadataMatches] = useState(false)
  const metadataBaselineRef = useRef(false)
  const metadataFinishedRef = useRef<string | null>(null)
  // A running lookup the admin hid. Its completion still shows, so the notice is
  // not lost; the status stays around so imports remain blocked.
  const [metadataHidden, setMetadataHidden] = useState(false)
  // One timer at a time: a second finger (or a scroll) cancels the pending press.
  const longPressRef = useRef<{ timer: number; x: number; y: number } | null>(null)
  // The timeline writes straight to the DOM on every timeupdate: keeping it in
  // state re-rendered the whole library several times per second.
  const seekSliderRef = useRef<HTMLInputElement>(null)
  const timeLabelRef = useRef<HTMLSpanElement>(null)
  const mediaPositionRef = useRef(0)
  const [discordCover, setDiscordCover] = useState<{ songId: string; url: string | null } | null>(null)
  const discordCoverUrlCacheRef = useRef(new Map<string, string | null>())
  const [duration, setDuration] = useState(0)
  const [volume, setVolume] = useState(readVolume)
  const volumeBeforeMute = useRef(1)
  const changeVolumeRef = useRef<(direction: 1 | -1) => void>(() => {})

  function changeVolume(direction: 1 | -1) {
    setVolume((current) => {
      const step = 2
      const currentPercent = Math.round(current * 100)
      if (direction > 0) {
        const basePercent = current === 0
          ? Math.min(Math.round((volumeBeforeMute.current || 0) * 100), 95)
          : currentPercent
        const next = Math.min(100, basePercent + step) / 100
        if (next > 0) volumeBeforeMute.current = next
        return next
      }
      const next = Math.max(0, currentPercent - step) / 100
      if (current > 0 && next === 0) volumeBeforeMute.current = current
      return next
    })
  }
  changeVolumeRef.current = changeVolume
  const [devices, setDevices] = useState<DevicesResponse | null>(null)
  const [devicesOpen, setDevicesOpen] = useState(false)
  const isPlayingRef = useRef(isPlaying)
  // While a listening party is active, another device of the same account must
  // not pause this one: the party is what keeps the two in sync.
  const partyActiveRef = useRef(false)
  const songsRef = useRef(songs)
  const searchSourceRef = useRef<Song[]>(songs)
  const currentSongRef = useRef(currentSong)
  // Paged libraries do not load every song into `songs`. Party snapshots name
  // songs by id, so resolved rows live here and are fetched on demand.
  const songCacheRef = useRef(new Map<string, Song>())
  useEffect(() => {
    songCacheRef.current.clear()
  }, [tokens.userId])
  const pendingSeekRef = useRef<{ position: number; at: number; playing: boolean } | null>(null)
  // A late WebKit/OS resume can arrive seconds after the wake, once the audio
  // device or the Bluetooth route is back. Until this timestamp, an unsolicited
  // play() is paused again; every deliberate play clears the guard first.
  const playGuardUntilRef = useRef(0)
  const playGuardTimersRef = useRef<number[]>([])
  // The OS can bring an old media element back much later than the short guard
  // window. This stays set from sleep/wake until the listener plays explicitly,
  // so opening the lid never starts music by itself.
  const autoResumeBlockedRef = useRef(false)
  const playGuardIntervalRef = useRef<number | null>(null)
  // Counts listener-initiated plays so a late wake/visibility event cannot pause
  // a track that was already started after the sleep/lid-open.
  const explicitPlayEpochRef = useRef(0)
  const lastExplicitPlayAtRef = useRef(0)
  const sleepEpochRef = useRef(0)
  const sleepEventSeenRef = useRef(false)
  const screenSleepSeenRef = useRef(false)
  const screenSleepPausedRef = useRef(false)
  const lastSystemWakeAtRef = useRef(0)
  // Removing <audio src> at sleep/wake keeps WebKit/Bluetooth from resuming
  // the stream from native code; the position is restored on the next Play.
  const detachedPositionRef = useRef<number | null>(null)
  const syncNativePausedRef = useRef<() => void>(() => {})
  const syncNativePlaybackRef = useRef<() => void>(() => {})
  const hiddenEpochRef = useRef(0)
  // After sleep, the WebView can keep an <audio> element whose stream/ticket or
  // audio pipeline is dead: play() then runs silently until the source is
  // reloaded. The next explicit play refreshes the ticket and reloads the deck.
  const playbackUrlRef = useRef(playbackUrl)
  const audioNeedsRecoveryRef = useRef(false)
  const audioRecoveryRef = useRef<Promise<void> | null>(null)
  // The song whose stream already failed once; a second failure shows the
  // notice instead of re-fetching a ticket in a loop.
  const audioRecoveryAttemptRef = useRef<string | null>(null)
  const hiddenAtRef = useRef<number | null>(null)
  const audioPausedOnHideRef = useRef(false)
  const resumePlaybackRef = useRef<() => void>(() => {})
  // A guest that skipped locally keeps the new track until the host confirms it;
  // until then the published state still names the song that was skipped.
  const optimisticSkipRef = useRef<{ fromId: string; at: number } | null>(null)
  const playSongRef = useRef(onPlaySong)
  const isAdmin = tokens.role === 'admin'
  const metadataRunning = metadataJob?.running === true
  // A second import would queue another metadata run over the same songs, so
  // imports wait until the current lookup is done.
  const importsBlocked = metadataRunning
  const metadataMatches = metadataJob?.matches ?? []
  // Files loose in the library root must not name the root folder next to the
  // artist; only the server knows where Music:Root points, so it is asked once.
  const [libraryRoot, setLibraryRoot] = useState('')
  useEffect(() => {
    let active = true
    void withAccessToken((token) => getLibraryRoot(token))
      .then((root) => {
        if (active) setLibraryRoot(root.path)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [withAccessToken])
  // Imported playlists used to become a folder named after the playlist; the
  // byline must not repeat that name next to the artist.
  const playlistFolderNames = useMemo(
    () => new Set(playlists.map((playlist) => playlist.name.toLocaleLowerCase())),
    [playlists],
  )

  // The ActivityCenter can stop an analysis whose card is off screen, or whose
  // status requests keep failing, so a wedged run never blocks the next one.
  async function cancelAnalysis() {
    try {
      const next = await withAccessToken((token) => cancelAudioAnalysis(token))
      setAnalysisJob(next)
    } catch {
      // The next poll will pick up the real state.
    }
  }

  // The metadata job runs on the server, so the card may be off screen while it
  // works. The shell keeps the last status for the banner and reacts once when a
  // run finishes: new album art makes the covers on disk stale, and Home's
  // shelves were built before the genres and albums were filled in.
  const handleMetadataStatus = useCallback((status: GenreLookupStatus | null) => {
    if (!status) return
    if (!status.running) {
      // The banner comes back for the completion notice, even if the progress
      // banner had been hidden while the lookup ran.
      setMetadataHidden(false)
    }
    setMetadataJob((current) =>
      current
        && current.running === status.running
        && current.processed === status.processed
        && current.total === status.total
        && current.message === status.message
        && current.finishedAt === status.finishedAt
        ? current
        : status)

    const finishedAt = status.finishedAt
    if (!metadataBaselineRef.current) {
      // Whatever had already finished when the app loaded is old news.
      metadataBaselineRef.current = true
      metadataFinishedRef.current = finishedAt
      return
    }

    if (status.running || !finishedAt || finishedAt === metadataFinishedRef.current) return
    metadataFinishedRef.current = finishedAt
    invalidateCovers()
    onLibraryChanged()
    setMetadataNotice(status.message ?? 'Every song already has a genre, an album and a clean title.')
  }, [onLibraryChanged])

  // Without the card in view nothing polls the jobs, so admins get a status
  // check every twenty seconds (two while one runs) to follow them to the end.
  useEffect(() => {
    if (!isAdmin) return
    let active = true
    let timer: number | undefined
    const tick = async () => {
      let delay = 20_000
      try {
        // A failing genre lookup must not hide a running audio analysis (or the
        // other way around): read both and keep whichever answered.
        const [genreRead, analysisRead] = await Promise.allSettled([
          withAccessToken((token) => getGenreLookup(token)),
          withAccessToken((token) => getAudioAnalysis(token)),
        ])
        if (!active) return
        const analysis = analysisRead.status === 'fulfilled' ? analysisRead.value : null
        const status = genreRead.status === 'fulfilled' ? genreRead.value : null
        if (analysisRead.status === 'fulfilled') setAnalysisJob(analysis)
        if (genreRead.status === 'fulfilled') handleMetadataStatus(status)
        delay = analysis?.running || status?.running ? 2_000 : 20_000
      } catch {
        // A failed poll must not disturb playback; try again next time.
      }
      if (active) timer = window.setTimeout(() => void tick(), delay)
    }
    void tick()
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [handleMetadataStatus, isAdmin, withAccessToken])

  // Regular listeners cannot read the admin status endpoints, but the upload
  // button is refused while metadata is being filled in, so they poll the
  // read-only status instead of uploading a file only to get a 409.
  useEffect(() => {
    if (isAdmin) return
    let active = true
    let timer: number | undefined
    const tick = async () => {
      let delay = 30_000
      try {
        const status = await withAccessToken((token) => getLibraryStatus(token))
        if (!active) return
        if (status.genres !== undefined) handleMetadataStatus(status.genres)
        delay = status.genres?.running ? 2_000 : 30_000
      } catch {
        // A failed poll must not disturb playback; try again next time.
      }
      if (active) timer = window.setTimeout(() => void tick(), delay)
    }
    void tick()
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [handleMetadataStatus, isAdmin, withAccessToken])

  // The server update restarts the API, so the card can go away with the panel.
  // Follow the cheap local state here and keep the pill up to date either way.
  useEffect(() => {
    if (!isAdmin) return
    let active = true
    let timer: number | undefined
    const tick = async () => {
      try {
        const state = await withAccessToken((token) => getServerUpdateState(token))
        if (!active) return
        if (!state?.updateRunning) {
          setServerUpdating(false)
          return
        }
      } catch {
        // The API goes away while the installer rebuilds and restarts it.
      }
      if (active) timer = window.setTimeout(() => void tick(), 2_000)
    }
    if (serverUpdating) {
      timer = window.setTimeout(() => void tick(), 2_000)
    } else {
      // Catch an update that was already running when this page opened.
      void withAccessToken((token) => getServerUpdateState(token))
        .then((state) => { if (active) setServerUpdating(state?.updateRunning === true) })
        .catch(() => undefined)
    }
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [isAdmin, serverUpdating, withAccessToken])

  useEffect(() => {
    if (!metadataNotice) return
    const timer = window.setTimeout(() => setMetadataNotice(null), 12_000)
    return () => window.clearTimeout(timer)
  }, [metadataNotice])
  const [desktopUpdate, setDesktopUpdate] = useState<DesktopUpdatePhase>({ phase: 'idle' })
  // Two decks: the active one owns the current track and every existing
  // transport handler keeps talking to it through audioRef. Crossfade loads the
  // next track into the idle deck and overlaps the two during the last seconds.
  const deckARef = useRef<HTMLAudioElement>(null)
  const deckBRef = useRef<HTMLAudioElement>(null)
  const radioRef = useRef<HTMLAudioElement>(null)
  const activeDeckRef = useRef<'a' | 'b'>('a')
  const audioRef = useRef<HTMLAudioElement>(null)
  // Kept in a ref so the transport helpers and event handlers always know
  // whether the live radio element or one of the song decks is active.
  const isRadioRef = useRef(isRadio)
  useEffect(() => {
    isRadioRef.current = isRadio
  }, [isRadio])
  // Loudness normalisation and crossfade both drive the decks' volumes; the
  // target is computed from the user's volume and the analysed gain.
  const targetVolumeRef = useRef(1)
  const partyMutedRef = useRef(false)
  const volumeRef = useRef(1)
  const normalizeLoudnessRef = useRef(true)
  const playbackGainDbRef = useRef<number | null>(null)
  const deckLoadedUrlRef = useRef<{ a: string; b: string }>({ a: '', b: '' })
  const volumeFadeRef = useRef<VolumeFade | null>(null)
  const preparedCrossfadeRef = useRef<PreparedCrossfadeTrack | null>(null)
  const promotedCrossfadeRef = useRef<{ url: string; songId: string } | null>(null)
  const crossfadePendingRef = useRef<{
    incoming: HTMLAudioElement
    incomingKey: 'a' | 'b'
    outgoing: HTMLAudioElement
    prepared: PreparedCrossfadeTrack
  } | null>(null)
  const retiringDeckRef = useRef<HTMLAudioElement | null>(null)
  const crossfadeTriggeredRevisionRef = useRef(-1)
  const crossfadeTimerRef = useRef<number | null>(null)
  // Seeking inside the crossfade window must not start and cancel the next
  // track on every slider step; wait until the drag settles.
  const crossfadeSeekGuardUntilRef = useRef(0)
  const playbackRevisionRef = useRef(0)
  const queueRef = useRef<Song[]>([])
  const queueIndexRef = useRef(-1)
  const crossfadeEnabledRef = useRef(false)
  const prepareCrossfadeNextRef = useRef<() => Promise<PreparedCrossfadeTrack | null>>(
    () => Promise.resolve(null),
  )
  const activateCrossfadeRef = useRef<(prepared: PreparedCrossfadeTrack) => boolean>(() => false)
  // Which song the audio element currently holds, so a freshly started track
  // cannot publish the previous track's position to a party.
  const audioSongRef = useRef<string | null>(null)
  const partyPauseAfterLoadRef = useRef(false)
  const importInputRef = useRef<HTMLInputElement>(null)
  const coverInputRef = useRef<HTMLInputElement>(null)
  const collectionCoverInputRef = useRef<HTMLInputElement>(null)
  const deferredQuery = useDeferredValue(query)
  const deferredAddSongQuery = useDeferredValue(addSongQuery)

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const query = window.matchMedia(sidebarRailQuery)
    const update = () => setNarrowWindow(query.matches)
    update()
    query.addEventListener('change', update)
    return () => query.removeEventListener('change', update)
  }, [])

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const query = window.matchMedia('(max-width: 900px)')
    const update = () => setPhoneWindow(query.matches)
    update()
    query.addEventListener('change', update)
    return () => query.removeEventListener('change', update)
  }, [])

  // The custom collection covers are optional, so the hero needs to know which
  // ones exist before it can offer a remove button.
  useEffect(() => {
    let active = true
    void withAccessToken((accessToken) => getCollectionCoverState(accessToken))
      .then((state) => {
        if (!active) return
        setCollectionCovers({
          library: {
            hasCover: state.library,
            updatedAt: coverUpdatedAt(state.libraryUpdatedAt),
          },
          liked: {
            hasCover: state.liked,
            updatedAt: coverUpdatedAt(state.likedUpdatedAt),
          },
        })
      })
      .catch(() => {
        // Offline or an older server: the themed tiles stay in place.
      })
    return () => {
      active = false
    }
  }, [tokens.userId, withAccessToken])

  // Runs before paint so a narrow window never flashes the wide sidebar first.
  useLayoutEffect(() => {
    document.documentElement.dataset.sidebar = sidebarRail ? 'rail' : 'full'
  }, [sidebarRail])

  useEffect(() => {
    try {
      localStorage.setItem(activityKey, String(showActivity))
    } catch {
      // Storage can be unavailable; the choice then lasts until reload.
    }
  }, [showActivity])

  useEffect(() => {
    try {
      localStorage.setItem(smartPlaylistsHiddenKey, String(smartPlaylistsHidden))
    } catch {
      // Storage can be unavailable; the choice then lasts until reload.
    }
  }, [smartPlaylistsHidden])

  // Remember the volume between restarts, but never come back silent: while the
  // player is muted what is stored is the level it was muted at.
  useEffect(() => {
    if (volume > 0) volumeBeforeMute.current = volume
    const stored = volume > 0 ? volume : volumeBeforeMute.current
    try {
      localStorage.setItem(volumeKey, String(stored))
    } catch {
      // Storage can be unavailable; the level then lasts until reload.
    }
  }, [volume])

  // Ask the desktop shell once whether there is a newer client build.
  useEffect(() => {
    if (!desktopShell) return
    let active = true
    void checkDesktopUpdate().then((status) => {
      if (!active) return
      setDesktopUpdate(updatePhaseFrom(status))
    })
    return () => {
      active = false
    }
  }, [])

  // Tell the server this user is online, which client they are on and what they
  // are playing. The client id keeps an idle window from overwriting the song
  // of a device that is actually playing; the server publishes the result to
  // other users in 30 second windows so the list does not flicker. The answer
  // says when another of this account's devices took playback over.
  useEffect(() => {
    let active = true

    const send = () => {
      if (!active) return
      void withAccessToken((accessToken) =>
        sendPresence(
          accessToken,
          isRadio ? null : currentSong?.id ?? null,
          isPlaying,
          getClientId(),
          isRadio ? currentSong?.title ?? null : null,
          isRadio ? currentSong?.artist ?? null : null,
          getDeviceName(),
          true,
        ))
        .then((ack) => {
          if (ack?.shouldPause && isPlayingRef.current && !partyActiveRef.current) {
            audioRef.current?.pause()
            setPlayerNotice('Paused — playback moved to another device.')
          }
        })
        .catch(() => undefined)
    }
    const sendWhenVisible = () => {
      if (document.visibilityState === 'visible') send()
    }

    send()
    const interval = window.setInterval(send, 20000)
    window.addEventListener('focus', send)
    document.addEventListener('visibilitychange', sendWhenVisible)
    return () => {
      active = false
      window.clearInterval(interval)
      window.removeEventListener('focus', send)
      document.removeEventListener('visibilitychange', sendWhenVisible)
    }
  }, [tokens, currentSong?.id, currentSong?.title, currentSong?.artist, isPlaying, isRadio, withAccessToken])

  // Keep the polling loop below reading fresh values without restarting its timer
  // on every render.
  useEffect(() => {
    isPlayingRef.current = isPlaying
    songsRef.current = songs
    searchSourceRef.current = songs.length > 0
      ? songs
      : [
        ...likedSongs,
        ...pagedSongs,
        ...pagedAddSongs,
        ...pagedArtistSongs,
        ...playbackQueue,
        ...(currentSong ? [currentSong] : []),
        ...Array.from(songCacheRef.current.values()),
      ]
    playSongRef.current = onPlaySong
  })

  // Poll the account's devices: pause when another one took playback over, and
  // apply a transfer that another device sent to this one.
  useEffect(() => {
    if (!tokens) return
    let active = true
    let timer: number | undefined
    const clientId = getClientId()

    const applyCommand = async (command: DeviceCommand) => {
      if (command.type === 'pause') {
        audioRef.current?.pause()
        return
      }

      if (command.songId) {
        const song = findKnownSong(command.songId) ?? await loadPartySong(command.songId)
        if (!song || !active) return
        pendingSeekRef.current = { position: command.positionSeconds ?? 0, at: Date.now(), playing: false }
        void playSongRef.current(song, [song], 'Another device', 0)
        return
      }

      if (audioRef.current?.src) {
        resumePlaybackRef.current()
      }
    }

    const tick = async () => {
      try {
        const result = await withAccessToken((accessToken) => getDevices(accessToken, clientId))
        if (!active) return
        setDevices(result)
        if (result.command) {
          void applyCommand(result.command)
        }
        if (result.shouldPause && isPlayingRef.current && !partyActiveRef.current) {
          audioRef.current?.pause()
          const other = result.devices.find((device) => device.clientId === result.activeClientId)
          setPlayerNotice(`Paused — playback is on ${other?.name ?? 'another device'}.`)
        }
      } catch {
        // The server may be restarting; the next tick tries again.
      }
      if (active) timer = window.setTimeout(() => void tick(), 5000)
    }

    void tick()
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [tokens, withAccessToken])

  async function selectDevice(device: DeviceInfo) {
    setDevicesOpen(false)
    if (device.clientId === getClientId()) return
    try {
      await withAccessToken((accessToken) => transferPlayback(accessToken, {
        targetClientId: device.clientId,
        songId: isRadio ? null : currentSong?.id ?? null,
        positionSeconds: isRadio ? null : audioRef.current?.currentTime ?? null,
        isPlaying: true,
      }))
      const audio = audioRef.current
      if (audio && !audio.paused) audio.pause()
      setDevices((current) => current
        ? { ...current, activeClientId: device.clientId }
        : current)
      setPlayerNotice(`Playing on ${device.name ?? 'another device'}.`)
    } catch (error) {
      setPlayerNotice(error instanceof Error
        ? error.message
        : 'Could not move playback to that device.')
    }
  }

  const activePlaylist = playlists.find((playlist) => playlist.id === activeCollection)
  const smartId = isSmartCollection(activeCollection)
    ? activeCollection.slice(smartCollectionPrefix.length)
    : null
  const activeSmart = smartId && selectedSmart?.id === smartId ? selectedSmart : null
  const smartSummary = smartId ? smartPlaylists.find((item) => item.id === smartId) : undefined
  const smartName = activeSmart?.name ?? smartSummary?.name ?? 'Smart playlist'
  const playbackSettings = usePlaybackSettings()[0]
  const {
    equalizer: equalizerSettings,
    headphone: headphoneSettings,
    profile: headphoneProfile,
  } = useEqualizerProfile()
  // A selected headphone correction profile replaces the graphic curve while
  // its toggle is on; switching it off returns to the user's own curve.
  const effectiveEqualizerSettings = useMemo<EqualizerSettings>(() => {
    if (headphoneSettings.enabled && headphoneProfile) {
      return {
        enabled: true,
        preset: 'custom',
        gains: [...headphoneProfile.gains],
        preampDb: headphoneProfile.preampDb,
      }
    }
    return equalizerSettings
  }, [equalizerSettings, headphoneProfile, headphoneSettings.enabled])
  // Desktop only: routes the two decks through the Web Audio equalizer when enabled.
  const { resume: resumeEqualizer } = useDesktopEqualizer(
    deckARef,
    deckBRef,
    effectiveEqualizerSettings,
    desktopShell,
  )
  // Keeps the desktop shell's native global shortcuts in sync with the saved bindings.
  useKeybindSettings({ resumeOnMount: true })
  const gainFactor = playbackSettings.normalizeLoudness
    && typeof playbackGainDb === 'number'
    && playbackGainDb !== 0
    ? Math.min(1, Math.max(0, 10 ** (playbackGainDb / 20)))
    : 1
  const targetVolume = Math.min(1, Math.max(0, volume * gainFactor))
  targetVolumeRef.current = targetVolume
  volumeRef.current = volume
  normalizeLoudnessRef.current = playbackSettings.normalizeLoudness
  playbackGainDbRef.current = playbackGainDb
  playbackRevisionRef.current = playbackRevision
  playbackUrlRef.current = playbackUrl
  queueRef.current = playbackQueue
  queueIndexRef.current = playbackQueueIndex
  const crossfadeSecondsRef = useRef(playbackSettings.crossfadeSeconds)
  crossfadeSecondsRef.current = playbackSettings.crossfadeSeconds
  const radioDjEnabledRef = useRef(playbackSettings.radioDjEnabled)
  radioDjEnabledRef.current = playbackSettings.radioDjEnabled
  const radioDjEverySongsRef = useRef(playbackSettings.radioDjEverySongs)
  radioDjEverySongsRef.current = playbackSettings.radioDjEverySongs
  const songsSinceDjRef = useRef(0)
  const manualSkipStreakRef = useRef(0)
  const lastManualSkipAtRef = useRef(0)
  const previousDjSongIdRef = useRef<string | null>(null)
  const transitionHandledSongIdRef = useRef<string | null>(null)
  const djEligibleTransitionRef = useRef<string | null>(null)
  const djPrefetchKeyRef = useRef('')
  const djPrefetchRetryKeyRef = useRef('')
  const djPrefetchRetryAtRef = useRef(0)
  const preparedDjRef = useRef<{
    forSongId: string
    script: string
    voiceLabel: string
    blobUrl: string
    clipId: string | null
  } | null>(null)
  const activeDjRef = useRef<ActiveDjPlayback | null>(null)
  const activeDjSongIdRef = useRef<string | null>(null)
  const djDuckingRef = useRef(false)
  // Host: the clip currently spoken, published in the party snapshot so
  // guests can play the same voice. Guest: the clip id already handled plus
  // the peer's latest state and the downloaded blob URL to clean up.
  const partyRadioDjRef = useRef<{
    clipId: string
    script: string
    voiceLabel: string
    startedAt: number
  } | null>(null)
  const guestRadioDjFollowRef = useRef<{
    clipId: string
    script: string
    voiceLabel: string
    positionSeconds: number
    receivedAt: number
  } | null>(null)
  const guestRadioDjKeyRef = useRef<string | null>(null)
  const guestRadioDjBlobUrlRef = useRef<string | null>(null)
  const [djBanner, setDjBanner] = useState<{ voiceLabel: string; script: string } | null>(null)

  const deckForKey = (key: 'a' | 'b') => (key === 'a' ? deckARef.current : deckBRef.current)
  // Internet radio uses a dedicated element that never enters the Web Audio
  // graph, because third-party streams usually cannot be fetched with CORS.
  const activeDeck = () => (
    isRadioRef.current ? radioRef.current : deckForKey(activeDeckRef.current)
  )
  const inactiveDeckKey = (): 'a' | 'b' => (activeDeckRef.current === 'a' ? 'b' : 'a')
  const targetVolumeForGain = useCallback((gainDb: number | null) => {
    if (partyMutedRef.current) return 0
    const factor = normalizeLoudnessRef.current
      && typeof gainDb === 'number'
      && gainDb !== 0
      ? Math.min(1, Math.max(0, 10 ** (gainDb / 20)))
      : 1
    return Math.min(1, Math.max(0, volumeRef.current * factor))
  }, [])

  const clampVolume = (value: number) => Math.min(1, Math.max(0, value))

  const recoverActivePlayback = useCallback(async () => {
    if (audioRecoveryRef.current) return audioRecoveryRef.current
    const audio = audioRef.current
    const url = playbackUrlRef.current
    if (!audio || !url) return
    const song = currentSongRef.current
    const wasRadio = isRadioRef.current
    const detachedPosition = detachedPositionRef.current
    detachedPositionRef.current = null
    const position = detachedPosition !== null
      ? Math.max(0, detachedPosition)
      : Number.isFinite(audio.currentTime) ? Math.max(0, audio.currentTime) : 0
    const run = (async () => {
      let nextUrl = url
      if (!wasRadio && song && !url.startsWith('blob:') && !url.startsWith('data:')) {
        try {
          const ticket = await withAccessToken((token) => getPlaybackTicket(token, song.id))
          nextUrl = playbackUrlFor(ticket)
        } catch {
          // The existing source may still be buffered; reloading it can revive
          // a WebView audio pipeline even when the server is unreachable.
        }
      }
      if (audioRef.current !== audio) return
      playbackUrlRef.current = nextUrl
      if (!wasRadio) {
        const key = activeDeckRef.current
        deckLoadedUrlRef.current[key] = nextUrl
        if (position > 0) {
          pendingSeekRef.current = { position, at: Date.now(), playing: true }
        }
      }
      resumeEqualizer()
      audio.src = nextUrl
      audio.load()
      if (!volumeFadeRef.current) {
        audio.volume = djDuckingRef.current
          ? Math.min(1, Math.max(0, targetVolumeRef.current * RADIO_DJ_DUCK_RATIO))
          : targetVolumeRef.current
      }
      playGuardUntilRef.current = 0
      const played = await audio.play().then(() => true).catch(() => false)
      if (played) audioRecoveryAttemptRef.current = null
    })()
    audioRecoveryRef.current = run
    try {
      await run
    } finally {
      if (audioRecoveryRef.current === run) audioRecoveryRef.current = null
    }
  }, [resumeEqualizer, withAccessToken])

  const resumePlayback = useCallback(() => {
    const audio = audioRef.current
    if (!audio || !playbackUrlRef.current) return
    explicitPlayEpochRef.current += 1
    lastExplicitPlayAtRef.current = Date.now()
    autoResumeBlockedRef.current = false
    playGuardUntilRef.current = 0
    resumeEqualizer()
    if (audioNeedsRecoveryRef.current) {
      audioNeedsRecoveryRef.current = false
      void recoverActivePlayback()
      return
    }
    void audio.play().catch(() => undefined)
  }, [recoverActivePlayback, resumeEqualizer])
  resumePlaybackRef.current = resumePlayback

  const fadeStepValue = (step: VolumeFadeStep, progress: number) => {
    if (step.curve === 'cosine') {
      // Equal-power fade-out: from * cos(p * pi / 2), generalised to any target.
      return step.to + (step.from - step.to) * Math.cos(progress * Math.PI / 2)
    }
    if (step.curve === 'sine') {
      // Equal-power fade-in: from + (to - from) * sin(p * pi / 2).
      return step.from + (step.to - step.from) * Math.sin(progress * Math.PI / 2)
    }
    return step.from + (step.to - step.from) * progress
  }

  const finalizeVolumeFade = useCallback((fade: VolumeFade, applyFinal: boolean) => {
    if (fade.timer !== null) {
      window.clearInterval(fade.timer)
      fade.timer = null
    }
    if (fade.timeout !== null) {
      window.clearTimeout(fade.timeout)
      fade.timeout = null
    }
    if (volumeFadeRef.current === fade) volumeFadeRef.current = null
    if (applyFinal) {
      for (const step of fade.steps) step.audio.volume = clampVolume(step.to)
    }
    fade.onDone?.()
  }, [])

  const stopVolumeFade = useCallback((restoreActive = false) => {
    const fade = volumeFadeRef.current
    if (fade) {
      if (fade.timer !== null) window.clearInterval(fade.timer)
      if (fade.timeout !== null) window.clearTimeout(fade.timeout)
      volumeFadeRef.current = null
    }
    if (!restoreActive) return
    const active = activeDeck()
    if (active) {
      active.volume = djDuckingRef.current
        ? clampVolume(targetVolumeRef.current * RADIO_DJ_DUCK_RATIO)
        : targetVolumeRef.current
    }
  }, [])

  // Volume ramps are driven by timers, not requestAnimationFrame: a hidden tab or
  // a desktop window minimised to the tray pauses animation frames, which used to
  // leave the next track starting at volume 0. A final timeout and the focus /
  // visibility listeners below always land the target level as well.
  const startVolumeFade = useCallback((
    steps: VolumeFadeStep[],
    durationMs: number,
    onDone?: () => void,
  ) => {
    const previous = volumeFadeRef.current
    stopVolumeFade()
    const safeDuration = Math.max(0, durationMs)
    const apply = (progress: number) => {
      for (const step of steps) {
        step.audio.volume = clampVolume(fadeStepValue(step, progress))
      }
    }
    if (safeDuration <= 0) {
      apply(1)
      previous?.onDone?.()
      onDone?.()
      return
    }
    const fade: VolumeFade = {
      steps,
      startedAt: performance.now(),
      durationMs: safeDuration,
      timer: null,
      timeout: null,
      onDone,
    }
    volumeFadeRef.current = fade
    // A superseded crossfade still owns the outgoing deck's cleanup; without
    // running it the old deck could keep playing under the new one.
    previous?.onDone?.()
    const tick = () => {
      if (volumeFadeRef.current !== fade) return
      const progress = Math.min(1, (performance.now() - fade.startedAt) / fade.durationMs)
      apply(progress)
      if (progress >= 1) finalizeVolumeFade(fade, false)
    }
    fade.timer = window.setInterval(tick, 40)
    fade.timeout = window.setTimeout(() => {
      if (volumeFadeRef.current === fade) finalizeVolumeFade(fade, true)
    }, safeDuration + 60)
  }, [finalizeVolumeFade, stopVolumeFade])

  // Retarget an in-flight fade for this deck instead of cancelling it. A
  // crossfade fade also fades the outgoing deck out and stops it when done, so
  // replacing it would leave two tracks audible at once.
  const retargetActiveFade = (audio: HTMLAudioElement, target: number) => {
    const fade = volumeFadeRef.current
    if (!fade) return false
    let matched = false
    for (const step of fade.steps) {
      if (step.audio === audio && (step.incoming || step.to > 0)) {
        step.to = target
        matched = true
      }
    }
    return matched
  }

  const restoreDeckVolume = (deck: HTMLAudioElement, durationMs: number) => {
    const target = djDuckingRef.current
      ? clampVolume(targetVolumeRef.current * RADIO_DJ_DUCK_RATIO)
      : targetVolumeRef.current
    if (retargetActiveFade(deck, target)) return
    if (Math.abs(deck.volume - target) < 0.01) {
      deck.volume = target
      return
    }
    if (!deck.paused) {
      // A linear ramp brings the music back gently instead of surging up right
      // as the host finishes the last syllable.
      startVolumeFade(
        [{ audio: deck, from: deck.volume, to: target, curve: 'linear', incoming: true }],
        durationMs,
      )
    } else {
      deck.volume = target
    }
  }

  useEffect(() => {
    const settle = () => {
      const fade = volumeFadeRef.current
      if (!fade) return
      const progress = Math.min(1, (performance.now() - fade.startedAt) / fade.durationMs)
      for (const step of fade.steps) {
        step.audio.volume = clampVolume(fadeStepValue(step, progress))
      }
      if (progress >= 1) finalizeVolumeFade(fade, false)
    }
    const events = ['focus', 'pageshow'] as const
    for (const name of events) window.addEventListener(name, settle)
    document.addEventListener('visibilitychange', settle)
    return () => {
      for (const name of events) window.removeEventListener(name, settle)
      document.removeEventListener('visibilitychange', settle)
    }
  }, [finalizeVolumeFade])
  const playlistIsOffline = activePlaylist ? offline.playlistIds.has(activePlaylist.id) : false
  const playlistOfflineProgress = activePlaylist
    && offline.progress?.playlistId === activePlaylist.id
    ? offline.progress
    : null

  // Downloads are all-or-nothing and only exist for playlists.
  function togglePlaylistDownload() {
    if (!activePlaylist) return
    if (offline.playlistIds.has(activePlaylist.id)) {
      void offline.remove(activePlaylist.id)
      return
    }
    if (!selectedPlaylist || selectedPlaylist.id !== activePlaylist.id) return
    void offline.download(selectedPlaylist)
  }
  const duplicatePlaylist = duplicatePrompt
    ? playlists.find((playlist) => playlist.id === duplicatePrompt.playlistId)
    : undefined
  const showHome = activeCollection === 'home' && !showProfile
  const collectionTitle = showProfile
    ? 'Profile'
    : activeCollection === 'home'
    ? 'Home'
    : activeCollection === 'liked'
    ? 'Liked songs'
    : activeCollection === 'radio'
    ? 'Radio'
    : activeCollection === 'recap'
    ? 'Year in review'
    : smartId
    ? smartName
    : activePlaylist?.name ?? 'Your library'
  // What the player will call this collection: the playlist's own name, the
  // Liked collection, or the whole server library. This is the label shown as
  // "Playing from …", so it must never fall back to an album name.
  const collectionQueueName = (smartId ? smartName : undefined)
    ?? activePlaylist?.name
    ?? (activeCollection === 'liked' ? 'Liked songs' : 'Your library')
  // Walks every page of a filtered library query, so an artist or album sheet
  // is not cut off at the server's 200 track page limit.
  const fetchAllPages = useCallback(async (
    query: { q?: string; artist?: string; album?: string },
    isCurrent?: () => boolean,
  ): Promise<Song[] | null> => {
    const collected: Song[] = []
    let page = 1
    while (page <= 100) {
      const result = await withAccessToken((accessToken) => getSongsPage(accessToken, {
        page,
        pageSize: 200,
        sort: 'title',
        direction: 'asc',
        ...query,
      }))
      if (isCurrent && !isCurrent()) return null
      collected.push(...result.songs)
      if (!result.hasMore) break
      page = result.page + 1
    }
    return collected
  }, [withAccessToken])

  function openArtist(name: string | null | undefined) {
    // primaryArtist keeps band names whole ("Earth, Wind & Fire") and opens the
    // first collaborator otherwise ("T.I., Young Thug" -> "T.I.").
    const target = primaryArtist(name)
    if (!target) return
    setArtistDialog(target)
    if (!libraryPaged) return
    const seq = ++pagedArtistRequestSeq.current
    setPagedArtistSongs([])
    void fetchAllPages({ artist: target }, () => pagedArtistRequestSeq.current === seq)
      .then((result) => {
        if (result && pagedArtistRequestSeq.current === seq) setPagedArtistSongs(result)
      })
      .catch(() => {
        if (pagedArtistRequestSeq.current === seq) setPagedArtistSongs([])
      })
  }

  // Opens the album a library row belongs to. The album is matched by name and
  // artist (like the server groups recommendations) and ordered by file path,
  // which keeps the tracks in folder order rather than alphabetical order.
  function openAlbumFor(song: Song) {
    const albumName = song.album?.trim()
    if (!albumName) return
    const seq = ++albumRequestSeq.current
    // Albums written by different sources differ in punctuation and spacing
    // ("i am > i was" vs a folder's "i am - i was"); the view is the album, not
    // the artist, so every version of the same album is listed.
    const albumKey = (value: string) =>
      value.normalize('NFKC').toLocaleLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim()
    const key = albumKey(albumName)
    const tracks = songs
      .filter((candidate) => albumKey(candidate.album ?? '') === key)
      .slice()
      .sort((left, right) => textCollator.compare(left.filePath, right.filePath))
    const open = (albumTracks: Song[]) => {
      setAlbumDialog({
        album: albumName,
        artist: resolveAlbumArtist(albumTracks),
        cover: song,
        songs: albumTracks,
        queueName: collectionQueueName,
      })
    }
    if (tracks.length > 0) {
      open(tracks)
      return
    }
    if (!libraryPaged) return
    void fetchAllPages({ album: albumName }, () => albumRequestSeq.current === seq)
      .then((result) => {
        if (albumRequestSeq.current !== seq || result === null) return
        const found = result
          .filter((candidate) => albumKey(candidate.album ?? '') === key)
          .sort((left, right) => textCollator.compare(left.filePath, right.filePath))
        open(found.length > 0 ? found : [song])
      })
      .catch(() => {
        if (albumRequestSeq.current === seq) open([song])
      })
  }

  function cancelSongLongPress() {
    const press = longPressRef.current
    if (!press) return
    window.clearTimeout(press.timer)
    longPressRef.current = null
  }

  // The phone has no right-click: holding a row opens the same song menu after
  // a short delay, as long as the finger does not move enough to be a scroll.
  // Touch events are used directly because iOS can cancel pointer events while
  // it settles a long press, which closed the menu before it ever appeared.
  function startSongLongPress(song: Song, x: number, y: number) {
    cancelSongLongPress()
    longPressRef.current = {
      x,
      y,
      timer: window.setTimeout(() => {
        longPressRef.current = null
        setSongMenu({ song, x, y })
      }, 450),
    }
  }

  function moveSongLongPress(x: number, y: number) {
    const press = longPressRef.current
    if (press && Math.hypot(x - press.x, y - press.y) > 10) {
      cancelSongLongPress()
    }
  }

  useEffect(() => () => {
    const press = longPressRef.current
    if (press) window.clearTimeout(press.timer)
  }, [])
  const collectionSongs = smartId
    ? (activeSmart?.songs ?? emptySongs)
    : activeCollection === 'liked'
    ? likedSongs
    : activePlaylist
      ? selectedPlaylist?.id === activeCollection ? selectedPlaylist.songs : emptySongs
      : songs
  const playlistDurationSeconds = collectionSongs.reduce(
    (total, song) => total + (song.durationSeconds ?? 0),
    0,
  )
  const playlistHasUnknownDuration = collectionSongs.some(
    (song) => typeof song.durationSeconds !== 'number',
  )
  const playlistSongIds = useMemo(
    () => new Set(collectionSongs.map((song) => song.id)),
    [collectionSongs],
  )
  const libraryQueueSongs = useMemo(() => [...songs].sort(compareSongs), [songs])
  const searchRecordFor = useCallback((song: Song): SongSearchRecord =>
    buildSongSearchRecord({
      title: song.title,
      artist: song.artist,
      album: song.album,
      extra: [
        song.format,
        getFolderName(song.filePath),
        song.genre,
        song.year?.toString(),
      ],
    }), [])
  const songSearchIndex = useMemo(
    () => new Map(songs.map((song): [string, SongSearchRecord] => [
      song.id,
      searchRecordFor(song),
    ])),
    [songs, searchRecordFor],
  )
  const orderedCollectionSongs = useMemo(
    () => activeSmart ? collectionSongs : [...collectionSongs].sort(compareSongs),
    [activeSmart, collectionSongs],
  )
  const queueSongs = activePlaylist || activeSmart ? orderedCollectionSongs : libraryQueueSongs
  const playlistMembers = selectedPlaylist && activePlaylist && selectedPlaylist.id === activePlaylist.id
    ? selectedPlaylist.members ?? []
    : []
  // Older servers do not report ownership; keep the previous behaviour then.
  const playlistIsOwned = Boolean(activePlaylist && (activePlaylist.isOwner ?? true))
  const activePlaylistIsPublic = activePlaylist ? (activePlaylist.isPublic ?? true) : true
  const canEditActivePlaylist = playlistIsOwned || Boolean(activePlaylist?.isShared)
  // The library and liked collections can carry their own cover just like a
  // playlist. The library one is shared, so only an admin may change it; the
  // liked cover belongs to the listener.
  const collectionCoverScope: CollectionCoverScope | null = activePlaylist
    ? null
    : activeCollection === 'liked' || activeCollection === 'library'
      ? activeCollection
      : null
  const canEditCollectionCover = collectionCoverScope !== null
    && (collectionCoverScope === 'liked' || isAdmin)
  const heroCoverEditable = activePlaylist ? playlistIsOwned : canEditCollectionCover
  const heroHasCover = activePlaylist
    ? (activePlaylist.hasCover ?? false)
    : collectionCoverScope ? collectionCovers[collectionCoverScope].hasCover : false

  async function invitePlaylistMember(event: FormEvent) {
    event.preventDefault()
    if (!activePlaylist || !memberName.trim() || membersBusy) return
    setMembersBusy(true)
    setMembersError('')
    setMembersNotice('')
    try {
      await onInvitePlaylistMember(activePlaylist.id, memberName.trim())
      setMemberName('')
      setMembersNotice('Invited. They can now add songs to this playlist.')
    } catch (error) {
      setMembersError(error instanceof Error ? error.message : 'Could not invite that person.')
    } finally {
      setMembersBusy(false)
    }
  }

  async function removeMember(memberUserId: string) {
    if (!activePlaylist || membersBusy) return
    setMembersBusy(true)
    setMembersError('')
    setMembersNotice('')
    try {
      await onRemovePlaylistMember(activePlaylist.id, memberUserId)
    } catch (error) {
      setMembersError(error instanceof Error ? error.message : 'Could not remove that person.')
    } finally {
      setMembersBusy(false)
    }
  }
  const likedIds = useMemo(() => new Set(likedSongs.map((song) => song.id)), [likedSongs])
  // Album names already in the library, so editing a song offers what exists
  // instead of letting a slightly different spelling create a second album.
  // Albums by the song's artist come first because those are the likely picks.
  useEffect(() => {
    if (!libraryPaged || !editingSong) {
      pagedEditRequestSeq.current += 1
      setPagedEditArtistSongs([])
      return
    }
    const artist = editingSong.artist?.trim()
    if (!artist) {
      pagedEditRequestSeq.current += 1
      setPagedEditArtistSongs([])
      return
    }
    const seq = ++pagedEditRequestSeq.current
    void fetchAllPages({ artist }, () => pagedEditRequestSeq.current === seq)
      .then((result) => {
        if (pagedEditRequestSeq.current === seq) setPagedEditArtistSongs(result ?? [])
      })
      .catch(() => {
        if (pagedEditRequestSeq.current === seq) setPagedEditArtistSongs([])
      })
  }, [editingSong?.id, editingSong?.artist, fetchAllPages, libraryPaged])
  const editAlbumSuggestions = useMemo(() => {
    const artist = (editingSong?.artist ?? '').trim().toLocaleLowerCase()
    const albums = new Map<string, { name: string; byArtist: boolean }>()
    for (const song of libraryPaged ? pagedEditArtistSongs : songs) {
      const name = song.album?.trim()
      if (!name) continue
      const key = name.toLocaleLowerCase()
      const byArtist = artist.length > 0
        && (song.artist ?? '').trim().toLocaleLowerCase() === artist
      const existing = albums.get(key)
      if (existing) {
        existing.byArtist = existing.byArtist || byArtist
      } else {
        albums.set(key, { name, byArtist })
      }
    }
    return [...albums.values()]
      .sort((left, right) => (
        left.byArtist === right.byArtist
          ? naturalCollator.compare(left.name, right.name)
          : left.byArtist ? -1 : 1
      ))
      .map((entry) => entry.name)
  }, [songs, libraryPaged, pagedEditArtistSongs, editingSong?.artist])
  const pagedQueryActive = libraryPaged && (
    activeCollection === 'library' || (showHome && query.trim().length > 0)
  )
  const pagedSearching = pagedQueryActive && query.trim().length > 0

  // One request feeds both the suggestion rows and, in a paged library, the
  // song results. The debounce, LRU cache and prefix narrowing hide the round
  // trip on large libraries; stale results stay on screen while it is in flight.
  useEffect(() => {
    const scopeChanged = searchCache.syncScope(libraryVersion, offlineMode, searchRevision)
    if (scopeChanged) lastSearchRef.current = null

    const term = query.trim()
    const sequence = accountSearchSeq.current + 1
    accountSearchSeq.current = sequence
    const suggestionsWanted = term.length >= 2
    const songsWanted = pagedSearching

    if (!suggestionsWanted) {
      setAccountResults([])
      setArtistResults([])
      setAccountSearchError('')
    }
    if (!songsWanted) setPagedSearchHasMore(false)
    if (!suggestionsWanted && !songsWanted) {
      if (!term) lastSearchRef.current = null
      return
    }

    if (offlineMode) {
      setAccountResults([])
      setAccountSearchError('')
      setArtistResults(suggestionsWanted ? buildArtistSearchResults(searchSourceRef.current, term) : [])
      return
    }

    const apply = (response: UnifiedSearchResponse) => {
      if (suggestionsWanted) {
        setAccountResults(response.accounts)
        setArtistResults(response.artists)
        setAccountSearchError('')
      }
      if (songsWanted) {
        setPagedSongs(response.songs)
        setPagedHasMore(false)
        setPagedSearchHasMore(response.hasMoreSongs)
        setPagedLoading(false)
        setPagedError('')
      }
    }

    const cached = searchCache.get(term, false)
    if (cached) {
      lastSearchRef.current = { query: term, response: cached }
      apply(cached)
      return
    }

    const last = lastSearchRef.current
    if (last && isPrefixExtension(last.query, term)) {
      const narrowed = narrowSearchResponse(last.response, term)
      lastSearchRef.current = { query: term, response: narrowed }
      apply(narrowed)
    }

    if (songsWanted) {
      // Never blank the list while the request is in flight: the previous rows
      // stay until the response arrives.
      setPagedLoading(true)
      setPagedError('')
    }

    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      void withAccessToken((accessToken) => searchLibrary(accessToken, term, {
        limit: searchResultLimit,
        signal: controller.signal,
      }))
        .then((result) => {
          if (controller.signal.aborted || accountSearchSeq.current !== sequence) return
          const response = normalizeSearchResponse(result, term)
          searchCache.set(term, false, response)
          lastSearchRef.current = { query: term, response }
          apply(response)
        })
        .catch((caught: unknown) => {
          if (controller.signal.aborted || accountSearchSeq.current !== sequence) return
          if (caught instanceof Error && caught.name === 'AbortError') return
          if (suggestionsWanted) {
            setAccountResults([])
            setAccountSearchError(
              caught instanceof ApiError && caught.status === 404
                ? 'Account search needs a newer server version.'
                : caught instanceof Error
                  ? caught.message
                  : 'Could not search accounts.',
            )
            setArtistResults(buildArtistSearchResults(searchSourceRef.current, term))
          }
          if (songsWanted) {
            setPagedLoading(false)
            setPagedError(caught instanceof Error ? caught.message : 'Could not search the library.')
          }
        })
    }, SEARCH_DEBOUNCE_MS)

    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [
    libraryVersion,
    offlineMode,
    pagedSearching,
    query,
    searchCache,
    searchRevision,
    withAccessToken,
  ])

  const fetchPagedLibrary = useCallback(async (targetPage: number, replace: boolean) => {
    if (!pagedQueryActive) return
    const seq = replace ? pagedRequestSeq.current + 1 : pagedRequestSeq.current
    if (replace) pagedRequestSeq.current = seq
    setPagedLoading(true)
    setPagedError('')
    try {
      const result = await withAccessToken((accessToken) => getSongsPage(accessToken, {
        page: targetPage,
        pageSize: 60,
        sort: sortField,
        direction: sortDirection,
      }))
      if (pagedRequestSeq.current !== seq) return
      pagedPageRef.current = result.page
      setPagedTotal(result.total)
      setPagedHasMore(result.hasMore)
      setPagedSongs((current) => {
        if (replace) return result.songs
        const seen = new Set(current.map((song) => song.id))
        return [...current, ...result.songs.filter((song) => !seen.has(song.id))]
      })
    } catch (error) {
      if (pagedRequestSeq.current !== seq) return
      if (replace) setPagedSongs([])
      setPagedError(error instanceof Error ? error.message : 'Could not load the library.')
    } finally {
      if (pagedRequestSeq.current === seq) setPagedLoading(false)
    }
  }, [pagedQueryActive, sortDirection, sortField, withAccessToken])

  useEffect(() => {
    if (!pagedQueryActive) {
      pagedRequestSeq.current += 1
      setPagedLoading(false)
      setPagedSongs([])
      setPagedHasMore(false)
      setPagedSearchHasMore(false)
      setPagedError('')
      return
    }
    if (pagedSearching) {
      // The unified search request owns the list while a query is active; cancel
      // a browse page still in flight so it cannot overwrite the results.
      pagedRequestSeq.current += 1
      return
    }
    pagedPageRef.current = 1
    setPagedSongs([])
    setPagedHasMore(false)
    void fetchPagedLibrary(1, true)
  }, [
    activeCollection,
    fetchPagedLibrary,
    libraryPaged,
    libraryTotal,
    libraryVersion,
    pagedQueryActive,
    pagedSearching,
    sortDirection,
    sortField,
    tokens.userId,
  ])

  const loadMorePaged = useCallback(() => {
    if (!pagedQueryActive || pagedSearching || pagedLoading || !pagedHasMore) return
    void fetchPagedLibrary(pagedPageRef.current + 1, false)
  }, [fetchPagedLibrary, pagedHasMore, pagedLoading, pagedQueryActive, pagedSearching])

  // Deleting a song shifts every later page on the server, so refetch the pages
  // already shown instead of leaving the next page off by one.
  const reloadPagedLibraryAfterMutation = useCallback(async () => {
    if (!pagedQueryActive) return
    const seq = pagedRequestSeq.current + 1
    pagedRequestSeq.current = seq
    const pages = Math.max(1, pagedPageRef.current)
    setPagedLoading(true)
    setPagedError('')
    try {
      let collected: Song[] = []
      let total = 0
      let hasMore = false
      let lastPage = 1
      for (let target = 1; target <= pages; target += 1) {
        const result = await withAccessToken((accessToken) => getSongsPage(accessToken, {
          page: target,
          pageSize: 60,
          sort: sortField,
          direction: sortDirection,
        }))
        if (pagedRequestSeq.current !== seq) return
        const seen = new Set(collected.map((song) => song.id))
        collected = [...collected, ...result.songs.filter((song) => !seen.has(song.id))]
        total = result.total
        hasMore = result.hasMore
        lastPage = result.page
      }
      setPagedSongs(collected)
      setPagedTotal(total)
      setPagedHasMore(hasMore)
      pagedPageRef.current = lastPage
    } catch (error) {
      if (pagedRequestSeq.current !== seq) return
      setPagedError(error instanceof Error ? error.message : 'Could not load the library.')
    } finally {
      if (pagedRequestSeq.current === seq) setPagedLoading(false)
    }
  }, [pagedQueryActive, sortDirection, sortField, withAccessToken])

  const pagedAddPageSize = 100
  useEffect(() => {
    if (!libraryPaged || !showAddSongDialog) return
    const seq = ++pagedAddSeq.current
    setPagedAddLoading(true)
    setPagedAddLoadingMore(false)
    setPagedAddError('')
    void withAccessToken((accessToken) => getSongsPage(accessToken, {
      page: 1,
      pageSize: pagedAddPageSize,
      q: deferredAddSongQuery,
      sort: 'title',
      direction: 'asc',
    }))
      .then((result) => {
        if (pagedAddSeq.current !== seq) return
        setPagedAddSongs(result.songs)
        setPagedAddPage(result.page)
        setPagedAddHasMore(result.hasMore)
      })
      .catch((error) => {
        if (pagedAddSeq.current === seq) {
          setPagedAddSongs([])
          setPagedAddPage(1)
          setPagedAddHasMore(false)
          setPagedAddError(error instanceof Error ? error.message : 'Could not load the library.')
        }
      })
      .finally(() => {
        if (pagedAddSeq.current === seq) setPagedAddLoading(false)
      })
  }, [
    deferredAddSongQuery,
    libraryPaged,
    pagedAddReload,
    showAddSongDialog,
    tokens.userId,
    withAccessToken,
  ])
  const loadMorePagedAddSongs = useCallback(() => {
    if (!libraryPaged || pagedAddLoading || pagedAddLoadingMore || !pagedAddHasMore) return
    const seq = pagedAddSeq.current
    setPagedAddLoadingMore(true)
    setPagedAddError('')
    void withAccessToken((accessToken) => getSongsPage(accessToken, {
      page: pagedAddPage + 1,
      pageSize: pagedAddPageSize,
      q: deferredAddSongQuery,
      sort: 'title',
      direction: 'asc',
    }))
      .then((result) => {
        if (pagedAddSeq.current !== seq) return
        setPagedAddSongs((current) => {
          const seen = new Set(current.map((song) => song.id))
          return [...current, ...result.songs.filter((song) => !seen.has(song.id))]
        })
        setPagedAddPage(result.page)
        setPagedAddHasMore(result.hasMore)
      })
      .catch((error) => {
        if (pagedAddSeq.current === seq) {
          setPagedAddError(error instanceof Error ? error.message : 'Could not load more songs.')
        }
      })
      .finally(() => {
        if (pagedAddSeq.current === seq) setPagedAddLoadingMore(false)
      })
  }, [
    deferredAddSongQuery,
    libraryPaged,
    pagedAddHasMore,
    pagedAddLoading,
    pagedAddLoadingMore,
    pagedAddPage,
    withAccessToken,
  ])

  const filteredSongs = useMemo(() => {
    if (pagedQueryActive) return pagedSongs
    const searchQuery = prepareSearchQuery(deferredQuery)
    const compareBySort = (left: Song, right: Song) => {
      const comparison = sortField === 'title'
        ? naturalCollator.compare(left.title, right.title)
        : sortField === 'album'
          ? naturalCollator.compare(left.album ?? '', right.album ?? '')
          : Date.parse(left.indexedAt) - Date.parse(right.indexedAt)
      return (comparison || compareSongs(left, right)) * (sortDirection === 'asc' ? 1 : -1)
    }
    if (searchQuery.tokens.length === 0) {
      return [...orderedCollectionSongs].sort(compareBySort)
    }
    return orderedCollectionSongs
      .map((song) => ({
        song,
        score: scoreSongSearch(songSearchIndex.get(song.id) ?? searchRecordFor(song), searchQuery),
      }))
      .filter((item) => item.score > 0)
      .sort((left, right) => left.score !== right.score
        ? right.score - left.score
        : (right.song.externalPopularity ?? -1) - (left.song.externalPopularity ?? -1)
          || compareBySort(left.song, right.song))
      .map((item) => item.song)
  }, [
    orderedCollectionSongs,
    pagedQueryActive,
    pagedSongs,
    songSearchIndex,
    searchRecordFor,
    deferredQuery,
    sortDirection,
    sortField,
  ])
  const addSongCandidates = useMemo(() => {
    if (libraryPaged) return pagedAddSongs
    const searchQuery = prepareSearchQuery(deferredAddSongQuery)
    if (searchQuery.tokens.length === 0) return libraryQueueSongs
    return libraryQueueSongs
      .map((song) => ({
        song,
        score: scoreSongSearch(songSearchIndex.get(song.id) ?? searchRecordFor(song), searchQuery),
      }))
      .filter((item) => item.score > 0)
      .sort((left, right) => right.score - left.score
        || (right.song.externalPopularity ?? -1) - (left.song.externalPopularity ?? -1)
        || compareSongs(left.song, right.song))
      .map((item) => item.song)
  }, [
    deferredAddSongQuery,
    libraryPaged,
    libraryQueueSongs,
    pagedAddSongs,
    songSearchIndex,
    searchRecordFor,
  ])
  const visibleAddSongCandidates = addSongCandidates.slice(0, addSongLimit)
  const alreadyInPlaylistCount = addSongCandidates.reduce(
    (count, song) => count + Number(playlistSongIds.has(song.id)),
    0,
  )
  const selectableAddSongIds = useMemo(
    () => addSongCandidates
      .filter((song) => !playlistSongIds.has(song.id))
      .map((song) => song.id),
    [addSongCandidates, playlistSongIds],
  )
  const allAddSongsSelected = selectableAddSongIds.length > 0
    && selectableAddSongIds.every((id) => selectedAddSongIds.has(id))
  // Infinite scroll: the first page is rendered immediately and each load
  // appends the next one. `page` only grows; filters and sorts reset it to 1.
  const visibleCount = pagedQueryActive
    ? filteredSongs.length
    : Math.min(filteredSongs.length, page * pageSize)
  const visibleSongs = filteredSongs.slice(0, visibleCount)
  const canLoadMoreSongs = pagedQueryActive
    ? !pagedSearching && pagedHasMore
    : visibleCount < filteredSongs.length

  useEffect(() => {
    const target = loadMoreRef.current
    if (!target || !canLoadMoreSongs) return
    if (pagedQueryActive && pagedError) return

    // The desktop shell scrolls the main column while phones scroll the window.
    // Follow whichever one actually scrolls so the sentinel preloads before the
    // last row on both layouts instead of only when the page bottom is reached.
    const container = mainScrollRef.current
    const scroller = container
      && container.scrollHeight > container.clientHeight
      && getComputedStyle(container).overflowY !== 'visible'
      ? container
      : null

    let requested = false
    const loadMore = () => {
      if (requested) return
      requested = true
      if (pagedQueryActive) {
        if (!pagedLoading && pagedHasMore && !pagedError) loadMorePaged()
      } else {
        setPage((current) => current + 1)
      }
    }

    // IntersectionObserver is the fast path; the scroll listener keeps loading
    // working in webviews that do not deliver observer callbacks for a nested
    // scroll container.
    const onScroll = () => {
      const distance = scroller
        ? scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight
        : (document.scrollingElement?.scrollHeight ?? document.documentElement.scrollHeight)
          - window.scrollY - window.innerHeight
      if (distance <= 600) loadMore()
    }
    const scrollTarget: HTMLElement | Window = scroller ?? window
    scrollTarget.addEventListener('scroll', onScroll, { passive: true })

    if (typeof IntersectionObserver === 'undefined') {
      return () => scrollTarget.removeEventListener('scroll', onScroll)
    }

    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) loadMore()
      },
      { root: scroller, rootMargin: '0px 0px 600px 0px' },
    )
    observer.observe(target)
    return () => {
      scrollTarget.removeEventListener('scroll', onScroll)
      observer.disconnect()
    }
  }, [
    canLoadMoreSongs,
    filteredSongs.length,
    loadMorePaged,
    pagedError,
    pagedHasMore,
    pagedLoading,
    pagedQueryActive,
    visibleCount,
  ])

  const togglePlayback = useCallback(() => {
    const audio = audioRef.current
    if (!audio || !playbackUrl) return
    if (audio.paused || autoResumeBlockedRef.current) {
      // The listener asked for playback explicitly, so it wins over any wake guard.
      resumePlayback()
    } else {
      audio.pause()
    }
  }, [playbackUrl, resumePlayback])

  useEffect(() => {
    const radio = radioRef.current
    if (!playbackUrl) {
      if (!currentSong) {
        stopVolumeFade()
        clearCrossfadeTimer()
        preparedCrossfadeRef.current = null
        cancelPendingCrossfade()
        releaseRetiredDeck()
        if (radio) {
          if (radio.getAttribute('src')) pauseIfPlaying(radio)
          radio.removeAttribute('src')
          radio.removeAttribute('aria-label')
          radio.setAttribute('aria-hidden', 'true')
        }
        const active = activeDeck()
        if (active) {
          if (active.getAttribute('src')) pauseIfPlaying(active)
          active.removeAttribute('src')
          deckLoadedUrlRef.current[activeDeckRef.current] = ''
        }
      }
      return
    }
    audioSongRef.current = currentSong?.id ?? null
    setPlayerNotice('')
    if (seekSliderRef.current) {
      seekSliderRef.current.value = '0'
      seekSliderRef.current.style.setProperty('--fill', '0%')
    }
    if (timeLabelRef.current) timeLabelRef.current.textContent = formatTime(0)
    reportPlaybackTime(0)

    // Internet radio has its own direct element so a cross-origin stream is
    // never routed through the CORS-dependent Web Audio graph.
    if (isRadio) {
      stopVolumeFade()
      clearCrossfadeTimer()
      preparedCrossfadeRef.current = null
      cancelPendingCrossfade()
      releaseRetiredDeck()
      crossfadeTriggeredRevisionRef.current = -1
      setDuration(0)
      setIsPlaying(false)
      for (const key of ['a', 'b'] as const) {
        const deck = deckForKey(key)
        if (!deck) continue
        if (deck.getAttribute('src')) pauseIfPlaying(deck)
        deck.volume = 0
        deck.removeAttribute('src')
        deck.removeAttribute('aria-label')
        deck.setAttribute('aria-hidden', 'true')
        deckLoadedUrlRef.current[key] = ''
      }
      if (!radio) return
      radio.setAttribute('aria-label', 'Audio player')
      radio.removeAttribute('aria-hidden')
      audioRef.current = radio
      radio.volume = targetVolumeForGain(playbackGainDbRef.current)
      radio.src = playbackUrl
      if (partyPauseAfterLoadRef.current) {
        partyPauseAfterLoadRef.current = false
        pauseIfPlaying(radio)
      } else {
        explicitPlayEpochRef.current += 1
        lastExplicitPlayAtRef.current = Date.now()
        autoResumeBlockedRef.current = false
        playGuardUntilRef.current = 0
        void radio.play().catch(() => undefined)
      }
      return
    }

    if (radio) {
      if (radio.getAttribute('src')) pauseIfPlaying(radio)
      radio.removeAttribute('src')
      radio.removeAttribute('aria-label')
      radio.setAttribute('aria-hidden', 'true')
    }
    const active = activeDeck()
    if (!active) return
    const promoted = promotedCrossfadeRef.current
    if (promoted && promoted.url === playbackUrl && promoted.songId === currentSong?.id) {
      // The crossfade already loaded and started this deck; refresh only the
      // presentation state instead of reloading the track from the start.
      promotedCrossfadeRef.current = null
      setDuration(Number.isFinite(active.duration) && active.duration > 0 ? active.duration : 0)
      setIsPlaying(!active.paused)
      crossfadeTriggeredRevisionRef.current = -1
      scheduleCrossfadeCheck()
      return
    }
    promotedCrossfadeRef.current = null
    const previousKey = activeDeckRef.current
    const previous = deckForKey(previousKey)
    const nextKey = inactiveDeckKey()
    const next = deckForKey(nextKey)
    // A manual skip to the track the crossfade already prepared reuses that
    // buffered deck. It must not be reloaded with src: the element is ready, so
    // starting it is instant instead of paying the load/decode gap again.
    const prepared = preparedCrossfadeRef.current
    if (
      prepared
      && prepared.song.id === currentSong?.id
      && prepared.url === playbackUrl
      && (!prepared.url.startsWith('blob:') || isCachedAudioUrl(prepared.url))
      && next
      && retiringDeckRef.current !== next
      && deckLoadedUrlRef.current[nextKey] === prepared.url
    ) {
      stopVolumeFade()
      clearCrossfadeTimer()
      preparedCrossfadeRef.current = null
      if (crossfadePendingRef.current?.incoming === next) {
        crossfadePendingRef.current = null
      } else {
        cancelPendingCrossfade()
      }
      releaseRetiredDeck()
      crossfadeTriggeredRevisionRef.current = -1
      if (previous && previous !== next) {
        pauseIfPlaying(previous)
        previous.volume = 0
        previous.removeAttribute('src')
        deckLoadedUrlRef.current[previousKey] = ''
      }
      activeDeckRef.current = nextKey
      audioRef.current = next
      labelActiveDeck()
      next.volume = targetVolumeForGain(playbackGainDbRef.current)
      setDuration(Number.isFinite(next.duration) && next.duration > 0 ? next.duration : 0)
      setIsPlaying(true)
      setMediaSessionPlaybackState('playing')
      syncNativeMediaState(buildNativeMediaState(true, true))
      explicitPlayEpochRef.current += 1
      lastExplicitPlayAtRef.current = Date.now()
      autoResumeBlockedRef.current = false
      playGuardUntilRef.current = 0
      void next.play().catch(() => undefined)
      scheduleCrossfadeCheck()
      return
    }
    // A normal track change (first play, manual skip, party follow) cancels any
    // overlapping crossfade and loads the fresh track into the idle deck. The
    // previous deck is released while it is no longer active, so its pause event
    // cannot clobber the new track's playing state.
    stopVolumeFade()
    clearCrossfadeTimer()
    preparedCrossfadeRef.current = null
    cancelPendingCrossfade()
    releaseRetiredDeck()
    crossfadeTriggeredRevisionRef.current = -1
    setDuration(0)
    setIsPlaying(false)
    if (!next) return
    if (previous) {
      if (previous.getAttribute('src')) pauseIfPlaying(previous)
      previous.volume = 0
      previous.removeAttribute('src')
      deckLoadedUrlRef.current[previousKey] = ''
    }
    activeDeckRef.current = nextKey
    audioRef.current = next
    labelActiveDeck()
    next.volume = targetVolumeForGain(playbackGainDbRef.current)
    next.src = playbackUrl
    deckLoadedUrlRef.current[nextKey] = playbackUrl
    if (partyPauseAfterLoadRef.current) {
      // A guest joined while the host was paused: load the track, keep it still.
      partyPauseAfterLoadRef.current = false
      pauseIfPlaying(next)
    } else {
      explicitPlayEpochRef.current += 1
      lastExplicitPlayAtRef.current = Date.now()
      autoResumeBlockedRef.current = false
      playGuardUntilRef.current = 0
      void next.play().catch(() => undefined)
    }
  }, [playbackRevision, playbackUrl, currentSong?.id])

  useEffect(() => {
    if (playbackUrl) {
      audioNeedsRecoveryRef.current = false
      detachedPositionRef.current = null
    }
  }, [playbackUrl])

  useEffect(() => {
    audioRecoveryAttemptRef.current = null
  }, [currentSong?.id])

  // Keep the newest handlers reachable from the Media Session and native
  // MPRemoteCommandCenter callbacks, which are registered only once.
  const previousTrackRef = useRef(onPlayPrevious)
  const nextTrackRef = useRef(onPlayNext)
  const toggleLikeRef = useRef(onToggleLike)
  const toggleShuffleRef = useRef(onToggleShuffle)
  const currentLiked = Boolean(currentSong && !isRadio && likedIds.has(currentSong.id))
  const currentLikedRef = useRef(currentLiked)
  const shuffleEnabledRef = useRef(shuffleEnabled)

  useEffect(() => {
    previousTrackRef.current = onPlayPrevious
    nextTrackRef.current = onPlayNext
    toggleLikeRef.current = onToggleLike
    toggleShuffleRef.current = onToggleShuffle
    currentSongRef.current = currentSong
    currentLikedRef.current = currentLiked
    shuffleEnabledRef.current = shuffleEnabled
  })

  // Any member can ask for a transport change; the host applies it here so the
  // shared queue keeps a single writer and everyone follows the same state.
  function applyPartyCommand(command: PartyCommandInfo) {
    switch (command.action) {
      case 'next':
        onPlayNext()
        break
      case 'previous':
        onPlayPrevious()
        break
      case 'play':
      case 'pause': {
        const audio = audioRef.current
        if (!audio) break
        const shouldPlay = command.action === 'play'
        if (shouldPlay && audio.paused) {
          resumePlayback()
        } else if (!shouldPlay && !audio.paused) {
          audio.pause()
        }
        break
      }
      case 'seek': {
        const position = command.positionSeconds
        if (position === null || !Number.isFinite(position)) break
        seekActiveAudio(position)
        break
      }
      case 'playSong': {
        if (!command.songId) break
        const song = findKnownSong(command.songId)
        if (!song) break
        const requested = (command.queue ?? [])
          .map((id) => findKnownSong(id))
          .filter((item): item is Song => Boolean(item))
        const queue = requested.length > 0 ? requested : [song]
        let index = command.queueIndex ?? 0
        if (index < 0 || index >= queue.length || queue[index]?.id !== song.id) {
          const found = queue.findIndex((item) => item.id === song.id)
          index = found >= 0 ? found : 0
        }
        void playSongRef.current(song, queue, 'Listening party', index)
        break
      }
      case 'queueNext': {
        if (!command.songId) break
        const song = findKnownSong(command.songId)
        if (song) onPlayNextInQueue(song)
        break
      }
      case 'queueEnd': {
        if (!command.songId) break
        const song = findKnownSong(command.songId)
        if (song) onAddToQueue(song)
        break
      }
      case 'queueMove': {
        if (!command.songId || command.queueIndex === null) break
        const from = playbackQueue.findIndex((song) => song.id === command.songId)
        if (from < 0) break
        onReorderQueue(from, Math.max(0, Math.min(command.queueIndex, playbackQueue.length - 1)))
        break
      }
      default:
        break
    }
  }

  function rememberSong(song: Song | null | undefined): Song | undefined {
    if (!song) return undefined
    songCacheRef.current.set(song.id, song)
    return song
  }

  function findKnownSong(songId: string): Song | undefined {
    const cached = songCacheRef.current.get(songId)
    if (cached) return cached
    const direct = currentSong?.id === songId
      ? currentSong
      : playbackQueue.find((song) => song.id === songId)
        ?? songs.find((song) => song.id === songId)
        ?? likedSongs.find((song) => song.id === songId)
        ?? pagedSongs.find((song) => song.id === songId)
        ?? pagedAddSongs.find((song) => song.id === songId)
        ?? pagedArtistSongs.find((song) => song.id === songId)
    return rememberSong(direct)
  }

  async function loadPartySong(songId: string): Promise<Song | undefined> {
    const known = findKnownSong(songId)
    if (known) return known
    try {
      const song = await withAccessToken((token) => getSong(token, songId))
      return rememberSong(song)
    } catch {
      return undefined
    }
  }

  const partySession = useParty({
    tokens,
    withAccessToken,
    songLookup: findKnownSong,
    loadSong: loadPartySong,
    getSnapshot: () => {
      const radioDj = partyRadioDjRef.current
      return {
        songId: isRadio ? null : currentSong?.id ?? null,
        queue: isRadio ? [] : playbackQueue.map((song) => song.id),
        queueIndex: isRadio ? 0 : playbackQueueIndex,
        queueName: isRadio ? 'Radio' : playbackSource,
        positionSeconds: audioSongRef.current === currentSong?.id
          ? audioRef.current?.currentTime ?? 0
          : 0,
        isPlaying: !isRadio && isPlaying,
        radioDjActive: Boolean(radioDj),
        radioDj: radioDj
          ? {
            clipId: radioDj.clipId,
            script: radioDj.script,
            voiceLabel: radioDj.voiceLabel,
            positionSeconds: Math.max(0, (Date.now() - radioDj.startedAt) / 1000),
          }
          : null,
      }
    },
    onFollow: (follow) => {
      // Join can call follow before React renders the new party, so make the
      // following flag current before syncing the host's Radio DJ clip.
      partyFollowingRef.current = true
      partyMutedRef.current = follow.hostOnlyAudio
      if (follow.hostOnlyAudio && guestRadioDjKeyRef.current) {
        guestRadioDjKeyRef.current = null
        stopActiveDj(true)
      }
      // A guest that skipped locally already moved on; ignore the host's stale
      // state for a moment so the track does not snap back before it lands.
      const optimistic = optimisticSkipRef.current
      if (optimistic
        && follow.song.id === optimistic.fromId
        && Date.now() - optimistic.at < 4_000) {
        return
      }
      optimisticSkipRef.current = null
      guestRadioDjFollowRef.current = follow.radioDj
        ? { ...follow.radioDj, receivedAt: follow.receivedAt }
        : null
      if (!follow.radioDj && guestRadioDjKeyRef.current) {
        guestRadioDjKeyRef.current = null
        stopActiveDj(true)
      }
      const audio = audioRef.current
      if (currentSongRef.current?.id !== follow.song.id) {
        pendingSeekRef.current = {
          position: Math.max(0, follow.position),
          at: follow.receivedAt,
          playing: follow.isPlaying,
        }
        partyPauseAfterLoadRef.current = !follow.isPlaying
        void playSongRef.current(follow.song, follow.queue, follow.name, follow.index, false)
        return
      }

      if (audio) {
        // The host kept playing while this snapshot travelled, so compare its
        // position plus that elapsed time instead of the stale published second.
        const elapsed = follow.isPlaying ? (Date.now() - follow.receivedAt) / 1000 : 0
        const expected = follow.position + elapsed
        if (Number.isFinite(expected)
          && Number.isFinite(audio.currentTime)
          && Math.abs(audio.currentTime - expected) > 0.35) {
          seekActiveAudio(expected)
        }
        if (follow.isPlaying && audio.paused && !audio.ended && !autoResumeBlockedRef.current) {
          // A blocked autoplay needs no message: the play button already shows
          // that the guest is paused.
          resumePlayback()
        } else if (!follow.isPlaying && !audio.paused) {
          audio.pause()
        }
      }

      const currentIds = playbackQueue.map((song) => song.id)
      const nextIds = follow.queue.map((song) => song.id)
      if (currentIds.length !== nextIds.length
        || currentIds.some((id, index) => id !== nextIds[index])
        || playbackQueueIndex !== follow.index
        || playbackSource !== follow.name) {
        onSyncQueue(follow.queue, follow.index, follow.name)
      }
      syncPartyRadioDj()
    },
    onApplyRequest: (song, mode) => {
      if (!currentSong || playbackQueue.length === 0) return false
      if (mode === 'next') onPlayNextInQueue(song)
      else onAddToQueue(song)
      return true
    },
    onApplyCommand: applyPartyCommand,
  })

  // The host publishes a change immediately; the hook's timer fills in the
  // position while the same song keeps playing.
  const partyIsHost = partySession.isHost
  const publishParty = partySession.publish
  useEffect(() => {
    if (!partyIsHost) return
    void publishParty()
  }, [
    partyIsHost,
    publishParty,
    currentSong?.id,
    isPlaying,
    playbackQueue,
    playbackQueueIndex,
    playbackSource,
    partySeekRevision,
  ])

  // A guest's queue change is a command the host applies automatically, so it
  // never waits for approval and every listener sees the same queue.
  function changePartyQueue(song: Song, mode: PartySongMode) {
    if (partySession.party && !partySession.isHost) {
      void partySession.command({
        action: mode === 'next' ? 'queueNext' : 'queueEnd',
        songId: song.id,
      }).then((sent) => {
        if (!sent) return
        setPlayerNotice(mode === 'next'
          ? `“${song.title}” will play next in the party.`
          : `Added “${song.title}” to the party queue.`)
      })
      return
    }

    if (mode === 'next') onPlayNextInQueue(song)
    else onAddToQueue(song)
  }

  // Signing out must not leave a listening party running on the server.
  async function signOutWithPartyLeave() {
    if (partySession.party) {
      try {
        await partySession.leave()
      } catch {
        // A failed leave must not keep the account signed in.
      }
    }
    onLogout()
  }

  // Any member can change the shared transport; the host's client applies it.
  const partyFollowing = Boolean(partySession.party && !partySession.isHost)
  const partyIsActive = Boolean(partySession.party)
  const partyHostOnlyAudio = Boolean(
    partyFollowing && partySession.party?.hostOnlyAudio,
  )
  partyMutedRef.current = partyHostOnlyAudio
  targetVolumeRef.current = partyHostOnlyAudio ? 0 : targetVolume

  // A guest reorders the shared queue through a command the host applies, so
  // everyone keeps following one order; the host edits its own queue directly.
  function reorderPartyQueue(fromIndex: number, toIndex: number) {
    const song = playbackQueue[fromIndex]
    if (!song) return
    if (partyFollowing) {
      void partySession.command({ action: 'queueMove', songId: song.id, queueIndex: toIndex })
      return
    }
    onReorderQueue(fromIndex, toIndex)
  }
  const partyFollowingRef = useRef(false)
  const partyTransportRef = useRef<(input: PartyCommandInput) => void>(() => {})
  useEffect(() => {
    partyActiveRef.current = partyIsActive
    partyFollowingRef.current = partyFollowing
  }, [partyIsActive, partyFollowing])

  // When the host ends the party, or a guest leaves a host-only (silent)
  // party, do not suddenly turn the host's stream up on this device. Pause it
  // instead; the listener can resume it locally when they want.
  const hadPartyRef = useRef(false)
  const partyWasMutedRef = useRef(false)
  useEffect(() => {
    if (partySession.party) {
      hadPartyRef.current = true
      partyWasMutedRef.current = partyHostOnlyAudio
      return
    }
    if (!hadPartyRef.current) return
    hadPartyRef.current = false
    const endedByHost = partySession.notice === 'The host ended the party.'
    const leftWhileMuted = partyWasMutedRef.current
    partyWasMutedRef.current = false
    if (!endedByHost && !leftWhileMuted) return
    const audio = audioRef.current
    if (audio && !audio.paused) audio.pause()
  }, [partySession.party, partySession.notice, partyHostOnlyAudio])

  prepareCrossfadeNextRef.current = onPrepareCrossfadeNext
  activateCrossfadeRef.current = onCrossfadeActivate

  const clearCrossfadeTimer = () => {
    if (crossfadeTimerRef.current !== null) {
      window.clearTimeout(crossfadeTimerRef.current)
      crossfadeTimerRef.current = null
    }
  }

  const pauseIfPlaying = (audio: HTMLAudioElement) => {
    if (!audio.paused) audio.pause()
  }

  const labelActiveDeck = () => {
    for (const key of ['a', 'b'] as const) {
      const deck = deckForKey(key)
      if (!deck) continue
      if (key === activeDeckRef.current) {
        deck.setAttribute('aria-label', 'Audio player')
        deck.removeAttribute('aria-hidden')
        deck.removeAttribute('tabindex')
      } else {
        deck.removeAttribute('aria-label')
        deck.setAttribute('aria-hidden', 'true')
      }
    }
  }

  const releaseRetiredDeck = () => {
    const retired = retiringDeckRef.current
    if (!retired) return
    retiringDeckRef.current = null
    pauseIfPlaying(retired)
    retired.volume = 0
    retired.removeAttribute('src')
    const key = retired === deckARef.current ? 'a' : 'b'
    deckLoadedUrlRef.current[key] = ''
  }

  function stopRetiredDeck() {
    releaseRetiredDeck()
    loadPreparedCrossfadeDeckIfReady()
  }

  function cancelPendingCrossfade() {
    const pending = crossfadePendingRef.current
    if (!pending) return
    crossfadePendingRef.current = null
    pauseIfPlaying(pending.incoming)
    pending.incoming.volume = 0
    pending.incoming.removeAttribute('src')
    deckLoadedUrlRef.current[pending.incomingKey] = ''
    if (crossfadeTriggeredRevisionRef.current === playbackRevisionRef.current) {
      crossfadeTriggeredRevisionRef.current = -1
    }
  }

  function loadPreparedCrossfadeDeck(prepared: PreparedCrossfadeTrack) {
    if (!crossfadeEnabledRef.current) return
    const key = inactiveDeckKey()
    const deck = deckForKey(key)
    if (!deck) return
    if (retiringDeckRef.current === deck) return
    if (crossfadePendingRef.current?.incoming === deck) return
    if (deckLoadedUrlRef.current[key] === prepared.url) return
    deck.pause()
    deck.volume = 0
    deck.src = prepared.url
    deckLoadedUrlRef.current[key] = prepared.url
  }

  function loadPreparedCrossfadeDeckIfReady() {
    const prepared = preparedCrossfadeRef.current
    if (!prepared || !crossfadeEnabledRef.current) return
    if (retiringDeckRef.current || crossfadePendingRef.current) return
    const nextSong = queueRef.current[queueIndexRef.current + 1]
    if (!nextSong || nextSong.id !== prepared.song.id) return
    loadPreparedCrossfadeDeck(prepared)
  }

  function scheduleCrossfadeCheck() {
    clearCrossfadeTimer()
    const seconds = crossfadeSecondsRef.current
    const audio = activeDeck()
    if (!crossfadeEnabledRef.current || seconds <= 0 || !audio || audio.paused || audio.ended) return
    if (crossfadeTriggeredRevisionRef.current === playbackRevisionRef.current) return
    if (!Number.isFinite(audio.duration) || audio.duration <= 0) return
    const delay = (audio.duration - audio.currentTime - seconds) * 1000
    const guard = Math.max(0, crossfadeSeekGuardUntilRef.current - Date.now())
    crossfadeTimerRef.current = window.setTimeout(() => {
      crossfadeTimerRef.current = null
      maybeStartCrossfade()
    }, Math.max(0, delay, guard > 0 ? guard + 10 : 0))
  }

  function maybeStartCrossfade() {
    if (!crossfadeEnabledRef.current) return
    // A manual seek may still be settling; scheduleCrossfadeCheck tries again
    // once the guard expires instead of starting the next track mid-drag.
    if (Date.now() < crossfadeSeekGuardUntilRef.current) return
    const seconds = crossfadeSecondsRef.current
    const audio = activeDeck()
    if (seconds <= 0 || !audio || audio.paused || audio.ended) return
    if (crossfadePendingRef.current || retiringDeckRef.current) return
    if (crossfadeTriggeredRevisionRef.current === playbackRevisionRef.current) return
    if (!Number.isFinite(audio.duration) || audio.duration <= 0) return
    const remaining = audio.duration - audio.currentTime
    if (remaining <= 0.05) return
    if (remaining > seconds + 0.25) {
      scheduleCrossfadeCheck()
      return
    }
    const prepared = preparedCrossfadeRef.current
    if (!prepared) return
    const nextSong = queueRef.current[queueIndexRef.current + 1]
    if (!nextSong || nextSong.id !== prepared.song.id) return
    const key = inactiveDeckKey()
    const incoming = deckForKey(key)
    if (!incoming) return
    if (deckLoadedUrlRef.current[key] !== prepared.url) {
      loadPreparedCrossfadeDeck(prepared)
      if (deckLoadedUrlRef.current[key] !== prepared.url) return
    }
    crossfadeTriggeredRevisionRef.current = playbackRevisionRef.current
    clearCrossfadeTimer()
    incoming.volume = 0
    crossfadePendingRef.current = { incoming, incomingKey: key, outgoing: audio, prepared }
    void incoming.play().catch(() => {
      if (crossfadePendingRef.current?.incoming === incoming) cancelPendingCrossfade()
    })
  }

  function promoteCrossfade(
    pending: NonNullable<typeof crossfadePendingRef.current>,
    force: boolean,
  ): boolean {
    if (crossfadePendingRef.current !== pending) return false
    const prepared = pending.prepared
    const nextSong = queueRef.current[queueIndexRef.current + 1]
    if (!nextSong || nextSong.id !== prepared.song.id) {
      cancelPendingCrossfade()
      return false
    }
    if (!activateCrossfadeRef.current(prepared)) {
      cancelPendingCrossfade()
      return false
    }
    const outgoing = pending.outgoing
    const incoming = pending.incoming
    crossfadePendingRef.current = null
    preparedCrossfadeRef.current = null
    retiringDeckRef.current = outgoing
    activeDeckRef.current = pending.incomingKey
    audioRef.current = incoming
    labelActiveDeck()
    promotedCrossfadeRef.current = { url: prepared.url, songId: prepared.song.id }
    crossfadeTriggeredRevisionRef.current = -1
    const target = targetVolumeForGain(prepared.gainDb)
    audioSongRef.current = prepared.song.id
    manualSkipStreakRef.current = 0
    songsSinceDjRef.current += 1
    transitionHandledSongIdRef.current = prepared.song.id
    djEligibleTransitionRef.current = prepared.song.id
    const djReadyForIncoming = radioDjEnabledRef.current
      && preparedDjRef.current?.forSongId === prepared.song.id
    const incomingTarget = djReadyForIncoming ? clampVolume(target * RADIO_DJ_DUCK_RATIO) : target
    setPlayerNotice('')
    setIsPlaying(true)
    setMediaSessionPlaybackState('playing')
    syncNativeMediaState(buildNativeMediaState(true, true))
    if (force) {
      incoming.volume = incomingTarget
      pauseIfPlaying(outgoing)
      outgoing.volume = 0
      stopRetiredDeck()
      if (djReadyForIncoming) maybeSpeakRadioDj(incoming, prepared.song.id, prepared.gainDb)
      return true
    }
    incoming.volume = 0
    const remaining = Number.isFinite(outgoing.duration)
      ? Math.max(0, outgoing.duration - outgoing.currentTime)
      : crossfadeSecondsRef.current
    const durationMs = Math.max(150, Math.min(crossfadeSecondsRef.current || remaining, remaining) * 1000)
    startVolumeFade(
      [
        { audio: outgoing, from: outgoing.volume, to: 0, curve: 'cosine' },
        { audio: incoming, from: 0, to: incomingTarget, curve: 'sine', incoming: true },
      ],
      durationMs,
      () => {
        if (retiringDeckRef.current === outgoing) stopRetiredDeck()
      },
    )
    if (djReadyForIncoming) maybeSpeakRadioDj(incoming, prepared.song.id, prepared.gainDb)
    return true
  }

  function clearPreparedDj() {
    const prepared = preparedDjRef.current
    preparedDjRef.current = null
    djPrefetchKeyRef.current = ''
    if (prepared?.blobUrl) {
      URL.revokeObjectURL(prepared.blobUrl)
    }
  }

  function scheduleRadioDjRetry(key: string, delayMs: number) {
    djPrefetchKeyRef.current = ''
    djPrefetchRetryKeyRef.current = key
    djPrefetchRetryAtRef.current = Date.now() + delayMs
  }

  function stopActiveDj(restoreVolume: boolean) {
    partyRadioDjRef.current = null
    if (guestRadioDjBlobUrlRef.current) {
      URL.revokeObjectURL(guestRadioDjBlobUrlRef.current)
      guestRadioDjBlobUrlRef.current = null
    }
    const wasDucking = djDuckingRef.current
    djDuckingRef.current = false
    activeDjSongIdRef.current = null
    setDjBanner(null)
    const activePlayback = activeDjRef.current
    activeDjRef.current = null
    activePlayback?.stop()
    if (restoreVolume && wasDucking) {
      const deck = activeDeck()
      if (deck) restoreDeckVolume(deck, 500)
    }
  }

  /// Plays the host's shared Radio DJ clip for a party guest. The guest's own
  /// Radio DJ preference is respected: turning it off keeps the party music only.
  function syncPartyRadioDj() {
    if (!partyFollowingRef.current) return
    if (partyMutedRef.current) {
      if (guestRadioDjKeyRef.current) {
        guestRadioDjKeyRef.current = null
        stopActiveDj(true)
      }
      return
    }
    const current = guestRadioDjFollowRef.current
    if (!radioDjEnabledRef.current || !current) {
      if (guestRadioDjKeyRef.current) {
        guestRadioDjKeyRef.current = null
        stopActiveDj(true)
      }
      return
    }
    if (guestRadioDjKeyRef.current === current.clipId) return
    const playbackKey = current.clipId
    guestRadioDjKeyRef.current = playbackKey
    stopActiveDj(true)
    void withAccessToken((accessToken) =>
      fetchRadioDjClipUrl(accessToken, `/api/radio-dj/clips/${encodeURIComponent(playbackKey)}`),
    )
      .then((blobUrl) => {
        if (!blobUrl) {
          if (guestRadioDjKeyRef.current === playbackKey) guestRadioDjKeyRef.current = null
          return
        }
        if (!radioDjEnabledRef.current || guestRadioDjKeyRef.current !== playbackKey) {
          URL.revokeObjectURL(blobUrl)
          return
        }
        const audio = activeDeck()
        if (!audio) {
          URL.revokeObjectURL(blobUrl)
          guestRadioDjKeyRef.current = null
          return
        }
        guestRadioDjBlobUrlRef.current = blobUrl
        djDuckingRef.current = true
        activeDjSongIdRef.current = currentSongRef.current?.id ?? null
        const duckedVolume = clampVolume(targetVolumeRef.current * RADIO_DJ_DUCK_RATIO)
        if (!volumeFadeRef.current) {
          startVolumeFade(
            [{ audio, from: audio.volume, to: duckedVolume, curve: 'sine', incoming: true }],
            180,
          )
        }
        setDjBanner({ voiceLabel: current.voiceLabel, script: current.script })
        const startAt = Math.max(0, current.positionSeconds + (Date.now() - current.receivedAt) / 1000)
        const playback = playRadioDjClip({
          blobUrl,
          volume: radioDjHostVolume(volumeRef.current, playbackGainDbRef.current),
          startAtSeconds: startAt,
          onDone: () => {
            if (activeDjRef.current !== playback) return
            activeDjRef.current = null
            activeDjSongIdRef.current = null
            djDuckingRef.current = false
            setDjBanner(null)
            if (guestRadioDjBlobUrlRef.current === blobUrl) {
              URL.revokeObjectURL(blobUrl)
              guestRadioDjBlobUrlRef.current = null
            }
            const deck = activeDeck()
            if (deck) restoreDeckVolume(deck, 1100)
          },
        })
        activeDjRef.current = playback
      })
      .catch(() => {
        if (guestRadioDjKeyRef.current === playbackKey) guestRadioDjKeyRef.current = null
      })
  }

  function maybePrefetchRadioDj(
    positionSeconds: number,
    remainingSeconds: number,
    durationSeconds: number,
  ) {
    if (!radioDjEnabledRef.current || isRadioRef.current || partyFollowing) return
    // Do not burn TTS requests while the listener is skipping through tracks,
    // but let the host come back once the listener settles on one track.
    if (manualSkipStreakRef.current >= 3) {
      if (Date.now() - lastManualSkipAtRef.current < 6_000) return
      manualSkipStreakRef.current = 0
    }
    const current = queueRef.current[queueIndexRef.current]
    const nextSong = queueRef.current[queueIndexRef.current + 1]
    if (!current || !nextSong) return
    if (songsSinceDjRef.current + 1 < radioDjEverySongsRef.current) return
    if (preparedDjRef.current?.forSongId === nextSong.id) return
    // Start early enough for a slow local LLM + TTS on CPU to finish before
    // the track ends, while the skip-spree guard above avoids wasted calls.
    if (durationSeconds > 35) {
      if (positionSeconds < 12) return
      if (remainingSeconds > 55) return
    }
    const key = `${current.id}:${nextSong.id}`
    if (djPrefetchKeyRef.current === key) return
    if (djPrefetchRetryKeyRef.current === key && Date.now() < djPrefetchRetryAtRef.current) return
    djPrefetchKeyRef.current = key

    void withAccessToken((accessToken) =>
      generateRadioDjIntro(accessToken, {
        nextSongId: nextSong.id,
        previousSongId: current.id,
        localHour: new Date().getHours(),
      }),
    )
      .then(async (intro) => {
        // Stay completely silent if server has no audio; retry a little later
        // so a transient TTS/LLM failure does not silence the whole track.
        if (!intro.hasAudio || !intro.audioUrl) {
          scheduleRadioDjRetry(key, 30_000)
          return
        }
        const blobUrl = await withAccessToken((accessToken) =>
          fetchRadioDjClipUrl(accessToken, intro.audioUrl!),
        )
        if (!blobUrl) {
          scheduleRadioDjRetry(key, 15_000)
          return
        }
        const stillNext = queueRef.current[queueIndexRef.current + 1]
        if (!radioDjEnabledRef.current || !stillNext || stillNext.id !== nextSong.id) {
          djPrefetchKeyRef.current = ''
          URL.revokeObjectURL(blobUrl)
          return
        }
        clearPreparedDj()
        preparedDjRef.current = {
          forSongId: nextSong.id,
          script: intro.script,
          voiceLabel: intro.voiceLabel,
          blobUrl,
          clipId: intro.clipId ?? null,
        }
        djPrefetchRetryKeyRef.current = ''
      })
      .catch(() => {
        // Non-fatal & silent: music continues normally without interruption.
        scheduleRadioDjRetry(key, 15_000)
      })
  }

  function maybeSpeakRadioDj(
    audio: HTMLAudioElement,
    songId: string,
    gainDb: number | null = playbackGainDbRef.current,
  ) {
    if (!radioDjEnabledRef.current || isRadioRef.current || partyFollowing) return
    if (djEligibleTransitionRef.current !== songId) return
    djEligibleTransitionRef.current = null
    const prepared = preparedDjRef.current
    if (!prepared || prepared.forSongId !== songId) return
    preparedDjRef.current = null
    djPrefetchKeyRef.current = ''
    songsSinceDjRef.current = 0

    stopActiveDj(false)
    djDuckingRef.current = true
    activeDjSongIdRef.current = songId
    const duckedVolume = clampVolume(targetVolumeRef.current * RADIO_DJ_DUCK_RATIO)
    if (!volumeFadeRef.current) {
      startVolumeFade(
        [{ audio, from: audio.volume, to: duckedVolume, curve: 'sine', incoming: true }],
        180,
      )
    }
    setDjBanner({ voiceLabel: prepared.voiceLabel, script: prepared.script })
    partyRadioDjRef.current = prepared.clipId
      ? {
        clipId: prepared.clipId,
        script: prepared.script,
        voiceLabel: prepared.voiceLabel,
        startedAt: Date.now(),
      }
      : null

    const playback = playRadioDjClip({
      blobUrl: prepared.blobUrl,
      volume: radioDjHostVolume(volumeRef.current, gainDb),
      onDone: () => {
        URL.revokeObjectURL(prepared.blobUrl)
        if (partyRadioDjRef.current?.clipId === prepared.clipId) partyRadioDjRef.current = null
        if (activeDjRef.current !== playback) return
        activeDjRef.current = null
        activeDjSongIdRef.current = null
        djDuckingRef.current = false
        setDjBanner(null)
        const currentDeck = activeDeck()
        if (!currentDeck) return
        if (audioSongRef.current === songId) {
          // If the music is still fading in from a crossfade, just retarget
          // that fade; replacing it would drop the outgoing deck's cleanup.
          restoreDeckVolume(currentDeck, 1100)
        } else {
          currentDeck.volume = targetVolumeRef.current
        }
      },
    })
    activeDjRef.current = playback
  }

  function seekActiveAudio(time: number) {
    const audio = activeDeck()
    if (!audio || !Number.isFinite(time)) return
    const wasDucking = djDuckingRef.current
    const wasCrossfading = Boolean(crossfadePendingRef.current || retiringDeckRef.current)
    // Seeking cancels a fade, DJ break, or crossfade in either direction. The
    // active track is restored smoothly instead of jumping straight to full
    // volume, which used to be audible as a click when scrubbing.
    stopActiveDj(false)
    clearCrossfadeTimer()
    cancelPendingCrossfade()
    releaseRetiredDeck()
    if (wasDucking || wasCrossfading) {
      stopVolumeFade()
      restoreDeckVolume(audio, 160)
    }
    crossfadeSeekGuardUntilRef.current = Date.now() + 350
    crossfadeTriggeredRevisionRef.current = -1
    const targetTime = Math.max(0, time)
    audio.currentTime = targetTime
    updateTimeline(targetTime)
    scheduleCrossfadeCheck()
    if (partyIsHost) setPartySeekRevision((value) => value + 1)
  }

  function handleAudioDurationChange(audio: HTMLAudioElement) {
    if (audio !== activeDeck()) return
    setDuration(audio.duration)
  }

  function handleAudioEnded(audio: HTMLAudioElement) {
    if (retiringDeckRef.current === audio) return
    const pending = crossfadePendingRef.current
    if (pending && pending.outgoing === audio) {
      // The outgoing track ran out before the incoming deck signalled playing;
      // hand over now instead of advancing the queue a second time.
      if (promoteCrossfade(pending, true)) return
    }
    if (audio !== activeDeck()) return
    // Played to the end: the listening log gets a completed play.
    onPlaybackEnded()
    setIsPlaying(false)
    // A guest waits for the host's next track; advancing locally would race
    // the host and snap back on the next poll.
    if (partySession.party && !partySession.isHost) return
    manualSkipStreakRef.current = 0
    songsSinceDjRef.current += 1
    const nextId = queueRef.current[queueIndexRef.current + 1]?.id ?? null
    transitionHandledSongIdRef.current = nextId
    djEligibleTransitionRef.current = nextId
    onPlayNext()
  }

  function handleAudioError(audio: HTMLAudioElement) {
    if (retiringDeckRef.current === audio) return
    if (crossfadePendingRef.current?.incoming === audio) {
      cancelPendingCrossfade()
      return
    }
    if (audio !== activeDeck()) return
    const song = currentSongRef.current ?? currentSong
    const currentUrl = playbackUrlRef.current
    if (!isRadioRef.current
      && song
      && currentUrl
      && !currentUrl.startsWith('blob:')
      && !currentUrl.startsWith('data:')
      && audioRecoveryAttemptRef.current !== song.id) {
      // A streaming ticket expires after 30 minutes: a source resumed after a
      // long pause, or a long mix, fails with the old URL. Fetch a fresh ticket
      // and continue from the same position instead of showing an error.
      audioRecoveryAttemptRef.current = song.id
      void recoverActivePlayback()
      return
    }
    if (playbackUrl) {
      setPlayerNotice(isRadio
        ? 'Could not stream this radio station.'
        : 'Could not stream this song from the server.')
    }
  }

  function handleAudioLoadedMetadata(audio: HTMLAudioElement) {
    if (audio !== activeDeck()) return
    setDuration(audio.duration)
    const seek = pendingSeekRef.current
    if (seek !== null) {
      pendingSeekRef.current = null
      // The stream may have taken a while to open; the host moved on by that
      // much, so seek onto where it is now, not the stale snapshot.
      const elapsed = seek.playing ? (Date.now() - seek.at) / 1000 : 0
      const target = seek.position + elapsed
      const limit = Number.isFinite(audio.duration)
        ? Math.max(0, audio.duration - 0.5)
        : target
      audio.currentTime = Math.min(Math.max(0, target), limit)
      crossfadeTriggeredRevisionRef.current = -1
    }
    syncNativeMediaState(buildNativeMediaState(false))
    scheduleCrossfadeCheck()
  }

  function handleAudioPause(audio: HTMLAudioElement) {
    if (retiringDeckRef.current === audio) return
    if (crossfadePendingRef.current?.incoming === audio) return
    if (audio !== activeDeck()) return
    // A pause during the final seconds must stop the fade/crossfade, or the track
    // resumes at volume 0 and sounds dead until the next track starts.
    stopActiveDj(false)
    stopVolumeFade(true)
    clearCrossfadeTimer()
    cancelPendingCrossfade()
    releaseRetiredDeck()
    setIsPlaying(false)
    setMediaSessionPlaybackState('paused')
    syncNativeMediaState(buildNativeMediaState(false, false))
  }

  function handleAudioPlay(audio: HTMLAudioElement) {
    if (autoResumeBlockedRef.current || Date.now() < playGuardUntilRef.current) {
      // A late resume from WebKit/the OS after sleep or a hidden tab.
      // Deliberate plays clear the guard before calling play().
      audio.pause()
      return
    }
    if (retiringDeckRef.current === audio) return
    if (crossfadePendingRef.current?.incoming === audio) return
    if (audio !== activeDeck()) return
    resumeEqualizer()
    setIsPlaying(true)
    setMediaSessionPlaybackState('playing')
    syncNativeMediaState(buildNativeMediaState(true, true))
  }

  function handleAudioPlaying(audio: HTMLAudioElement) {
    if (autoResumeBlockedRef.current || Date.now() < playGuardUntilRef.current) {
      audio.pause()
      return
    }
    const pending = crossfadePendingRef.current
    if (pending?.incoming === audio) {
      promoteCrossfade(pending, false)
      return
    }
    if (audio !== activeDeck()) return
    // Starting playback is the point where the next crossfade may be scheduled;
    // before this the track is still buffering and its duration may be unknown.
    audioNeedsRecoveryRef.current = false
    if (audioSongRef.current) {
      maybeSpeakRadioDj(audio, audioSongRef.current)
    }
    if (partyFollowingRef.current) {
      syncPartyRadioDj()
    }
    if (!volumeFadeRef.current) {
      audio.volume = djDuckingRef.current
        ? clampVolume(targetVolumeRef.current * RADIO_DJ_DUCK_RATIO)
        : targetVolumeRef.current
    }
    scheduleCrossfadeCheck()
  }

  function handleAudioTimeUpdate(audio: HTMLAudioElement) {
    if (audio !== activeDeck()) return
    const position = audio.currentTime
    onPlaybackTime(position)
    updateTimeline(position)
    if (Number.isFinite(audio.duration) && audio.duration > 0) {
      maybePrefetchRadioDj(position, Math.max(0, audio.duration - position), audio.duration)
    }
    maybeStartCrossfade()
  }

  function handleAudioSeeked(audio: HTMLAudioElement) {
    if (audio !== activeDeck()) return
    const seconds = crossfadeSecondsRef.current
    const remaining = Number.isFinite(audio.duration) ? audio.duration - audio.currentTime : 0
    if (seconds > 0 && remaining > seconds + 0.25) {
      // Jumping back before the fade window cancels an in-flight crossfade and
      // restores the active deck's volume instead of leaving the track silent.
      if (crossfadePendingRef.current || retiringDeckRef.current) {
        stopVolumeFade()
        cancelPendingCrossfade()
        releaseRetiredDeck()
        restoreDeckVolume(audio, 160)
      }
      crossfadeTriggeredRevisionRef.current = -1
    }
    syncNativeMediaState(buildNativeMediaState(false))
    scheduleCrossfadeCheck()
  }

  useEffect(() => {
    const enabled = playbackSettings.crossfadeSeconds > 0 && !isRadio && !partyFollowing
    crossfadeEnabledRef.current = enabled
    if (enabled) return
    clearCrossfadeTimer()
    preparedCrossfadeRef.current = null
    stopVolumeFade(true)
    cancelPendingCrossfade()
    releaseRetiredDeck()
  }, [isRadio, partyFollowing, playbackSettings.crossfadeSeconds])

  useEffect(() => {
    if (!crossfadeEnabledRef.current) return
    const nextSong = playbackQueue[playbackQueueIndex + 1]
    if (!playbackUrl || !currentSong || isRadio || !nextSong) {
      preparedCrossfadeRef.current = null
      return
    }
    const existingPrepared = preparedCrossfadeRef.current
    if (existingPrepared?.song.id === nextSong.id && !preparedTrackExpired(existingPrepared)) {
      loadPreparedCrossfadeDeckIfReady()
      return
    }
    preparedCrossfadeRef.current = null
    let cancelled = false
    void prepareCrossfadeNextRef.current().then((track) => {
      if (cancelled || !track) return
      // The queue or the current track can change while the ticket is in flight.
      if (track.song.id !== nextSong.id || track.index !== playbackQueueIndex + 1) return
      preparedCrossfadeRef.current = track
      if (crossfadeEnabledRef.current) loadPreparedCrossfadeDeck(track)
    }).catch(() => undefined)
    return () => {
      cancelled = true
    }
  }, [playbackRevision, playbackUrl, currentSong?.id, isRadio, playbackQueue, playbackQueueIndex, playbackSettings.crossfadeSeconds])

  // A guest's transport goes to the host, which applies it on its next tick.
  // Skip locally first so the button feels immediate; the follow above ignores
  // the host's stale state until the command lands, then takes over again.
  function partyTransport(input: PartyCommandInput) {
    if (partyFollowing && (input.action === 'next' || input.action === 'previous')) {
      const current = playbackQueue[playbackQueueIndex]
      const canAdvance = input.action === 'next'
        ? playbackQueueIndex + 1 < playbackQueue.length
        : playbackQueueIndex > 0
      if (current && canAdvance) {
        optimisticSkipRef.current = { fromId: current.id, at: Date.now() }
        if (input.action === 'next') onPlayNext()
        else onPlayPrevious()
      }
    }
    void partySession.command(input)
  }

  // The OS media keys and the Windows taskbar buttons are registered once, so
  // they read the newest transport handler through this ref.
  useEffect(() => {
    partyTransportRef.current = partyTransport
  })

  // A guest who picks a song asks the host to switch the shared queue.
  function partyPlaySong(
    song: Song,
    queue: Song[],
    name: string,
    index: number,
    radioQueue?: Song[],
  ) {
    if (partyFollowing) {
      partyTransport({
        action: 'playSong',
        songId: song.id,
        queue: queue.map((item) => item.id),
        queueIndex: index,
      })
      return
    }
    onPlaySong(song, queue, name, index, undefined, radioQueue)
  }

  // The menu's Play does what clicking the row does: one track seeds the radio
  // from the Library, while Liked songs and computed smart playlists walk their
  // loaded list lazily through the radio tail so thousands of rows are never
  // queued at once. A hand-picked playlist keeps its own queue.
  function playSongFromMenu(song: Song) {
    if (playbackBusy) return
    if (activeCollection === 'library') {
      partyPlaySong(song, [song], collectionQueueName, 0)
      return
    }
    if (activeCollection === 'liked' || smartId) {
      partyPlaySong(song, [song], collectionQueueName, 0, orderedCollectionSongs)
      return
    }
    const queue = queueSongs.length > 0 ? queueSongs : [song]
    const queueIndex = queue.indexOf(song)
    partyPlaySong(song, queue, collectionQueueName, queueIndex >= 0 ? queueIndex : 0)
  }

  // Backwards restarts the track the listener is on; only a press in its first
  // five seconds steps to the previous one, like the phone does.
  function handlePreviousPress() {
    if (partyFollowing) {
      partyTransport({ action: 'previous' })
      return
    }
    const audio = audioRef.current
    if (!isRadio && audio && audio.currentTime > 5) {
      seekActiveAudio(0)
      return
    }
    onPlayPrevious()
  }

  function partyPlayQueueIndex(index: number) {
    if (partyFollowing) {
      const song = playbackQueue[index]
      if (!song) return
      partyTransport({
        action: 'playSong',
        songId: song.id,
        queue: playbackQueue.map((item) => item.id),
        queueIndex: index,
      })
      return
    }
    onPlayQueueIndex(index)
  }

  const discordCoverSongId = currentSong && !isRadio ? currentSong.id : null
  useEffect(() => {
    if (!discordCoverSongId
      || !desktopShellAvailable()
      || !playbackSettings.discordRichPresence) {
      setDiscordCover(null)
      return
    }

    const cached = discordCoverUrlCacheRef.current.get(discordCoverSongId)
    if (cached !== undefined) {
      setDiscordCover({ songId: discordCoverSongId, url: cached })
      return
    }

    setDiscordCover(null)
    let active = true
    void withAccessToken((token) => getSongCoverUrl(token, discordCoverSongId))
      .then((url) => {
        const publicUrl = url && /^https:\/\//i.test(url) ? url : null
        if (publicUrl) {
          discordCoverUrlCacheRef.current.set(discordCoverSongId, publicUrl)
        }
        if (active) setDiscordCover({ songId: discordCoverSongId, url: publicUrl })
      })
      .catch(() => {
        if (active) setDiscordCover(null)
      })
    return () => {
      active = false
    }
  }, [discordCoverSongId, playbackSettings.discordRichPresence, withAccessToken])
  const discordCoverUrl = discordCover && discordCover.songId === currentSong?.id
    ? discordCover.url
    : null

  const buildNativeMediaState = useCallback(
    (reassert = false, playingOverride?: boolean) => {
      const hasTrack = Boolean(currentSong && !isRadio)
      return {
        canPrevious: hasTrack,
        canNext: hasTrack,
        canSeek: hasTrack,
        canLike: hasTrack,
        liked: hasTrack && currentLiked,
        canShuffle: hasTrack && shuffleAvailable && !partyFollowing,
        shuffle: hasTrack && shuffleAvailable && !partyFollowing && shuffleEnabled,
        playing: playingOverride ?? isPlaying,
        position: audioRef.current?.currentTime ?? 0,
        duration: isRadio ? 0 : (duration > 0 ? duration : 0),
        title: currentSong?.title ?? '',
        artist: currentSong?.artist ?? '',
        album: isRadio ? 'Live radio' : (currentSong?.album ?? ''),
        coverUrl: !isRadio && playbackSettings.discordRichPresence && discordCoverUrl
          ? discordCoverUrl
          : '',
        discordPresence: playbackSettings.discordRichPresence,
        reassert,
      }
    },
    [
      currentSong,
      isRadio,
      currentLiked,
      shuffleEnabled,
      shuffleAvailable,
      partyFollowing,
      isPlaying,
      duration,
      discordCoverUrl,
      playbackSettings.discordRichPresence,
    ],
  )

  syncNativePausedRef.current = () => syncNativeMediaState(buildNativeMediaState(false, false))
  syncNativePlaybackRef.current = () => {
    const audio = audioRef.current
    syncNativeMediaState(buildNativeMediaState(false, audio ? !audio.paused : false))
  }

  useEffect(() => {
    syncNativeMediaState(buildNativeMediaState(false))
  }, [buildNativeMediaState])

  // The desktop shell forwards the OS suspend/wake pair (a closed laptop lid, a
  // locked display). Pause before the sleep and keep the track paused after the
  // wake, otherwise WebKit resumes the last audio element by itself. A late
  // resume can land seconds after the wake, so a short guard window catches it.
  useEffect(() => {
    const target = window as Window & { __jestySystemEvent?: (action: string, sleepAt?: number) => void }
    const stopGuardInterval = () => {
      if (playGuardIntervalRef.current !== null) {
        window.clearInterval(playGuardIntervalRef.current)
        playGuardIntervalRef.current = null
      }
    }
    const pauseDecks = () => {
      for (const element of [deckARef.current, deckBRef.current, radioRef.current]) {
        if (element && !element.paused) element.pause()
      }
    }
    const markPausedUi = () => {
      setIsPlaying(false)
      setMediaSessionPlaybackState('paused')
      syncNativePausedRef.current()
    }
    const detachDecks = () => {
      const activeAudio = audioRef.current
      const attached = Boolean(activeAudio?.getAttribute('src'))
      if (playbackUrlRef.current && attached) {
        detachedPositionRef.current = activeAudio && Number.isFinite(activeAudio.currentTime)
          ? Math.max(0, activeAudio.currentTime)
          : 0
        audioNeedsRecoveryRef.current = true
      }
      for (const element of [deckARef.current, deckBRef.current, radioRef.current]) {
        if (!element) continue
        if (!element.paused) element.pause()
        if (element.getAttribute('src')) {
          element.removeAttribute('src')
          try {
            element.load()
          } catch {
            // Some test/webview implementations do not implement load().
          }
        }
      }
      if (crossfadeTimerRef.current !== null) {
        window.clearTimeout(crossfadeTimerRef.current)
        crossfadeTimerRef.current = null
      }
      const pending = crossfadePendingRef.current
      if (pending) {
        crossfadePendingRef.current = null
        pending.incoming.volume = 0
      }
      preparedCrossfadeRef.current = null
      const retired = retiringDeckRef.current
      if (retired) {
        retiringDeckRef.current = null
        retired.volume = 0
      }
      deckLoadedUrlRef.current = { a: '', b: '' }
    }
    const armGuard = () => {
      autoResumeBlockedRef.current = true
      playGuardUntilRef.current = Date.now() + 3_500
      // WebKit can resume the media element without a DOM play event when the
      // audio route is back, so timers pause the guard window too.
      for (const timer of playGuardTimersRef.current) window.clearTimeout(timer)
      playGuardTimersRef.current = [150, 600, 1_500, 2_600, 3_500].map((delay) =>
        window.setTimeout(() => {
          if (autoResumeBlockedRef.current) pauseDecks()
        }, delay))
      // A Bluetooth route or audio device can come back much later than the
      // short guard window. Keep the element still until the listener plays.
      if (playGuardIntervalRef.current === null) {
        playGuardIntervalRef.current = window.setInterval(() => {
          if (!autoResumeBlockedRef.current) {
            stopGuardInterval()
            return
          }
          pauseDecks()
        }, 250)
      }
    }

    target.__jestySystemEvent = (action, sleepAt) => {
      const audio = audioRef.current
      if (!audio) return
      if (action === 'sleep') {
        sleepEventSeenRef.current = true
        sleepEpochRef.current = explicitPlayEpochRef.current
        autoResumeBlockedRef.current = Boolean(playbackUrlRef.current)
        audioNeedsRecoveryRef.current = Boolean(playbackUrlRef.current)
        markPausedUi()
        detachDecks()
        return
      }
      if (action === 'screenSleep') {
        screenSleepSeenRef.current = true
        screenSleepPausedRef.current = audio.paused
        // A display sleep while music plays must not interrupt it, but a paused
        // player drops its source so a late wake cannot start it by itself.
        if (audio.paused) detachDecks()
        return
      }
      if (action === 'wake') {
        lastSystemWakeAtRef.current = Date.now()
        // The shell reports when the machine actually went to sleep. That tells
        // an explicit Play pressed after waking from one pressed just before the
        // lid closed, even when the sleep event never reached the WebView.
        if (typeof sleepAt === 'number' && sleepAt > 0) {
          const playedSinceSleep = lastExplicitPlayAtRef.current >= sleepAt
            || (sleepEventSeenRef.current
              && explicitPlayEpochRef.current !== sleepEpochRef.current)
          sleepEventSeenRef.current = false
          if (playedSinceSleep) {
            syncNativePlaybackRef.current()
            return
          }
          audioNeedsRecoveryRef.current = Boolean(playbackUrlRef.current)
          markPausedUi()
          detachDecks()
          armGuard()
          return
        }
        // A delayed wake event can arrive after the listener already pressed
        // Play on the opened lid; do not stop that explicit playback. The sleep
        // event can also be lost while the WebView is suspended, in which case
        // a fresh explicit play is the only signal that this play is wanted.
        const playedSinceSleep = sleepEventSeenRef.current
          && explicitPlayEpochRef.current !== sleepEpochRef.current
        const startedJustNow = !sleepEventSeenRef.current
          && Date.now() - lastExplicitPlayAtRef.current < 10_000
        sleepEventSeenRef.current = false
        if (playedSinceSleep || startedJustNow) {
          syncNativePlaybackRef.current()
          return
        }
        // The device stack can resume the element once it is back; keep it still.
        // The stream/decoder may also be dead, so the next explicit play reloads
        // it with a fresh ticket instead of running silently.
        audioNeedsRecoveryRef.current = Boolean(playbackUrlRef.current)
        markPausedUi()
        detachDecks()
        armGuard()
        return
      }
      if (action === 'screenWake') {
        lastSystemWakeAtRef.current = Date.now()
        // Only the display woke (the machine stayed awake). If the player was
        // playing when the display went off, the music continues. If screenSleep
        // never reached this WebView (the lid closed and the process froze), do
        // not assume music was supposed to keep playing: detach and arm the guard.
        const sleepSeen = screenSleepSeenRef.current
        const pausedAtSleep = screenSleepPausedRef.current
        screenSleepSeenRef.current = false
        screenSleepPausedRef.current = false
        if (sleepSeen && !pausedAtSleep && !audio.paused) return
        audioNeedsRecoveryRef.current = Boolean(playbackUrlRef.current)
        markPausedUi()
        detachDecks()
        armGuard()
      }
    }

    // Coming back to a hidden tab can also trigger a late resume in WebKit, and
    // a long hidden stretch (sleep without desktop power events) can leave the
    // stream ticket expired; the next play reloads it.
    const onVisible = () => {
      if (document.visibilityState === 'hidden') {
        hiddenAtRef.current = Date.now()
        hiddenEpochRef.current = explicitPlayEpochRef.current
        audioPausedOnHideRef.current = audioRef.current?.paused ?? true
        return
      }
      if (document.visibilityState !== 'visible') return
      const hiddenFor = hiddenAtRef.current === null ? 0 : Date.now() - hiddenAtRef.current
      hiddenAtRef.current = null
      if (hiddenFor >= 1_000) lastSystemWakeAtRef.current = Date.now()
      const playedWhileHidden = explicitPlayEpochRef.current !== hiddenEpochRef.current
      if (playedWhileHidden) return
      const pausedBefore = audioPausedOnHideRef.current
      if (audioRef.current?.paused || pausedBefore) {
        // If it was paused when hidden and is playing now, WebKit resumed it.
        if (pausedBefore) audioRef.current?.pause()
        armGuard()
        if (hiddenFor >= 10_000 && playbackUrlRef.current) {
          audioNeedsRecoveryRef.current = true
        }
      }
    }
    document.addEventListener('visibilitychange', onVisible)

    // Some sleep/wake paths never deliver a native event to this WebView. The
    // wall clock keeps moving while the monotonic clock stops during suspend,
    // so their difference reveals a real system sleep even when timers were
    // frozen. A long visible-tab pause with no monotonic gap catches platforms
    // whose monotonic clock does advance across suspend.
    let lastWall = Date.now()
    let lastMono = typeof performance !== 'undefined' && typeof performance.now === 'function'
      ? performance.now()
      : lastWall
    const watchdog = window.setInterval(() => {
      const wall = Date.now()
      const mono = typeof performance !== 'undefined' && typeof performance.now === 'function'
        ? performance.now()
        : wall
      const previousWall = lastWall
      const wallDelta = wall - previousWall
      const monoDelta = mono - lastMono
      lastWall = wall
      lastMono = mono
      const slept = wallDelta - monoDelta > 10_000
        || (wallDelta > 30_000 && document.visibilityState === 'visible')
      // A play pressed after the lid opened wins over the delayed timer tick.
      const playedSinceGap = lastExplicitPlayAtRef.current > previousWall
      if (!slept || !playbackUrlRef.current || playedSinceGap) return
      sleepEventSeenRef.current = true
      sleepEpochRef.current = explicitPlayEpochRef.current
      audioNeedsRecoveryRef.current = true
      lastSystemWakeAtRef.current = Date.now()
      markPausedUi()
      detachDecks()
      armGuard()
    }, 1000)

    return () => {
      delete target.__jestySystemEvent
      document.removeEventListener('visibilitychange', onVisible)
      window.clearInterval(watchdog)
      for (const timer of playGuardTimersRef.current) window.clearTimeout(timer)
      playGuardTimersRef.current = []
      stopGuardInterval()
    }
  }, [])

  useEffect(() => {
    // Both WKWebView's Media Session and the host MPRemoteCommandCenter can
    // deliver the same transport button click on macOS; drop a duplicate within
    // a short window so clicking next/previous never jumps two tracks.
    const recent = new Map<string, number>()
    const once = (key: string, run: () => void) => {
      const now = Date.now()
      const last = recent.get(key) ?? 0
      if (now - last < 250) return
      recent.set(key, now)
      run()
    }

    const actions = {
      play: () => once('play', () => {
        if (partyFollowingRef.current) {
          partyTransportRef.current({ action: 'play' })
          return
        }
        resumePlaybackRef.current()
      }),
      pause: () => once('pause', () => {
        if (partyFollowingRef.current) {
          partyTransportRef.current({ action: 'pause' })
          return
        }
        audioRef.current?.pause()
      }),
      previous: () => once('previous', () => {
        if (partyFollowingRef.current) {
          partyTransportRef.current({ action: 'previous' })
          return
        }
        const audio = audioRef.current
        if (!isRadioRef.current && audio && audio.currentTime > 5) {
          seekActiveAudio(0)
          return
        }
        previousTrackRef.current()
      }),
      next: () => once('next', () => {
        if (partyFollowingRef.current) {
          partyTransportRef.current({ action: 'next' })
          return
        }
        nextTrackRef.current()
      }),
      seek: (time: number) => {
        if (partyFollowingRef.current) {
          if (Number.isFinite(time)) {
            partyTransportRef.current({ action: 'seek', positionSeconds: time })
          }
          return
        }
        seekActiveAudio(time)
      },
      like: (desired?: boolean) => once('like', () => {
        const song = currentSongRef.current
        if (!song || isRadioRef.current) return
        if (typeof desired === 'boolean' && desired === currentLikedRef.current) return
        toggleLikeRef.current(song)
      }),
      shuffle: (desired?: boolean) => once('shuffle', () => {
        if (isRadioRef.current || partyFollowingRef.current) return
        if (typeof desired === 'boolean' && desired === shuffleEnabledRef.current) return
        toggleShuffleRef.current()
      }),
    }

    const native = nativeMediaAvailable()
    const target = window as Window & {
      __jestyMediaEvent?: (action: string, value?: number | boolean) => void
    }
    if (native || desktopShell) {
      target.__jestyMediaEvent = (action, value) => {
        switch (action) {
          case 'next':
            if (!captureKeybindCode('MediaTrackNext')) actions.next()
            break
          case 'previous':
            if (!captureKeybindCode('MediaTrackPrevious')) actions.previous()
            break
          case 'toggle':
            if (captureKeybindCode('MediaPlayPause')) break
            if (partyFollowingRef.current) {
              partyTransportRef.current({
                action: audioRef.current?.paused ? 'play' : 'pause',
              })
            } else if (audioRef.current?.paused) {
              // A tray/taskbar click is an explicit play, so it beats the guard.
              playGuardUntilRef.current = 0
              actions.play()
            } else {
              actions.pause()
            }
            break
          case 'seek':
            if (typeof value === 'number') actions.seek(value)
            break
          case 'like':
            actions.like(typeof value === 'boolean' ? value : undefined)
            break
          case 'shuffle':
            actions.shuffle(typeof value === 'boolean' ? value : undefined)
            break
          case 'volumeUp':
            changeVolumeRef.current(1)
            break
          case 'volumeDown':
            changeVolumeRef.current(-1)
            break
        }
      }
    }

    // Always register previous/next on Media Session too so WebKit's own
    // RemoteCommandListenerMac never clears them when audio starts playing.
    const cleanup = setMediaSessionHandlers({
      play: () => {
        if (captureKeybindCode('MediaPlayPause')) return
        // The OS media stack can send a play command on its own when the audio
        // route returns after a lid open; only in-app clicks/Space or a media
        // key shortcut are allowed to disarm the wake guard.
        const hidden = typeof document !== 'undefined' && document.visibilityState === 'hidden'
        const justWoke = Date.now() - lastSystemWakeAtRef.current < WAKE_MEDIA_SESSION_GUARD_MS
        if (hidden
          || autoResumeBlockedRef.current
          || Date.now() < playGuardUntilRef.current
          || justWoke) {
          return
        }
        actions.play()
      },
      pause: () => {
        if (!captureKeybindCode('MediaPlayPause')) actions.pause()
      },
      previous: () => {
        if (!captureKeybindCode('MediaTrackPrevious')) actions.previous()
      },
      next: () => {
        if (!captureKeybindCode('MediaTrackNext')) actions.next()
      },
      seek: actions.seek,
    })
    return () => {
      cleanup()
      clearMediaSession()
      delete target.__jestyMediaEvent
    }
  }, [])

  function updateTimeline(time: number) {
    reportPlaybackTime(time)
    const total = Number.isFinite(duration) && duration > 0 ? duration : 0
    const clamped = total > 0 ? Math.min(Math.max(time, 0), total) : 0
    const slider = seekSliderRef.current
    if (slider) {
      slider.value = String(clamped)
      slider.style.setProperty('--fill', `${total > 0 ? Math.min(100, (clamped / total) * 100) : 0}%`)
    }
    if (timeLabelRef.current) timeLabelRef.current.textContent = formatTime(time)
    const stamp = Date.now()
    if (total > 0 && stamp - mediaPositionRef.current >= 1000) {
      mediaPositionRef.current = stamp
      // On macOS the shell publishes elapsed/duration to MPNowPlayingInfoCenter.
      // Calling mediaSession.setPositionState here makes WebKit rewrite
      // MPRemoteCommandCenter every second and drop the native commands.
      if (nativeMediaAvailable()) {
        syncNativeMediaPosition(clamped, total)
      } else {
        setMediaSessionPosition(clamped, total)
      }
    }
  }

  useEffect(() => {
    if (!showAddSongDialog) return

    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape' && !addingSelectedSongs) closeAddSongDialog()
    }

    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [showAddSongDialog, addingSelectedSongs])

  useEffect(() => {
    if (!showImportDialog) return

    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape' && !importingSongs) {
        setShowImportDialog(false)
        setImportFiles([])
        setImportError('')
        setImportDragActive(false)
      }
    }

    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [showImportDialog, importingSongs])

  useEffect(() => {
    if (!showNowPlaying) return

    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape') setShowNowPlaying(false)
    }

    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [showNowPlaying])


  useEffect(() => () => {
    stopActiveDj(false)
    clearPreparedDj()
    stopVolumeFade()
    clearCrossfadeTimer()
  }, [stopVolumeFade])

  useEffect(() => {
    if (!playbackSettings.radioDjEnabled) {
      guestRadioDjKeyRef.current = null
      guestRadioDjFollowRef.current = null
      stopActiveDj(true)
      clearPreparedDj()
      djPrefetchKeyRef.current = ''
      djPrefetchRetryKeyRef.current = ''
      djPrefetchRetryAtRef.current = 0
      djEligibleTransitionRef.current = null
    }
  }, [playbackSettings.radioDjEnabled])

  useEffect(() => {
    guestRadioDjFollowRef.current = null
    if (guestRadioDjKeyRef.current || partyFollowing) {
      guestRadioDjKeyRef.current = null
      stopActiveDj(true)
    }
  }, [partyFollowing])

  useEffect(() => {
    if (!partyHostOnlyAudio || !guestRadioDjKeyRef.current) return
    guestRadioDjKeyRef.current = null
    stopActiveDj(true)
  }, [partyHostOnlyAudio])

  useEffect(() => {
    const nextId = currentSong?.id ?? null
    const prevId = previousDjSongIdRef.current
    previousDjSongIdRef.current = nextId
    const handledTransition = transitionHandledSongIdRef.current === nextId
    transitionHandledSongIdRef.current = null
    if (
      prevId
      && nextId
      && prevId !== nextId
      && !handledTransition
      && djEligibleTransitionRef.current !== nextId
    ) {
      const now = Date.now()
      manualSkipStreakRef.current = now - lastManualSkipAtRef.current <= 120_000
        ? manualSkipStreakRef.current + 1
        : 1
      lastManualSkipAtRef.current = now
      // A manual skip still advances the Radio DJ cadence. If an intro was
      // already prepared for the track the listener skipped to, play it now
      // instead of silently discarding it.
      songsSinceDjRef.current += 1
      if (manualSkipStreakRef.current >= 3) {
        clearPreparedDj()
      } else if (preparedDjRef.current?.forSongId === nextId) {
        djEligibleTransitionRef.current = nextId
      }
    }
    if (activeDjSongIdRef.current && nextId !== activeDjSongIdRef.current) {
      stopActiveDj(true)
    }
  }, [currentSong?.id])

  // Keep the active deck at the computed level. During a fade only the running
  // fade's target is retuned for the incoming deck; the outgoing deck keeps
  // heading to silence.
  useEffect(() => {
    const active = activeDeck()
    if (!active) return
    const effectiveTarget = partyHostOnlyAudio
      ? 0
      : djDuckingRef.current
        ? clampVolume(targetVolume * RADIO_DJ_DUCK_RATIO)
        : targetVolume
    if (!volumeFadeRef.current) {
      active.volume = effectiveTarget
      return
    }
    for (const step of volumeFadeRef.current.steps) {
      if (step.audio === active && (step.incoming || step.to > 0)) step.to = effectiveTarget
    }
  }, [targetVolume, partyHostOnlyAudio])

  // The host clip is a separate element, so it must follow the volume slider
  // and Mute while it is already speaking.
  useEffect(() => {
    activeDjRef.current?.setVolume(
      partyHostOnlyAudio ? 0 : radioDjHostVolume(volume, playbackGainDbRef.current),
    )
  }, [volume, partyHostOnlyAudio])

  useEffect(() => {
    function handleSpacebar(event: KeyboardEvent) {
      if ((event.code !== 'Space' && event.key !== ' ') || event.repeat || !currentSong || !playbackUrl) return

      const target = event.target
      if (target instanceof HTMLElement) {
        const formControl = target.closest('input:not(.volume-slider), textarea, select, [contenteditable="true"]')
        if (target.isContentEditable || formControl) return
      }

      event.preventDefault()
      if (partyFollowing) {
        partyTransportRef.current({ action: audioRef.current?.paused ? 'play' : 'pause' })
      } else {
        togglePlayback()
      }
    }

    window.addEventListener('keydown', handleSpacebar)
    return () => window.removeEventListener('keydown', handleSpacebar)
  }, [currentSong, partyFollowing, playbackUrl, togglePlayback])

  async function submitPlaylist(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const name = newPlaylistName.trim()
    if (!name) return
    await onCreatePlaylist(name)
    setNewPlaylistName('')
    setShowPlaylistForm(false)
  }

  async function submitPlaylistCover(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (!file || !activePlaylist) return
    setCoverUploading(true)
    await onUploadPlaylistCover(activePlaylist.id, file)
    setCoverUploading(false)
  }

  async function submitCollectionCover(
    event: ChangeEvent<HTMLInputElement>,
    scope: CollectionCoverScope,
  ) {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (!file) return
    setCoverUploading(true)
    try {
      await withAccessToken((accessToken) => uploadCollectionCover(accessToken, scope, file))
      setCollectionCovers((current) => ({
        ...current,
        [scope]: { hasCover: true, updatedAt: Date.now() },
      }))
      setCollectionCoverVersion((version) => version + 1)
    } catch (error) {
      onSetActionError(
        error instanceof Error ? error.message : 'Could not update the collection cover.',
      )
    } finally {
      setCoverUploading(false)
    }
  }

  async function removeCollectionCover(scope: CollectionCoverScope) {
    setCoverUploading(true)
    try {
      await withAccessToken((accessToken) => deleteCollectionCover(accessToken, scope))
      setCollectionCovers((current) => ({
        ...current,
        [scope]: { hasCover: false, updatedAt: 0 },
      }))
      setCollectionCoverVersion((version) => version + 1)
    } catch (error) {
      onSetActionError(
        error instanceof Error ? error.message : 'Could not remove the collection cover.',
      )
    } finally {
      setCoverUploading(false)
    }
  }

  function handleSearchInput(nextQuery: string, navigateFromHome: boolean) {
    // On a wide screen typing from Home jumps to the library table. On a phone
    // the results stay under the pinned search field instead.
    if (navigateFromHome && showHome && nextQuery.trim()) {
      onSelectCollection('library')
    }
    setQuery(nextQuery)
    setPage(1)
    const term = nextQuery.trim()
    if (term.length < 2) {
      setAccountResults([])
      setAccountSearchError('')
      setAccountResultsOpen(false)
    } else {
      setAccountResultsOpen(true)
    }
  }

  function clearSearch() {
    setQuery('')
    setPage(1)
    setAccountResults([])
    setArtistResults([])
    setAccountSearchError('')
    setAccountResultsOpen(false)
  }

  function openSearchAccount(account: UserSearchResult) {
    setAccountResultsOpen(false)
    setAccountResults([])
    setArtistResults([])
    setQuery('')
    setPage(1)
    setSelectedUser({ userId: account.userId, username: account.username })
  }

  function openSearchArtist(artist: ArtistSearchResult) {
    setAccountResultsOpen(false)
    setAccountResults([])
    setArtistResults([])
    setQuery('')
    setPage(1)
    openArtist(artist.name)
  }

  function selectCollection(collection: string) {
    setPage(1)
    setQuery('')
    setShowPlaylistForm(false)
    closeImportDialog()
    closeAddSongDialog()
    onSelectCollection(collection)
  }

  async function openSharedPlaylist(sharedPlaylistId: string | null) {
    setReleasesOpen(false)
    setSharedDialogId(sharedPlaylistId)
    setSharedDialogOpen(true)
  }

  function toggleSidebar() {
    const next: SidebarMode = sidebarRail ? 'open' : 'rail'
    setSidebarMode(next)
    try {
      localStorage.setItem(sidebarModeKey, next)
    } catch {
      // Storage can be refused in private mode; the choice lasts for the session.
    }
  }

  function openImportDialog() {
    if (importsBlocked) return
    setImportFiles([])
    setImportError('')
    setShowImportDialog(true)
  }

  function closeAddSongDialog() {
    setShowAddSongDialog(false)
    setAddSongQuery('')
    setSelectedAddSongIds(new Set())
    selectedAddSongsRef.current.clear()
    setAddSongLimit(40)
    setPagedAddError('')
    setAddingSelectedSongs(false)
  }

  function toggleSelectAllAddSongs() {
    setSelectedAddSongIds((selectedIds) => {
      const next = new Set(selectedIds)
      if (allAddSongsSelected) {
        for (const id of selectableAddSongIds) {
          next.delete(id)
          selectedAddSongsRef.current.delete(id)
        }
      } else {
        for (const song of addSongCandidates) {
          if (playlistSongIds.has(song.id)) continue
          next.add(song.id)
          selectedAddSongsRef.current.set(song.id, song)
        }
      }
      return next
    })
  }

  function closeImportDialog() {
    if (importingSongs) return
    setShowImportDialog(false)
    setImportFiles([])
    setImportError('')
    setImportDragActive(false)
  }

  async function handleDesktopUpdate() {
    if (!desktopShell) return
    if (desktopUpdate.phase === 'checking' || desktopUpdate.phase === 'installing') return

    if (desktopUpdate.phase === 'available') {
      // The client update only restarts this app; a running import or the
      // playback prefetch must not keep the user on an old build.
      setDesktopUpdate({ phase: 'installing' })
      const result = await installDesktopUpdate()
      // A successful install restarts the shell, so only errors come back here.
      if (result && !result.installed) {
        setDesktopUpdate({
          phase: 'error',
          message: result.error ?? 'The update could not be installed.',
        })
      }
      return
    }

    setDesktopUpdate({ phase: 'checking' })
    setDesktopUpdate(updatePhaseFrom(await checkDesktopUpdate()))
  }

  function toggleSongSort(field: SongSortField) {
    if (sortField === field) {
      setSortDirection((direction) => direction === 'asc' ? 'desc' : 'asc')
    } else {
      setSortField(field)
      setSortDirection('asc')
    }
    setPage(1)
  }

  function addImportFiles(files: File[]) {
    if (files.length === 0) return

    const unsupportedFiles = files.filter((file) => {
      const extension = file.name.slice(file.name.lastIndexOf('.')).toLocaleLowerCase()
      return !supportedAudioExtensions.has(extension)
    })
    if (unsupportedFiles.length > 0) {
      setImportError(`Unsupported audio format: ${unsupportedFiles.map((file) => file.name).join(', ')}`)
      return
    }

    const oversizedFile = files.find((file) => file.size > maximumImportSizeBytes)
    if (oversizedFile) {
      setImportError(`${oversizedFile.name} exceeds the 250 MB upload limit.`)
      return
    }

    setImportFiles((currentFiles) => {
      const known = new Set(currentFiles.map(fileKey))
      return [...currentFiles, ...files.filter((file) => !known.has(fileKey(file)))]
    })
    setImportError('')
  }

  async function submitImportSongs() {
    if (importFiles.length === 0 || importingSongs) return
    setImportingSongs(true)
    const imported = await onImportSongs(importFiles)
    setImportingSongs(false)
    if (imported) {
      setShowImportDialog(false)
      setImportFiles([])
      setImportError('')
      setImportDragActive(false)
    }
  }

  async function confirmSongDeletion() {
    if (!pendingSongDeletion || deletingSong) return
    setDeletingSong(true)
    try {
      const deleted = await onDeleteSong(pendingSongDeletion.id)
      if (deleted) {
        const deletedId = pendingSongDeletion.id
        setPendingSongDeletion(null)
        setPagedSongs((current) => current.filter((song) => song.id !== deletedId))
        setPagedArtistSongs((current) => current.filter((song) => song.id !== deletedId))
        setPagedAddSongs((current) => current.filter((song) => song.id !== deletedId))
        setPagedEditArtistSongs((current) => current.filter((song) => song.id !== deletedId))
        songCacheRef.current.delete(deletedId)
        selectedAddSongsRef.current.delete(deletedId)
        setSelectedAddSongIds((current) => {
          if (!current.has(deletedId)) return current
          const next = new Set(current)
          next.delete(deletedId)
          return next
        })
        if (pagedQueryActive && !pagedSearching) void reloadPagedLibraryAfterMutation()
        setAlbumDialog((current) => {
          if (!current || !current.songs.some((song) => song.id === deletedId)) return current
          const songs = current.songs.filter((song) => song.id !== deletedId)
          if (songs.length === 0) return null
          return {
            ...current,
            songs,
            cover: current.cover?.id === deletedId ? songs[0] ?? null : current.cover,
          }
        })
        if (currentSong?.id === deletedId) {
          stopVolumeFade()
          clearCrossfadeTimer()
          preparedCrossfadeRef.current = null
          cancelPendingCrossfade()
          releaseRetiredDeck()
          const active = activeDeck()
          if (active) {
            pauseIfPlaying(active)
            active.removeAttribute('src')
            deckLoadedUrlRef.current[activeDeckRef.current] = ''
          }
        }
      }
    } finally {
      setDeletingSong(false)
    }
  }

  function toggleAddSongSelection(songId: string) {
    if (playlistSongIds.has(songId) || addingSelectedSongs) return
    const song = addSongCandidates.find((candidate) => candidate.id === songId)
    setSelectedAddSongIds((selectedIds) => {
      const nextSelectedIds = new Set(selectedIds)
      if (nextSelectedIds.has(songId)) {
        nextSelectedIds.delete(songId)
        selectedAddSongsRef.current.delete(songId)
      } else {
        nextSelectedIds.add(songId)
        if (song) selectedAddSongsRef.current.set(songId, song)
      }
      return nextSelectedIds
    })
  }

  async function submitSelectedSongs() {
    if (!activePlaylist || selectedAddSongIds.size === 0 || addingSelectedSongs) return
    const playlistId = activePlaylist.id
    setAddingSelectedSongs(true)
    try {
      const pool = libraryPaged ? pagedAddSongs : libraryQueueSongs
      const songsById = new Map(pool.map((song) => [song.id, song]))
      const missing = [...selectedAddSongIds].filter((id) => (
        !selectedAddSongsRef.current.has(id) && !songsById.has(id)
      ))
      if (missing.length > 0) {
        const fetched = await Promise.all(missing.map(async (id) => {
          try {
            return await withAccessToken((accessToken) => getSong(accessToken, id))
          } catch {
            return null
          }
        }))
        for (const song of fetched) {
          if (!song) continue
          selectedAddSongsRef.current.set(song.id, song)
          songsById.set(song.id, song)
        }
      }
      const selectedSongs = [...selectedAddSongIds]
        .map((id) => selectedAddSongsRef.current.get(id) ?? songsById.get(id))
        .filter((song): song is Song => Boolean(song))
      if (selectedSongs.length === 0) return
      const added = await onAddSongsToPlaylist(selectedSongs, playlistId)
      if (added) {
        closeAddSongDialog()
        await offline.syncPlaylist(playlistId)
      }
    } finally {
      setAddingSelectedSongs(false)
    }
  }

  const desktopUpdateTitle = desktopUpdate.phase === 'available'
    ? `Update Jesty desktop${desktopUpdate.version ? ` to ${desktopUpdate.version}` : ''}`
    : desktopUpdate.phase === 'installing' ? 'Installing the update…'
      : desktopUpdate.phase === 'checking' ? 'Checking for updates…'
        : desktopUpdate.phase === 'error' ? `Update failed: ${desktopUpdate.message}`
          : desktopUpdate.phase === 'current' ? 'Jesty desktop is up to date'
            : 'Check for a new client version'

  // Background jobs used to sit in a full-width banner that pushed the page down
  // (and, while sticky, floated over the title). They now live behind a small
  // fixed pill that opens the same details in a popover.
  const metadataLookupVisible = isAdmin
    && ((Boolean(metadataJob?.running) && !metadataHidden) || Boolean(metadataNotice))
  const analysisRunning = analysisJob?.running === true
  const hasActivity = metadataLookupVisible || analysisRunning || serverUpdating

  useMiniPlayerHost({
    enabled: desktopShell,
    accessToken: tokens.accessToken,
    currentSong,
    isRadio,
    isPlaying,
    duration: Number.isFinite(duration) && duration > 0 ? duration : 0,
    liked: currentLiked,
    volume,
    getPosition: () => audioRef.current?.currentTime ?? 0,
    queue: playbackQueue,
    queueIndex: playbackQueueIndex,
    queueName: playbackSource,
    tuner: radioTuner,
    tunerAvailable: Boolean(currentSong && !isRadio),
    party: partySession.party
      ? {
          code: partySession.party.code,
          isHost: partySession.isHost,
          isFollowing: partyFollowing,
          hostUsername: partySession.party.hostUsername,
          memberCount: partySession.party.members.length,
          members: partySession.party.members.map((member) => ({
            username: member.username,
            isHost: member.isHost,
            isYou: member.userId === tokens.userId,
          })),
        }
      : null,
    partyBusy: partySession.busy,
    partyError: partySession.error,
    partyNotice: partySession.notice,
    radioDj: djBanner
      ? { script: djBanner.script, voiceLabel: djBanner.voiceLabel }
      : null,
    findSong: findKnownSong,
    searchSongs: (query) => {
      if (libraryPaged) {
        if (!query.trim()) return []
        return withAccessToken((accessToken) => getSongsPage(accessToken, {
          page: 1,
          pageSize: 25,
          q: query,
          sort: 'title',
          direction: 'asc',
        })).then((result) => {
          for (const song of result.songs) rememberSong(song)
          return result.songs
        })
      }
      const searchQuery = prepareSearchQuery(query)
      if (searchQuery.tokens.length === 0) return []
      return songs
        .map((song) => ({
          song,
          score: scoreSongSearch(
            songSearchIndex.get(song.id) ?? searchRecordFor(song),
            searchQuery,
          ),
        }))
        .filter((item) => item.score > 0)
        .sort((left, right) => (
          right.score - left.score || compareSongs(left.song, right.song)
        ))
        .slice(0, 25)
        .map((item) => item.song)
    },
    withAccessToken,
    actions: {
      toggle: () => {
        if (partyFollowing) {
          partyTransport({ action: audioRef.current?.paused ? 'play' : 'pause' })
          return
        }
        togglePlayback()
      },
      play: () => {
        if (partyFollowing) {
          partyTransport({ action: 'play' })
          return
        }
        resumePlayback()
      },
      pause: () => {
        if (partyFollowing) {
          partyTransport({ action: 'pause' })
          return
        }
        audioRef.current?.pause()
      },
      previous: () => handlePreviousPress(),
      next: () => {
        if (partyFollowing) {
          partyTransport({ action: 'next' })
          return
        }
        onPlayNext()
      },
      seek: (position) => {
        if (partyFollowing) {
          partyTransport({ action: 'seek', positionSeconds: position })
          return
        }
        seekActiveAudio(position)
      },
      toggleLike: () => {
        if (currentSong && !isRadio) onToggleLike(currentSong)
      },
      setVolume: (nextVolume) => setVolume(Math.min(1, Math.max(0, nextVolume))),
      volumeUp: () => changeVolume(1),
      volumeDown: () => changeVolume(-1),
      toggleMute: () => {
        const next = volume === 0 ? (volumeBeforeMute.current || 0.7) : 0
        if (volume > 0) volumeBeforeMute.current = volume
        setVolume(next)
      },
      playIndex: (index) => partyPlayQueueIndex(index),
      playNext: (song) => changePartyQueue(song, 'next'),
      addToQueue: (song) => changePartyQueue(song, 'end'),
      removeQueueItem: (index) => onRemoveQueueItem(index),
      setTuner: (tuner) => onTuneRadio(tuner),
      startParty: () => {
        partySession.clearError()
        void partySession.host()
      },
      joinParty: (code) => {
        partySession.clearError()
        void partySession.join(code)
      },
      leaveParty: () => {
        void partySession.leave()
      },
      openParty: () => setShowParty(true),
    },
  })

  return (
    <div className={showActivity ? 'app-layout' : 'app-layout app-layout--no-activity'}>
      <aside
        className="sidebar"
        {...(desktopShell ? { 'data-tauri-drag-region': 'deep' } : {})}
        onMouseDown={startWindowDrag}
      >
        <a className="brand brand--sidebar" href="#" aria-label="Jesty home" onClick={(event) => { event.preventDefault(); selectCollection('home') }}>
          <span className="brand-mark"><JestyLogo size={30} /></span>
        </a>
        <nav className="sidebar-nav" aria-label="Main">
          <button
            className={`sidebar-nav__item${!showProfile && !showMessages && activeCollection === 'home' ? ' sidebar-nav__item--active' : ''}`}
            onClick={() => selectCollection('home')}
            title="Home"
            type="button"
          >
            <Icon name="home" size={19} />
            <span>Home</span>
          </button>
          <button
            className={`sidebar-nav__item${!showProfile && !showMessages && activeCollection === 'library' ? ' sidebar-nav__item--active' : ''}`}
            onClick={() => selectCollection('library')}
            title="Library"
            type="button"
          >
            <Icon name="library" size={19} />
            <span>Library</span>
            <span className="nav-count">{libraryPaged ? libraryTotal : songs.length}</span>
          </button>
          <button
            className={`sidebar-nav__item${!showProfile && !showMessages && activeCollection === 'liked' ? ' sidebar-nav__item--active' : ''}`}
            onClick={() => selectCollection('liked')}
            type="button"
            aria-label="Liked songs"
          >
            <Icon name="heart" size={18} />
            <span aria-hidden="true">
              <span className="nav-label__full">Liked songs</span>
              <span className="nav-label__short">Liked</span>
            </span>
            <span className="nav-count">{likedSongs.length}</span>
          </button>
          <button
            className={`sidebar-nav__item${!showProfile && !showMessages && activeCollection === 'radio' ? ' sidebar-nav__item--active' : ''}`}
            onClick={() => selectCollection('radio')}
            title="Radio"
            type="button"
          >
            <Icon name="radio" size={18} />
            <span>Radio</span>
          </button>
          <button
            className={`sidebar-nav__item${!showProfile && !showMessages && activeCollection === 'recap' ? ' sidebar-nav__item--active' : ''}`}
            onClick={() => selectCollection('recap')}
            title="Year in review"
            type="button"
          >
            <Icon name="recap" size={18} />
            <span>Year in review</span>
          </button>
          <button
            className={`sidebar-nav__item${showMessages ? ' sidebar-nav__item--active' : ''}`}
            onClick={onSelectMessages}
            type="button"
            aria-label="Messages"
            title="Messages"
          >
            <Icon name="message" size={19} />
            <span>Messages</span>
            {messageUnread > 0 && <span className="nav-count nav-count--unread">{messageUnread}</span>}
          </button>

          <div className="sidebar-section">
            <div className="sidebar-section__head">
              <span className="sidebar-section__label">Playlists</span>
              <div className="sidebar-section__actions">
                <label
                  className="icon-button sidebar-section__action"
                  title="Import a playlist file"
                >
                  <Icon name="upload" size={15} />
                  <span className="sr-only">Import a playlist file</span>
                  <input
                    accept=".json,.txt,.csv,.m3u,.m3u8,.pls,application/json,text/plain,text/csv,audio/x-mpegurl,audio/mpegurl,application/pls+xml"
                    aria-label="Import a playlist file"
                    className="sr-only"
                    onChange={(event) => {
                      const file = event.target.files?.[0]
                      event.target.value = ''
                      if (file) void onImportPlaylist(file)
                    }}
                    type="file"
                  />
                </label>
                <button
                  className="icon-button sidebar-section__action"
                  type="button"
                  aria-label="New playlist"
                  title="New playlist"
                  onClick={() => setShowPlaylistForm(true)}
                >
                  <Icon name="plus" size={15} />
                </button>
              </div>
            </div>
            <div className="sidebar-playlists" role="group" aria-label="Playlists">
              {playlists.map((playlist) => (
                <button
                  className={`sidebar-nav__item sidebar-nav__playlist${!showProfile && !showMessages && activeCollection === playlist.id ? ' sidebar-nav__item--active' : ''}`}
                  key={playlist.id}
                  onClick={() => selectCollection(playlist.id)}
                  type="button"
                  title={playlist.name}
                >
                  <span className="playlist-badge" aria-hidden="true">
                    <PlaylistCover
                      accessToken={tokens.accessToken}
                      hasCover={playlist.hasCover ?? false}
                      playlistId={playlist.id}
                      revision={Date.parse(playlist.updatedAt)}
                      size="sm"
                    />
                  </span>
                  <span>{playlist.name}</span>
                  {offline.playlistIds.has(playlist.id) && (
                    <span className="sidebar-nav__offline" title="Available offline">
                      <Icon name="download" size={12} />
                    </span>
                  )}
                  {playlist.isShared && (
                    <span
                      className="sidebar-nav__shared"
                      title={`Shared by ${playlist.ownerUsername ?? 'another user'}`}
                    >
                      <Icon name="users" size={12} />
                    </span>
                  )}
                  <span className="nav-count">{playlist.songCount}</span>
                </button>
              ))}
              {playlists.length === 0 && (
                <p className="sidebar-playlists__empty">No playlists yet</p>
              )}
            </div>
          </div>

          {smartPlaylists.length > 0 && (
            <div className={`sidebar-section${smartPlaylistsHidden ? ' sidebar-section--collapsed' : ''}`}>
              <div className="sidebar-section__head">
                <span className="sidebar-section__label">Smart playlists</span>
                <div className="sidebar-section__actions">
                  <button
                    className="icon-button sidebar-section__action"
                    type="button"
                    aria-label={smartPlaylistsHidden ? 'Show smart playlists' : 'Hide smart playlists'}
                    aria-expanded={!smartPlaylistsHidden}
                    title={smartPlaylistsHidden ? 'Show smart playlists' : 'Hide smart playlists'}
                    onClick={() => setSmartPlaylistsHidden((hidden) => !hidden)}
                  >
                    <Icon name={smartPlaylistsHidden ? 'chevronDown' : 'chevronUp'} size={14} />
                  </button>
                  <button
                    className="icon-button sidebar-section__action"
                    type="button"
                    aria-label="New smart playlist"
                    title="New smart playlist"
                    onClick={() => setSmartEditor({ summary: null })}
                  >
                    <Icon name="plus" size={13} />
                  </button>
                </div>
              </div>
              {!smartPlaylistsHidden && (
                <div className="sidebar-playlists" role="group" aria-label="Smart playlists">
                  {smartPlaylists.map((smart) => (
                    <button
                      className={`sidebar-nav__item sidebar-nav__playlist${!showProfile && !showMessages && activeCollection === `${smartCollectionPrefix}${smart.id}` ? ' sidebar-nav__item--active' : ''}`}
                      key={smart.id}
                      onClick={() => selectCollection(`${smartCollectionPrefix}${smart.id}`)}
                      title={smart.description}
                      type="button"
                    >
                      <span className="playlist-badge" aria-hidden="true">
                        <Icon name={smartPlaylistIcon(smart.custom ? 'custom' : smart.id)} size={14} />
                      </span>
                      <span>{smart.name}</span>
                      <span className="nav-count">{smart.songCount}</span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          )}

          {pendingSharedPlaylists.length > 0 && (
            <div className="sidebar-section">
              <div className="sidebar-section__head">
                <span className="sidebar-section__label">From your synced server</span>
              </div>
              <div className="sidebar-playlists" role="group" aria-label="From your synced server">
                {pendingSharedPlaylists.map((item) => (
                  <button
                    className={`sidebar-nav__item sidebar-nav__playlist${sharedDialogOpen && sharedDialogId === item.id ? ' sidebar-nav__item--active' : ''}`}
                    key={item.id}
                    onClick={() => void openSharedPlaylist(item.id)}
                    title={`${item.peerName} · ${item.availableSongCount} of ${item.songCount} songs`}
                    type="button"
                  >
                    <span className="playlist-badge" aria-hidden="true">
                      <Icon name="music" size={14} />
                    </span>
                    <span>{item.name}</span>
                    {item.imported && (
                      <span className="sidebar-nav__shared" title="Added to your playlists">
                        <Icon name="check" size={12} />
                      </span>
                    )}
                    <span className="nav-count">{item.songCount}</span>
                  </button>
                ))}
              </div>
            </div>
          )}

          <button className="icon-button mobile-signout" type="button" onClick={() => void signOutWithPartyLeave()} aria-label="Sign out">
            <Icon name="signout" size={17} />
          </button>
        </nav>

        <div className="sidebar-bottom">
          <div className="sidebar-profile">
            <button
              className="sidebar-profile__open"
              type="button"
              onClick={onOpenProfile}
              aria-label={`Open ${tokens.username}'s profile`}
              title="Open profile"
            >
              <Avatar
                accessToken={tokens.accessToken}
                hasAvatar={profile?.hasAvatar}
                name={tokens.username}
                size={30}
                userId={tokens.userId}
              />
              <span className="sidebar-profile__text">
                <strong>{tokens.username}</strong>
                <small>{isAdmin ? 'Administrator' : 'User'}</small>
              </span>
            </button>
            <button className="icon-button sidebar-signout" type="button" onClick={() => void signOutWithPartyLeave()} aria-label="Sign out" title="Sign out">
              <Icon name="signout" size={17} />
            </button>
          </div>
        </div>
      </aside>

      <main className="main-content" ref={mainScrollRef}>
        <header
          className="topbar"
          {...(desktopShell ? { 'data-tauri-drag-region': 'deep' } : {})}
          onMouseDown={startWindowDrag}
        >
          <div
            className="topbar-actions"
            {...(desktopShell ? { 'data-tauri-drag-region': 'deep' } : {})}
            onMouseDown={startWindowDrag}
          >
            {desktopShell && (
              <button
                className="icon-button topbar-sidebar"
                type="button"
                onClick={toggleSidebar}
                aria-label={sidebarRail ? 'Expand the menu' : 'Collapse the menu'}
                aria-pressed={sidebarRail}
                title={sidebarRail ? 'Expand the menu' : 'Collapse the menu'}
              >
                <Icon name="sidebar" size={17} />
              </button>
            )}
            {!showProfile && activeCollection !== 'radio' && !(phoneWindow && showHome) && (
              <div className="search-shell">
                <label className="search-field">
                  <Icon name="search" size={16} />
                  <input
                    aria-label="Search your library and accounts"
                    onBlur={(event) => {
                      const next = event.relatedTarget
                      if (next instanceof Node
                        && event.currentTarget.closest('.search-shell')?.contains(next)) {
                        return
                      }
                      window.setTimeout(() => setAccountResultsOpen(false), 0)
                    }}
                    onChange={(event) => handleSearchInput(event.target.value, true)}
                    onFocus={() => setAccountResultsOpen(query.trim().length >= 2)}
                    onKeyDown={(event) => {
                      if (event.key === 'Escape') setAccountResultsOpen(false)
                    }}
                    placeholder="Search songs, artists, albums, accounts"
                    type="search"
                    value={query}
                  />
                  {query && (
                    <button
                      className="search-field__clear"
                      type="button"
                      aria-label="Clear search"
                      onClick={clearSearch}
                    >
                      <Icon name="close" size={13} />
                    </button>
                  )}
                </label>
                {accountResultsOpen
                  && query.trim().length >= 2
                  && (accountResults.length > 0 || artistResults.length > 0 || accountSearchError) && (
                  <div
                    className="search-accounts"
                    role="listbox"
                    aria-label="Accounts and artists"
                    onMouseDown={(event) => event.preventDefault()}
                  >
                    {accountResults.length > 0 && (
                      <p className="search-accounts__title">Accounts</p>
                    )}
                    {accountResults.map((account) => (
                      <button
                        key={account.userId}
                        className="search-account"
                        type="button"
                        role="option"
                        aria-selected={false}
                        onClick={() => openSearchAccount(account)}
                      >
                        <Avatar
                          accessToken={tokens.accessToken}
                          hasAvatar={account.hasAvatar}
                          name={account.username}
                          size={28}
                          userId={account.userId}
                        />
                        <span className="search-account__text">
                          <span className="search-account__name">{account.username}</span>
                          <span className="search-account__meta">
                            {account.role === 'admin' ? 'Administrator' : 'Account'}
                          </span>
                        </span>
                        {account.isOnline && (
                          <span
                            className="search-account__online"
                            title="Online"
                            aria-label="Online"
                          />
                        )}
                      </button>
                    ))}
                    {artistResults.length > 0 && (
                      <p className="search-accounts__title">Artists</p>
                    )}
                    {artistResults.map((artist) => (
                      <button
                        key={artist.name}
                        className="search-account"
                        type="button"
                        role="option"
                        aria-selected={false}
                        onClick={() => openSearchArtist(artist)}
                      >
                        <span className="search-artist__art" aria-hidden="true">
                          {artist.pictureUrl && /^https?:\/\//i.test(artist.pictureUrl)
                            ? <img src={artist.pictureUrl} alt="" loading="lazy" />
                            : <Icon name="music" size={14} />}
                        </span>
                        <span className="search-account__text">
                          <span className="search-account__name">{artist.name}</span>
                          <span
                            className="search-account__meta"
                            title={formatCompactPopularity(artist.popularity)
                              ? 'Combined Deezer track popularity'
                              : undefined}
                          >
                            Artist · {artist.songCount} {artist.songCount === 1 ? 'song' : 'songs'}
                            {formatCompactPopularity(artist.popularity)
                              ? ` · ${formatCompactPopularity(artist.popularity)}`
                              : ''}
                          </span>
                        </span>
                      </button>
                    ))}
                    {accountSearchError && (
                      <p className="search-accounts__error" role="alert">{accountSearchError}</p>
                    )}
                  </div>
                )}
              </div>
            )}
            <div className="topbar-right">
              {!showProfile && (
                <button
                  className="topbar-button"
                  type="button"
                  onClick={openImportDialog}
                  disabled={importsBlocked}
                  title={metadataRunning
                    ? 'Wait for the metadata update to finish'
                    : 'Add new songs'}
                >
                  <Icon name="plus" size={15} />
                  <span>Add new songs</span>
                </button>
              )}
              {!showProfile && (
                <button
                  className="icon-button"
                  type="button"
                  onClick={onRefresh}
                  disabled={loading}
                  aria-label="Refresh"
                  title="Refresh library"
                >
                  <Icon name="refresh" size={16} />
                </button>
              )}
              <button
                className={`icon-button${showActivity ? ' icon-button--active' : ''}`}
                type="button"
                onClick={() => setShowActivity((value) => !value)}
                aria-label={showActivity ? 'Hide friends' : 'Show friends'}
                aria-pressed={showActivity}
                title={showActivity ? 'Hide friends' : 'Show friends'}
              >
                <Icon name="users" size={16} />
              </button>
              <div className="topbar-notifications" ref={releasesRef}>
                <button
                  className={`icon-button${releasesOpen ? ' icon-button--active' : ''}`}
                  type="button"
                  onClick={() => {
                    const next = !releasesOpen
                    setReleasesOpen(next)
                    // Opening the bell is what marks the albums as seen.
                    if (next) releases.markSeen()
                  }}
                  aria-label={notificationCount > 0
                    ? pendingSharedPlaylists.length > 0
                      ? `Notifications: ${notificationCount} new`
                      : `New releases: ${notificationCount} unread`
                    : 'New releases'}
                  aria-expanded={releasesOpen}
                  aria-haspopup="dialog"
                  aria-controls="releases-popover"
                  title="New albums from artists you play"
                >
                  <Icon name="bell" size={17} />
                  {notificationCount > 0 && (
                    <span className="topbar-notifications__badge" aria-hidden="true">
                      {notificationCount > 9 ? '9+' : notificationCount}
                    </span>
                  )}
                </button>
                {releasesOpen && (
                  <section
                    className="releases-popover"
                    id="releases-popover"
                    role="dialog"
                    aria-label="New releases"
                  >
                    <header className="releases-popover__head">
                      <strong>New releases</strong>
                      <span>Albums from artists you play</span>
                    </header>
                    {pendingSharedPlaylists.length > 0 && (
                      <section className="shared-playlists" aria-labelledby="shared-playlists-title">
                        <header className="shared-playlists__head">
                          <strong id="shared-playlists-title">From your synced server</strong>
                          <span>
                            {`${pendingSharedPlaylists.length} playlist${pendingSharedPlaylists.length === 1 ? '' : 's'} waiting for you`}
                          </span>
                        </header>
                        <button
                          className="primary-button"
                          type="button"
                          onClick={() => void openSharedPlaylist(null)}
                        >
                          Review playlists
                        </button>
                      </section>
                    )}
                    {releases.loading && releases.releases.length === 0 ? (
                      <p className="releases-popover__note" role="status">
                        Checking for new albums…
                      </p>
                    ) : releases.releases.length === 0 ? (
                      <p className="releases-popover__note">
                        No new albums right now. The server checks once a day.
                      </p>
                    ) : (
                      <ul className="releases-popover__list">
                        {releases.releases.map((release) => (
                          <li key={`${release.artist}-${release.album}`}>
                            {release.coverUrl
                              ? (
                                <img
                                  className="releases-popover__cover"
                                  src={release.coverUrl}
                                  alt=""
                                  loading="lazy"
                                />
                              )
                              : (
                                <span className="releases-popover__cover releases-popover__cover--empty">
                                  <Icon name="music" size={16} />
                                </span>
                              )}
                            <div className="releases-popover__text">
                              <strong>{release.album}</strong>
                              <span>
                                {release.artist} · {release.recordType === 'ep' ? 'EP' : 'Album'}
                                {release.releaseDate
                                  ? ` · ${formatReleaseDate(release.releaseDate)}`
                                  : ''}
                              </span>
                            </div>
                            {release.url && /^https?:\/\//i.test(release.url) && (
                              <a
                                className="releases-popover__link"
                                href={release.url}
                                target="_blank"
                                rel="noreferrer"
                              >
                                Open
                              </a>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}
                  </section>
                )}
              </div>
              {desktopShell && desktopUpdate.phase !== 'unsupported' && (
                <button
                  className={`icon-button topbar-update${desktopUpdate.phase === 'available' ? ' topbar-update--available' : ''}`}
                  type="button"
                  onClick={() => void handleDesktopUpdate()}
                  disabled={
                    desktopUpdate.phase === 'checking'
                    || desktopUpdate.phase === 'installing'
                  }
                  aria-label={desktopUpdate.phase === 'available' ? 'Install update' : 'Check for updates'}
                  title={desktopUpdateTitle}
                >
                  {desktopUpdate.phase === 'checking' || desktopUpdate.phase === 'installing'
                    ? <span className="topbar-update__spinner" aria-hidden="true" />
                    : <Icon name="update" size={16} />}
                </button>
              )}
              <button
                className={`icon-button topbar-party${partySession.party ? ' icon-button--active' : ''}`}
                type="button"
                onClick={() => {
                  // An old "party ended" notice belongs to the last session, not
                  // to the dialog the user is about to reopen.
                  partySession.clearNotice()
                  setShowParty(true)
                }}
                aria-label={partySession.party
                  ? `Listening party ${partySession.party.code}`
                  : 'Host or join a listening party'}
                title={partySession.party
                  ? `Listening party ${partySession.party.code}`
                  : 'Host or join a listening party'}
              >
                <Icon name="party" size={17} />
              </button>
              <button
                className="icon-button topbar-theme"
                type="button"
                onClick={onToggleTheme}
                aria-label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
                title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
              >
                <Icon name={theme === 'dark' ? 'sun' : 'moon'} size={17} />
              </button>
              <button
                className="topbar-avatar"
                type="button"
                onClick={onOpenProfile}
                aria-label="Open profile"
                title="Open profile"
              >
                <Avatar
                  accessToken={tokens.accessToken}
                  hasAvatar={profile?.hasAvatar}
                  name={tokens.username}
                  size={30}
                  userId={tokens.userId}
                />
              </button>
            </div>
          </div>
        </header>

        {hasActivity && (
          <ActivityCenter
            analysisJob={analysisJob}
            serverUpdating={serverUpdating}
            metadataJob={metadataJob}
            metadataNotice={metadataNotice}
            metadataVisible={metadataLookupVisible}
            matchCount={metadataMatches.length}
            onCancelAnalysis={() => void cancelAnalysis()}
            onShowMatches={() => setShowMetadataMatches(true)}
          />
        )}

        {offlineMode && (
          <div className="notice notice--offline" role="status">
            <span>
              You are offline. Showing the playlists downloaded on this device;
              reconnect to load the rest of the library.
            </span>
            <button className="text-button" type="button" onClick={onRefresh}>
              Try again
            </button>
          </div>
        )}

        <div className={`content-wrap${showMessages ? ' content-wrap--messages' : ''}`}>
          {showMessages ? (
            <Suspense fallback={null}>
            <MessagesView
              key={messagePeer?.userId ?? 'messages'}
              accessToken={tokens.accessToken}
              withAccessToken={withAccessToken}
              currentUserId={tokens.userId}
              onPlaySong={partyPlaySong}
              onOpenArtist={openArtist}
              onOpenAlbum={openAlbumFor}
              onConversationRead={onMessagesRead}
              initialPerson={messagePeer}
              onOpenUser={(person) => setSelectedUser({ userId: person.userId, username: person.username })}
              onPlaylistCopied={onPlaylistCopied}
              revision={messageRevision}
              onMessageSent={() => setMessageRevision((value) => value + 1)}
            />
            </Suspense>
          ) : showProfile ? (
            <Suspense fallback={null}>
            <ProfilePage
              key={profile?.userId ?? 'loading'}
              accessToken={tokens.accessToken}
              error={profileError}
              loading={profileLoading}
              notice={profileNotice}
              onChangePassword={onChangePassword}
              onUpdateEmail={onUpdateEmail}
              onUploadAvatar={onUploadAvatar}
              onRemoveAvatar={onRemoveAvatar}
              onDeleteAccount={onDeleteAccount}
              withAccessToken={withAccessToken}
              onUpdateRunning={setServerUpdating}
              profile={profile}
              onRefresh={onRefresh}
              onLibraryChanged={onLibraryChanged}
              onGenreLookupStatus={handleMetadataStatus}
              onAnalysisStatus={setAnalysisJob}
              onLogout={() => void signOutWithPartyLeave()}
              showKeybinds={desktopShell}
              showEqualizer={desktopShell}
            />
            </Suspense>
          ) : showHome ? (
            <>
              {phoneWindow && (
                <div className={`mobile-search${query.trim() ? ' mobile-search--active' : ''}`}>
                  <label className="search-field">
                    <Icon name="search" size={16} />
                    <input
                      aria-label="Search your library and accounts"
                      onChange={(event) => handleSearchInput(event.target.value, false)}
                      onFocus={() => setAccountResultsOpen(query.trim().length >= 2)}
                      onKeyDown={(event) => {
                        if (event.key === 'Escape') {
                          setAccountResultsOpen(false)
                          event.currentTarget.blur()
                        }
                      }}
                      placeholder="Search songs, artists, albums, accounts"
                      ref={mobileSearchInputRef}
                      type="search"
                      value={query}
                    />
                    {query && (
                      <button
                        className="search-field__clear"
                        type="button"
                        aria-label="Clear search"
                        onClick={clearSearch}
                      >
                        <Icon name="close" size={13} />
                      </button>
                    )}
                  </label>
                  {query.trim() && (
                    <button
                      className="mobile-search__cancel"
                      type="button"
                      onClick={() => {
                        clearSearch()
                        mobileSearchInputRef.current?.blur()
                      }}
                    >
                      Cancel
                    </button>
                  )}
                </div>
              )}
              {phoneWindow && query.trim() ? (
                <div className="mobile-search-results">
                  {accountResults.length > 0 && (
                    <section className="mobile-search-group" aria-label="Accounts">
                      <p className="mobile-search-group__title">Accounts</p>
                      <div className="mobile-search-accounts">
                        {accountResults.map((account) => (
                          <button
                            key={account.userId}
                            className="search-account"
                            type="button"
                            onClick={() => openSearchAccount(account)}
                          >
                            <Avatar
                              accessToken={tokens.accessToken}
                              hasAvatar={account.hasAvatar}
                              name={account.username}
                              size={28}
                              userId={account.userId}
                            />
                            <span className="search-account__text">
                              <span className="search-account__name">{account.username}</span>
                              <span className="search-account__meta">
                                {account.role === 'admin' ? 'Administrator' : 'Account'}
                              </span>
                            </span>
                          </button>
                        ))}
                      </div>
                    </section>
                  )}
                  {artistResults.length > 0 && (
                    <section className="mobile-search-group" aria-label="Artists">
                      <p className="mobile-search-group__title">Artists</p>
                      <div className="mobile-search-accounts">
                        {artistResults.map((artist) => (
                          <button
                            key={artist.name}
                            className="search-account"
                            type="button"
                            onClick={() => openSearchArtist(artist)}
                          >
                            <span className="search-artist__art" aria-hidden="true">
                              {artist.pictureUrl && /^https?:\/\//i.test(artist.pictureUrl)
                                ? <img src={artist.pictureUrl} alt="" loading="lazy" />
                                : <Icon name="music" size={14} />}
                            </span>
                            <span className="search-account__text">
                              <span className="search-account__name">{artist.name}</span>
                              <span
                                className="search-account__meta"
                                title={formatCompactPopularity(artist.popularity)
                                  ? 'Combined Deezer track popularity'
                                  : undefined}
                              >
                                Artist · {artist.songCount} {artist.songCount === 1 ? 'song' : 'songs'}
                                {formatCompactPopularity(artist.popularity)
                                  ? ` · ${formatCompactPopularity(artist.popularity)}`
                                  : ''}
                              </span>
                            </span>
                          </button>
                        ))}
                      </div>
                    </section>
                  )}
                  {accountSearchError && (
                    <p className="search-accounts__error" role="alert">{accountSearchError}</p>
                  )}
                  {filteredSongs.length > 0 ? (
                    <ul className="mobile-search-songs" aria-label="Songs">
                      {filteredSongs.slice(0, 80).map((song) => (
                        <li key={song.id}>
                          <button
                            className="mobile-search-song"
                            type="button"
                            // One song only: the radio continues from it instead of
                            // replaying the other search matches.
                            onClick={() => partyPlaySong(song, [song], 'Search', 0)}
                          >
                            <CoverArt song={song} accessToken={tokens.accessToken} size="sm" />
                            <span className="mobile-search-song__text">
                              <strong>{song.title}</strong>
                              <span>
                                {song.artist || 'Unknown artist'}
                                {song.album ? ` · ${song.album}` : ''}
                                {formatCompactPopularity(song.externalPopularity)
                                  ? ` · ${formatCompactPopularity(song.externalPopularity)}`
                                  : ''}
                              </span>
                            </span>
                            <Icon name="play" size={14} />
                          </button>
                        </li>
                      ))}
                    </ul>
                  ) : (
                    <p className="mobile-search-empty">No songs match “{query.trim()}”.</p>
                  )}
                </div>
              ) : (
                <HomeView
                  accessToken={tokens.accessToken}
                  username={tokens.username}
                  data={homeData}
                  error={homeError}
                  filters={homeFilters}
                  libraryLoading={loading}
                  loading={homeLoading}
                  notice={homeNotice}
                  onFiltersChange={onHomeFiltersChange}
                  onRefreshPicks={onRefreshHome}
                  onRecommendationFeedback={onRecommendationFeedback}
                  onPlaySong={partyPlaySong}
                  onShufflePlay={onShufflePlay}
                  onPlayNextInQueue={(song) => changePartyQueue(song, 'next')}
                  onAddToQueue={(song) => changePartyQueue(song, 'end')}
                  onSimilarSongs={(song) => setSimilarSeed(song)}
                  onShareSong={(song) => setShareTarget({ kind: 'song', song })}
                  onShareAlbum={(album) => setShareTarget({
                    kind: 'album',
                    album: album.album,
                    artist: album.artist,
                    cover: album.cover ?? album.songs[0] ?? null,
                    coverUrl: null,
                    deezerUrl: null,
                  })}
                  likedSongIds={new Set(likedSongs.map((song) => song.id))}
                  onToggleLike={onToggleLike}
                  ratings={ratings}
                  onRateSong={onRateSong}
                  playlists={playlists}
                  smartPlaylists={smartPlaylists}
                  onOpenPlaylist={(playlistId) => onSelectCollection(playlistId)}
                  onOpenSmartPlaylist={(smartId) => onSelectCollection(`${smartCollectionPrefix}${smartId}`)}
                  onAddToPlaylist={addToPlaylistWithSync}
                  onOpenArtist={openArtist}
                  playbackBusy={playbackBusy}
                  currentSongId={currentSong?.id ?? null}
                  isPlaying={isPlaying}
                  songs={songs}
                />
              )}
            </>
          ) : activeCollection === 'radio' ? (
            <Suspense fallback={null}>
            <RadioPage
              withAccessToken={withAccessToken}
              onPlayStation={onPlayRadio}
              playingStationId={playingRadioId}
              playbackBusy={playbackBusy}
            />
            </Suspense>
          ) : activeCollection === 'recap' ? (
            <Suspense fallback={null}>
            <RecapPage accessToken={tokens.accessToken} withAccessToken={withAccessToken} />
            </Suspense>
          ) : (
          <>
          <section className="collection-hero">
            <div className={`collection-hero__art${heroCoverEditable ? ' collection-hero__art--editable' : ''}`}>
              {activePlaylist ? (
                <PlaylistCover
                  accessToken={tokens.accessToken}
                  fallbackSong={collectionSongs[0]}
                  hasCover={activePlaylist.hasCover ?? false}
                  playlistId={activePlaylist.id}
                  revision={playlistCoverVersion + Date.parse(activePlaylist.updatedAt)}
                />
              ) : collectionCoverScope ? (
                <CollectionCover
                  accessToken={tokens.accessToken}
                  scope={collectionCoverScope}
                  hasCover={collectionCovers[collectionCoverScope].hasCover}
                  revision={collectionCoverVersion + collectionCovers[collectionCoverScope].updatedAt}
                  fallback={collectionCoverScope === 'liked' ? (
                    <div className="collection-hero__tile collection-hero__tile--liked" aria-hidden="true">
                      <Icon name="heart" size={38} />
                    </div>
                  ) : (
                    <div className="collection-hero__tile" aria-hidden="true">
                      <Icon name="music" size={38} />
                    </div>
                  )}
                />
              ) : smartId ? (
                <div className="collection-hero__tile" aria-hidden="true">
                  <Icon name={smartPlaylistIcon(smartId)} size={38} />
                </div>
              ) : null}
              {heroCoverEditable && (
                <>
                  <button
                    className="collection-hero__cover-edit"
                    type="button"
                    disabled={coverUploading}
                    onClick={() => (activePlaylist ? coverInputRef : collectionCoverInputRef).current?.click()}
                    aria-label={activePlaylist
                      ? 'Change playlist cover'
                      : `Change ${collectionCoverScope === 'liked' ? 'liked songs' : 'library'} cover`}
                    title="Change cover"
                  >
                    <Icon name="upload" size={16} />
                    <span>{coverUploading ? 'Saving…' : 'Change cover'}</span>
                  </button>
                  {heroHasCover && (
                    <button
                      className="collection-hero__cover-remove"
                      type="button"
                      disabled={coverUploading}
                      onClick={() => {
                        if (activePlaylist) {
                          void onRemovePlaylistCover(activePlaylist.id)
                        } else if (collectionCoverScope) {
                          void removeCollectionCover(collectionCoverScope)
                        }
                      }}
                      aria-label={activePlaylist
                        ? 'Remove playlist cover'
                        : `Remove ${collectionCoverScope === 'liked' ? 'liked songs' : 'library'} cover`}
                      title="Remove cover"
                    >
                      <Icon name="close" size={13} />
                    </button>
                  )}
                </>
              )}
              {activePlaylist ? (
                <input
                  accept="image/png,image/jpeg,image/webp,image/gif"
                  aria-label="Playlist cover image"
                  hidden
                  onChange={(event) => void submitPlaylistCover(event)}
                  ref={coverInputRef}
                  type="file"
                />
              ) : collectionCoverScope && canEditCollectionCover ? (
                <input
                  accept="image/png,image/jpeg,image/webp,image/gif"
                  aria-label={`${collectionCoverScope === 'liked' ? 'Liked songs' : 'Library'} cover image`}
                  hidden
                  onChange={(event) => void submitCollectionCover(event, collectionCoverScope)}
                  ref={collectionCoverInputRef}
                  type="file"
                />
              ) : null}
            </div>
            <div className="collection-hero__body">
              <span className="collection-hero__kind">
                {activeSmart || smartId
                  ? 'Smart playlist'
                  : activePlaylist
                    ? playlistIsOwned ? 'Playlist' : 'Shared playlist'
                    : activeCollection === 'liked' ? 'Collection' : 'Library'}
              </span>
              <h1 id="songs-heading">{collectionTitle}</h1>
              <p className="collection-hero__meta">
                {activeCollection === 'library' ? (
                  <>
                    <span>Songs on this server.</span>
                    <span className="meta-dot" aria-hidden="true">·</span>
                    <span>
                      {(libraryPaged ? libraryTotal : collectionSongs.length)}{' '}
                      {(libraryPaged ? libraryTotal : collectionSongs.length) === 1 ? 'song' : 'songs'}
                    </span>
                  </>
                ) : activePlaylist ? (
                  <>
                    {activePlaylist.isShared && (
                      <>
                        <span>Shared by {activePlaylist.ownerUsername ?? 'another user'}</span>
                        <span className="meta-dot" aria-hidden="true">·</span>
                      </>
                    )}
                    {playlistIsOwned && !activePlaylistIsPublic && (
                      <>
                        <span>Private</span>
                        <span className="meta-dot" aria-hidden="true">·</span>
                      </>
                    )}
                    <span>
                      {collectionSongs.length} {collectionSongs.length === 1 ? 'song' : 'songs'} ·{' '}
                      {playlistLoading
                        ? 'Loading duration…'
                        : playlistHasUnknownDuration
                          ? 'Duration unavailable'
                          : `${formatPlaylistDuration(playlistDurationSeconds)} total play time`}
                    </span>
                  </>
                ) : activeSmart || smartId ? (
                  <>
                    <span>{smartName}</span>
                    <span className="meta-dot" aria-hidden="true">·</span>
                    <span>
                      {playlistLoading
                        ? 'Loading…'
                        : `${collectionSongs.length} ${collectionSongs.length === 1 ? 'song' : 'songs'}`}
                    </span>
                    {(activeSmart?.description ?? smartSummary?.description) && (
                      <>
                        <span className="meta-dot" aria-hidden="true">·</span>
                        <span>{activeSmart?.description ?? smartSummary?.description}</span>
                      </>
                    )}
                  </>
                ) : (
                  `${collectionSongs.length} ${collectionSongs.length === 1 ? 'song' : 'songs'} in this collection.`
                )}
              </p>
              <div className="collection-hero__actions">
                {/* The Library is click-to-play: one song starts the recommendation
                    radio, so a whole-collection button here would queue thousands
                    of rows. Liked songs and computed smart playlists are just as
                    large, so their Play and Shuffle pick one track and let the
                    radio fill the tail instead of queueing every song. Hand-picked
                    playlists keep their own Play and Shuffle actions. */}
                {activeCollection !== 'library' && (
                  <>
                    <button
                      className="hero-action hero-action--primary"
                      type="button"
                      aria-label="Play all"
                      disabled={orderedCollectionSongs.length === 0 || playbackBusy}
                      onClick={() => {
                        const first = orderedCollectionSongs[0]
                        if (!first) return
                        if (activeCollection === 'liked' || smartId) {
                          partyPlaySong(first, [first], collectionQueueName, 0, orderedCollectionSongs)
                          return
                        }
                        partyPlaySong(first, orderedCollectionSongs, collectionQueueName, 0)
                      }}
                    >
                      <Icon name="play" size={15} />
                      <span>Play</span>
                    </button>
                    <button
                      className="hero-action"
                      type="button"
                      aria-label="Shuffle all"
                      disabled={orderedCollectionSongs.length === 0 || playbackBusy}
                      onClick={() => {
                        if (orderedCollectionSongs.length === 0) return
                        if (activeCollection === 'liked' || smartId) {
                          const shuffled = shuffleSongs(orderedCollectionSongs)
                          const picked = shuffled[0]
                          if (!picked) return
                          partyPlaySong(picked, [picked], collectionQueueName, 0, shuffled)
                          return
                        }
                        onShufflePlay(orderedCollectionSongs, collectionQueueName)
                      }}
                    >
                      <Icon name="shuffle" size={15} />
                      <span>Shuffle</span>
                    </button>
                  </>
                )}
                {(smartSummary?.custom || activeSmart?.custom) && (() => {
                  const customSmart = smartSummary?.custom ? smartSummary : activeSmart!
                  return (
                    <button
                      className="hero-action"
                      type="button"
                      onClick={() => setSmartEditor({ summary: customSmart })}
                    >
                      <Icon name="pencil" size={15} />
                      <span>Edit</span>
                    </button>
                  )
                })()}
                {activePlaylist && playlistIsOwned && (
                  <button
                    className="hero-action"
                    type="button"
                    onClick={() => setShareTarget({
                      kind: 'playlist',
                      playlist: activePlaylist,
                      cover: orderedCollectionSongs[0] ?? collectionSongs[0] ?? null,
                    })}
                  >
                    <Icon name="share" size={15} />
                    <span>Share</span>
                  </button>
                )}
                {activePlaylist && offlineDownloadsSupported() && (
                  <button
                    className="hero-action"
                    type="button"
                    disabled={playlistOfflineProgress !== null
                      || (!playlistIsOffline
                        && (playlistLoading
                          || !selectedPlaylist
                          || selectedPlaylist.id !== activePlaylist.id))}
                    onClick={togglePlaylistDownload}
                    title={playlistIsOffline
                      ? 'Remove the downloaded copy from this device'
                      : 'Keep this playlist on this device'}
                  >
                    <Icon name={playlistIsOffline ? 'check' : 'download'} size={15} />
                    <span>
                      {playlistOfflineProgress
                        ? `Downloading ${playlistOfflineProgress.done}/${playlistOfflineProgress.total}`
                        : playlistIsOffline ? 'Downloaded' : 'Download'}
                    </span>
                  </button>
                )}
                {activePlaylist && canEditActivePlaylist && (
                  <button
                    className="hero-action"
                    type="button"
                    disabled={playlistLoading}
                    onClick={() => {
                      setAddSongQuery('')
                      setSelectedAddSongIds(new Set())
                      setAddSongLimit(40)
                      setShowAddSongDialog(true)
                    }}
                  >
                    <Icon name="plus" size={15} />
                    <span>Add song</span>
                  </button>
                )}
                {activePlaylist && (
                  // Management actions live behind one overflow menu. As loose
                  // buttons they filled a second row on desktop as soon as a
                  // playlist was downloaded and editable.
                  <details className="hero-more" data-menu>
                    <summary
                      className="hero-action hero-action--icon"
                      aria-label="More playlist actions"
                      title="More actions"
                    >
                      <Icon name="more" size={16} />
                    </summary>
                    <div className="hero-more__menu" role="menu" aria-label="Playlist actions">
                      {playlistIsOwned && (
                        <button
                          className="hero-more__item"
                          type="button"
                          role="menuitem"
                          onClick={(event) => {
                            event.currentTarget.closest('details')?.removeAttribute('open')
                            onSetPlaylistVisibility(activePlaylist.id, !activePlaylistIsPublic)
                          }}
                        >
                          <Icon name={activePlaylistIsPublic ? 'lock' : 'globe'} size={15} />
                          <span>{activePlaylistIsPublic ? 'Make private' : 'Make public'}</span>
                        </button>
                      )}
                      {playlistIsOwned && (
                        <button
                          className="hero-more__item"
                          type="button"
                          role="menuitem"
                          onClick={(event) => {
                            event.currentTarget.closest('details')?.removeAttribute('open')
                            setMembersError('')
                            setMembersNotice('')
                            setShowMembers(true)
                          }}
                        >
                          <Icon name="users" size={15} />
                          <span>
                            People{playlistMembers.length > 1 ? ` (${playlistMembers.length})` : ''}
                          </span>
                        </button>
                      )}
                      {playlistIsOwned ? (
                        <button
                          className="hero-more__item hero-more__item--danger"
                          type="button"
                          role="menuitem"
                          onClick={(event) => {
                            event.currentTarget.closest('details')?.removeAttribute('open')
                            onDeletePlaylist(activePlaylist.id)
                          }}
                        >
                          <Icon name="trash" size={15} />
                          <span>Delete playlist</span>
                        </button>
                      ) : (
                        <button
                          className="hero-more__item hero-more__item--danger"
                          type="button"
                          role="menuitem"
                          onClick={(event) => {
                            event.currentTarget.closest('details')?.removeAttribute('open')
                            onLeavePlaylist(activePlaylist.id)
                          }}
                        >
                          <Icon name="signout" size={15} />
                          <span>Leave playlist</span>
                        </button>
                      )}
                    </div>
                  </details>
                )}
              </div>
              {offline.error && (
                <div className="notice notice--error" role="alert">
                  <span>{offline.error}</span>
                  <button className="text-button" type="button" onClick={offline.clearError}>
                    Dismiss
                  </button>
                </div>
              )}
            </div>
          </section>

          <section className="songs-section" aria-labelledby="songs-heading">
            {(error || actionError) && (
              <div className="notice notice--error" role="alert">
                <span>{actionError || error}</span>
                {error && <button className="text-button" type="button" onClick={onRefresh}>Try again</button>}
              </div>
            )}
            {playlistNotice && (
              <div className="notice" role="status">
                <span>{playlistNotice}</span>
                <button className="text-button" type="button" onClick={onDismissPlaylistNotice}>
                  Dismiss
                </button>
              </div>
            )}
            {pagedError && (
              <div className="notice notice--error" role="alert">
                <span>{pagedError}</span>
                <button
                  className="text-button"
                  type="button"
                  onClick={() => void fetchPagedLibrary(1, true)}
                >
                  Try again
                </button>
              </div>
            )}

            <div className="songs-table">
              <div className="songs-table__head">
                <span className="track-number">#</span>
                <button
                  className={`table-sort-button${sortField === 'title' ? ' table-sort-button--active' : ''}`}
                  type="button"
                  aria-label={`Sort by song title${sortField === 'title' ? ` (${sortDirection === 'asc' ? 'ascending' : 'descending'})` : ''}`}
                  aria-pressed={sortField === 'title'}
                  onClick={() => toggleSongSort('title')}
                >
                  Song{sortField === 'title' && <span aria-hidden="true">{sortDirection === 'asc' ? '↑' : '↓'}</span>}
                </button>
                <button
                  className={`table-sort-button album-column${sortField === 'album' ? ' table-sort-button--active' : ''}`}
                  type="button"
                  aria-label={`Sort by album${sortField === 'album' ? ` (${sortDirection === 'asc' ? 'ascending' : 'descending'})` : ''}`}
                  aria-pressed={sortField === 'album'}
                  onClick={() => toggleSongSort('album')}
                >
                  Album{sortField === 'album' && <span aria-hidden="true">{sortDirection === 'asc' ? '↑' : '↓'}</span>}
                </button>
                <span className="format-column">Format</span>
                <button
                  className={`table-sort-button date-column${sortField === 'added' ? ' table-sort-button--active' : ''}`}
                  type="button"
                  aria-label={`Sort by added date${sortField === 'added' ? ` (${sortDirection === 'asc' ? 'ascending' : 'descending'})` : ''}`}
                  aria-pressed={sortField === 'added'}
                  onClick={() => toggleSongSort('added')}
                >
                  Added{sortField === 'added' && <span aria-hidden="true">{sortDirection === 'asc' ? '↑' : '↓'}</span>}
                </button>
                <span className="duration-column">Time</span>
                <span className="actions-column" />
              </div>

              {(loading || (activePlaylist && playlistLoading) || (pagedQueryActive && pagedLoading && visibleSongs.length === 0)) ? (
                <div className="library-state" role="status">Loading your library…</div>
              ) : visibleSongs.length > 0 ? (
                visibleSongs.map((song, index) => {
                  const duration = typeof song.durationSeconds === 'number'
                    ? formatTime(song.durationSeconds)
                    : '—'
                  const byline = getSongByline(song, playlistFolderNames, libraryRoot)
                  const artistCredits = splitArtistCredit(song.artist)
                  const fileSize = formatFileSize(song.sizeBytes)
                  const isCurrentTrack = currentSong?.id === song.id
                  const playThisRow = () => {
                    playSongFromMenu(song)
                  }
                  return (
                  <SwipeableSongRow
                    key={song.id}
                    onQueue={() => changePartyQueue(song, 'end')}
                    onNext={() => changePartyQueue(song, 'next')}
                  >
                  <article
                    className={`song-row${isCurrentTrack ? ' song-row--active' : ''}`}
                    onDoubleClick={playThisRow}
                    onPointerDown={(event) => {
                      // Pens and touchpads still use pointer events; touch screens
                      // use the touch handlers below.
                      if (event.pointerType === 'pen') {
                        startSongLongPress(song, event.clientX, event.clientY)
                      }
                    }}
                    onPointerMove={(event) => {
                      if (event.pointerType === 'pen') {
                        moveSongLongPress(event.clientX, event.clientY)
                      }
                    }}
                    onPointerUp={cancelSongLongPress}
                    onPointerCancel={cancelSongLongPress}
                    onTouchStart={(event) => {
                      const touch = event.touches[0]
                      if (touch) startSongLongPress(song, touch.clientX, touch.clientY)
                    }}
                    onTouchMove={(event) => {
                      const touch = event.touches[0]
                      if (touch) moveSongLongPress(touch.clientX, touch.clientY)
                    }}
                    onTouchEnd={cancelSongLongPress}
                    onTouchCancel={cancelSongLongPress}
                    onContextMenu={(event) => {
                      event.preventDefault()
                      setSongMenu({ song, x: event.clientX, y: event.clientY })
                    }}
                  >
                    <span className="track-number song-row__number">
                      <span className="song-row__index">{index + 1}</span>
                      <button
                        className="row-action row-action--play"
                        type="button"
                        aria-label={`Play ${song.title}`}
                        onClick={playThisRow}
                        disabled={playbackBusy}
                      >
                        <Icon name="play" size={13} />
                      </button>
                    </span>
                    <div className="song-info">
                      <CoverArt song={song} accessToken={tokens.accessToken} />
                      <span className="song-info__text">
                        <strong title={song.title}>{song.title}</strong>
                        <span title={byline}>
                          {artistCredits.length === 0
                            ? 'Unknown artist'
                            : artistCredits.map((part, creditIndex) => (part.isArtist && creditIndex === 0
                              ? (
                                <button
                                  key={creditIndex}
                                  className="song-info__artist"
                                  type="button"
                                  onClick={(event) => {
                                    event.stopPropagation()
                                    openArtist(part.text)
                                  }}
                                  onDoubleClick={(event) => event.stopPropagation()}
                                >
                                  {part.text}
                                </button>
                              )
                              : <span key={creditIndex}>{part.text}</span>))}
                          {byline.slice((song.artist || 'Unknown artist').length)}
                          {formatCompactPopularity(song.externalPopularity) && (
                            <span
                              className="song-popularity"
                              title={`Deezer popularity rank ${(song.externalPopularity ?? 0).toLocaleString()}`}
                            >
                              {' · '}{formatCompactPopularity(song.externalPopularity)}
                            </span>
                          )}
                        </span>
                        {song.album && (
                          <button
                            className="song-info__album"
                            type="button"
                            aria-label={`Open album ${song.album}`}
                            title={`Open album ${song.album}`}
                            onClick={() => openAlbumFor(song)}
                            onDoubleClick={(event) => event.stopPropagation()}
                          >
                            {song.album}
                          </button>
                        )}
                      </span>
                    </div>
                    <span className="song-album" title={song.album ?? 'No album'}>
                      {song.album ? (
                        <button
                          className="song-album__open"
                          type="button"
                          aria-label={`Open album ${song.album}`}
                          title={`Open album ${song.album}`}
                          onClick={() => openAlbumFor(song)}
                          onDoubleClick={(event) => event.stopPropagation()}
                        >
                          {song.album}
                        </button>
                      ) : '—'}
                    </span>
                    <span className="song-format" title={`File size ${fileSize}`}>{song.format.toUpperCase()}</span>
                    <time className="song-date" dateTime={song.indexedAt}>
                      {new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric' }).format(new Date(song.indexedAt))}
                    </time>
                    <span
                      className="song-duration"
                      title={song.durationSeconds === null ? 'Duration unavailable' : `Duration ${duration}`}
                    >
                      {duration}
                    </span>
                    <div className="song-actions">
                      <button
                        className={`row-action row-action--like${likedIds.has(song.id) ? ' row-action--liked' : ''}${animatingLikeId === song.id ? ' row-action--like-pop' : ''}`}
                        type="button"
                        aria-label={likedIds.has(song.id) ? `Unlike ${song.title}` : `Like ${song.title}`}
                        aria-pressed={likedIds.has(song.id)}
                        onClick={() => {
                          if (!likedIds.has(song.id)) setAnimatingLikeId(song.id)
                          onToggleLike(song)
                        }}
                        onAnimationEnd={() => {
                          setAnimatingLikeId((currentId) => currentId === song.id ? null : currentId)
                        }}
                      >
                        <Icon name="heart" size={16} />
                      </button>
                      <button
                        className="row-action row-action--more"
                        type="button"
                        aria-label={`More actions for ${song.title}`}
                        title="More actions"
                        onClick={(event) => {
                          const rect = event.currentTarget.getBoundingClientRect()
                          setSongMenu({ song, x: rect.left, y: rect.bottom + 6 })
                        }}
                      >
                        <Icon name="more" size={16} />
                      </button>
                      {activePlaylist ? (
                        <button
                          className="row-action"
                          type="button"
                          aria-label={`Remove ${song.title} from ${activePlaylist.name}`}
                          title="Remove from playlist"
                          onClick={() => onRemoveFromPlaylist(song.id, activePlaylist.id)}
                        >
                          <Icon name="close" size={15} />
                        </button>
                      ) : playlists.length > 0 ? (
                        <details className="playlist-picker" data-menu>
                          <summary
                            className="row-action playlist-picker__trigger"
                            aria-label={`Add ${song.title} to playlist`}
                            title="Add to playlist"
                          >
                            <Icon name="plus" size={16} />
                          </summary>
                          <div className="playlist-picker__menu" role="menu" aria-label={`Choose a playlist for ${song.title}`}>
                            {playlists.map((playlist) => (
                              <button
                                key={playlist.id}
                                type="button"
                                role="menuitem"
                                onClick={(event) => {
                                  const menu = event.currentTarget.closest('details')
                                  if (menu) menu.open = false
                                  void addToPlaylistWithSync(song, playlist.id)
                                }}
                              >
                                {playlist.name}
                              </button>
                            ))}
                          </div>
                        </details>
                      ) : null}
                      {isAdmin && (
                        <button
                          className="row-action"
                          type="button"
                          aria-label={`Edit ${song.title}`}
                          title="Edit song"
                          onClick={() => setEditingSong(song)}
                        >
                          <Icon name="pencil" size={15} />
                        </button>
                      )}
                      {isAdmin && !activePlaylist && (
                        <button
                          className="row-action row-action--delete"
                          type="button"
                          aria-label={`Delete ${song.title} from library`}
                          title="Delete the audio file from the server"
                          disabled={deletingSong || playbackBusy}
                          onClick={() => {
                            onClearActionError()
                            setPendingSongDeletion(song)
                          }}
                        >
                          <Icon name="trash" size={15} />
                        </button>
                      )}
                    </div>
                  </article>
                  </SwipeableSongRow>
                  )
                })
              ) : (
                <div className="library-state library-state--empty">
                  <span className="empty-note"><Icon name="music" size={24} /></span>
                  <strong>{query ? 'No matching songs' : activePlaylist ? 'This playlist is empty' : activeCollection === 'liked' ? 'No liked songs yet' : 'Your library is empty'}</strong>
                  <span>
                    {query
                      ? 'Try another title, artist, album, or folder.'
                      : activePlaylist
                        ? 'Use Add song to choose tracks from your library.'
                        : activeCollection === 'liked'
                          ? 'Like a song to keep it here.'
                          : 'Scan the server music folder to add songs.'}
                  </span>
                </div>
              )}
            </div>
            {filteredSongs.length > 0 && (
              <div className="library-footer">
                <span>
                  {pagedSearching
                    ? `Showing the best ${visibleCount} ${visibleCount === 1 ? 'match' : 'matches'}${pagedSearchHasMore ? ' — refine your search' : ''}`
                    : `Showing 1–${visibleCount} of ${pagedQueryActive ? pagedTotal : filteredSongs.length} songs`}
                </span>
                {canLoadMoreSongs && (
                  <button
                    className="text-button"
                    type="button"
                    ref={loadMoreRef}
                    disabled={pagedQueryActive && pagedLoading}
                    onClick={() => {
                      if (pagedQueryActive) loadMorePaged()
                      else setPage((current) => current + 1)
                    }}
                  >
                    {pagedQueryActive && pagedLoading ? 'Loading…' : 'Load more songs'}
                  </button>
                )}
              </div>
            )}
          </section>

          </>
          )}
        </div>
      </main>
      {quickChat && (
        <Suspense fallback={null}>
        <QuickChat
          accessToken={tokens.accessToken}
          withAccessToken={withAccessToken}
          currentUserId={tokens.userId}
          person={quickChat}
          onClose={onCloseQuickChat}
          onPlaySong={partyPlaySong}
          onOpenArtist={openArtist}
          onOpenAlbum={openAlbumFor}
          onOpenUser={(person) => setSelectedUser({ userId: person.userId, username: person.username })}
          onConversationRead={onMessagesRead}
          onPlaylistCopied={onPlaylistCopied}
          revision={messageRevision}
          onMessageSent={() => setMessageRevision((value) => value + 1)}
        />
        </Suspense>
      )}
      <ServerActivity
        accessToken={tokens.accessToken}
        currentUserId={tokens.userId}
        withAccessToken={withAccessToken}
        unreadVersion={messageUnreadVersion}
        onClose={() => setShowActivity(false)}
        onSelectUser={(userId, username) => setSelectedUser({ userId, username })}
        onMessageUser={(user) => onMessageUser({
          userId: user.userId,
          username: user.username,
          hasAvatar: user.hasAvatar,
          isOnline: user.isOnline,
        })}
      />
      {selectedUser && (
        <Suspense fallback={null}>
        <UserProfileDialog
          key={selectedUser.userId}
          accessToken={tokens.accessToken}
          currentUserId={tokens.userId}
          fallbackUsername={selectedUser.username}
          onClose={() => setSelectedUser(null)}
          onPlaylistCopied={onPlaylistCopied}
          onPlaySong={partyPlaySong}
          onPlayNextInQueue={(song) => changePartyQueue(song, 'next')}
          onAddToQueue={(song) => changePartyQueue(song, 'end')}
          onOpenArtist={(artist) => {
            // Show one sheet at a time: the profile closes and the artist page
            // opens on top of the library.
            setSelectedUser(null)
            openArtist(artist)
          }}
          likedSongIds={new Set(likedSongs.map((song) => song.id))}
          onToggleLike={onToggleLike}
          playlists={playlists}
          onAddToPlaylist={addToPlaylistWithSync}
          userId={selectedUser.userId}
          withAccessToken={withAccessToken}
        />
        </Suspense>
      )}
      {showParty && (
        <Suspense fallback={null}>
        <PartyDialog
          accessToken={tokens.accessToken}
          busy={partySession.busy}
          currentUserId={tokens.userId}
          error={partySession.error}
          isHost={partySession.isHost}
          notice={partySession.notice}
          onClearError={partySession.clearError}
          onClose={() => setShowParty(false)}
          onHost={() => void partySession.host()}
          onHostOnlyAudio={(enabled) => void partySession.setHostOnlyAudio(enabled)}
          onJoin={(code) => void partySession.join(code)}
          onLeave={() => void partySession.leave()}
          party={partySession.party}
          songs={songs.length > 0 ? songs : [
            ...likedSongs,
            ...pagedSongs,
            ...pagedAddSongs,
            ...pagedArtistSongs,
            ...playbackQueue,
            ...(currentSong ? [currentSong] : []),
            ...Array.from(songCacheRef.current.values()),
          ]}
        />
        </Suspense>
      )}
      {showMetadataMatches && metadataMatches.length > 0 && (
        <MetadataMatchesDialog
          matches={metadataMatches}
          onClose={() => setShowMetadataMatches(false)}
        />
      )}
      <section className="player-bar" aria-label="Music player">
        <div className="player-track">
          {currentSong ? (
            isRadio ? (
              <div className="player-track__open player-track__open--radio">
                <CoverArt
                  song={currentSong}
                  accessToken={tokens.accessToken}
                  size="sm"
                  src={radioFavicon}
                  eager
                />
                <span>
                  <strong>{currentSong.title}</strong>
                  <small>{currentSong.artist || 'Internet radio'}</small>
                  <small className="player-source">Live radio</small>
                </span>
              </div>
            ) : (
            <button
              className="player-track__open"
              type="button"
              onClick={() => setShowNowPlaying(true)}
              onContextMenu={(event) => {
                event.preventDefault()
                setSongMenu({ song: currentSong, x: event.clientX, y: event.clientY })
              }}
              aria-label={`Open now playing: ${currentSong.title}`}
              title="Open now playing"
            >
              <CoverArt
                song={currentSong}
                accessToken={tokens.accessToken}
                size="sm"
                eager
              />
              <span>
                <strong>{currentSong.title}</strong>
                <small>{currentSong.artist || 'Unknown artist'}</small>
                <small className="player-source" title={`Playing from ${playbackSource}`}>
                  Playing from {playbackSource}
                </small>
              </span>
            </button>
            )
          ) : (
            <div className="player-idle">
              <span className="player-idle__art" aria-hidden="true"><Icon name="music" size={18} /></span>
              <span className="player-placeholder">Not playing</span>
            </div>
          )}
        </div>
        <div className="player-center">
          <div className="player-controls">
            <button
              className={`player-control player-control--tool player-control--shuffle${shuffleEnabled ? ' player-control--active' : ''}`}
              type="button"
              aria-label="Random playback"
              aria-pressed={shuffleEnabled}
              title={partyFollowing
                ? 'The host sets the shuffle'
                : !shuffleAvailable
                  ? 'Shuffle works with a playlist or an album'
                  : shuffleEnabled ? 'Shuffle on' : 'Shuffle off'}
              disabled={!shuffleAvailable || partyFollowing}
              onClick={onToggleShuffle}
            >
              <Icon name="shuffle" size={15} />
            </button>
            <button
              className="player-control player-control--skip"
              type="button"
              aria-label="Previous song"
              title="Previous song"
              disabled={partyFollowing ? false : (!currentSong || isRadio || playbackBusy)}
              onClick={handlePreviousPress}
            >
              <Icon name="skipPrevious" size={17} />
            </button>
            <button
              className="player-control player-control--primary"
              type="button"
              aria-label={isPlaying ? 'Pause' : 'Play'}
              title={partyFollowing
                ? isPlaying ? 'Pause for everyone' : 'Play for everyone'
                : isPlaying ? 'Pause' : 'Play'}
              disabled={!playbackUrl || playbackBusy}
              onClick={() => {
                if (partyFollowing) {
                  partyTransport({ action: isPlaying ? 'pause' : 'play' })
                  return
                }
                togglePlayback()
              }}
            >
              <Icon name={isPlaying ? 'pause' : 'play'} size={16} />
            </button>
            <button
              className="player-control player-control--skip"
              type="button"
              aria-label="Next song"
              title="Next song"
              disabled={partyFollowing ? false : (!canPlayNext || playbackBusy)}
              onClick={partyFollowing
                ? () => partyTransport({ action: 'next' })
                : onPlayNext}
            >
              <Icon name="skipNext" size={17} />
            </button>
            <button
              className={`player-control player-control--tool player-control--like${currentSong && !isRadio && likedIds.has(currentSong.id) ? ' player-control--active' : ''}${currentSong && animatingLikeId === currentSong.id ? ' player-control--like-pop' : ''}`}
              type="button"
              aria-label={currentSong && !isRadio && likedIds.has(currentSong.id)
                ? 'Unlike the current song'
                : 'Like the current song'}
              aria-pressed={Boolean(currentSong && !isRadio && likedIds.has(currentSong.id))}
              title={!currentSong
                ? 'Nothing is playing'
                : isRadio
                  ? 'Likes are available for library songs'
                  : likedIds.has(currentSong.id) ? 'Remove from liked songs' : 'Add to liked songs'}
              disabled={!currentSong || isRadio}
              onClick={() => {
                if (!currentSong || isRadio) return
                if (!likedIds.has(currentSong.id)) setAnimatingLikeId(currentSong.id)
                onToggleLike(currentSong)
              }}
              onAnimationEnd={() => {
                if (!currentSong) return
                setAnimatingLikeId((currentId) => currentId === currentSong.id ? null : currentId)
              }}
            >
              <Icon name="heart" size={15} />
            </button>
          </div>
          {isRadio ? (
            <div className="player-live" role="status">
              <span className="player-live__dot" aria-hidden="true" />
              Live
            </div>
          ) : (
          <div className="player-timeline">
            <span ref={timeLabelRef}>{formatTime(0)}</span>
            <input
              ref={seekSliderRef}
              aria-label="Playback position"
              className="range-slider seek-slider"
              type="range"
              min="0"
              max={Number.isFinite(duration) && duration > 0 ? duration : 1}
              step="0.1"
              defaultValue={0}
              disabled={!playbackUrl || !Number.isFinite(duration) || duration <= 0}
              style={{ '--fill': '0%' } as React.CSSProperties}
              onChange={(event) => {
                const nextTime = Number(event.currentTarget.value)
                if (partyFollowing) {
                  updateTimeline(nextTime)
                  return
                }
                seekActiveAudio(nextTime)
              }}
              onPointerUp={(event) => {
                if (partyFollowing) {
                  partyTransport({
                    action: 'seek',
                    positionSeconds: Number(event.currentTarget.value),
                  })
                }
              }}
              onKeyUp={(event) => {
                if (partyFollowing) {
                  partyTransport({
                    action: 'seek',
                    positionSeconds: Number(event.currentTarget.value),
                  })
                }
              }}
            />
            <span>{formatTime(duration)}</span>
          </div>
          )}
        </div>
        <div className="player-options">
          {djBanner ? (
            <button
              className="radio-dj-live"
              type="button"
              aria-label="Mute Radio DJ"
              onClick={() => stopActiveDj(true)}
            >
              <span className="radio-dj-live__dot" aria-hidden="true" />
              <span className="radio-dj-live__label">LIVE</span>
            </button>
          ) : (
            <span className="player-message" role="status">{playbackError || playerNotice}</span>
          )}
          <div className="device-control">
            <button
              className={`player-control player-control--tool${
                devices?.activeClientId && devices.activeClientId !== getClientId()
                  ? ' player-control--active'
                  : ''
              }`}
              type="button"
              aria-label="Playback devices"
              aria-haspopup="menu"
              aria-expanded={devicesOpen}
              title={devices?.activeClientId
                ? `Playing on ${devices.devices.find((device) => device.clientId === devices.activeClientId)?.name ?? 'another device'}`
                : 'Playback devices'}
              onClick={() => setDevicesOpen((open) => !open)}
            >
              <Icon name="devices" size={17} />
              {devices?.activeClientId && devices.activeClientId !== getClientId() && (
                <span className="device-control__dot" aria-hidden="true" />
              )}
            </button>
            {devicesOpen && (
              <DevicesMenu
                activeClientId={devices?.activeClientId ?? null}
                devices={devices?.devices ?? []}
                thisClientId={getClientId()}
                onClose={() => setDevicesOpen(false)}
                onSelect={(device) => void selectDevice(device)}
              />
            )}
          </div>
          <div className="volume-control">
            <button
              className="player-control player-control--tool"
              type="button"
              aria-label="Volume controls"
              title={volume === 0 ? 'Unmute' : 'Mute'}
              onClick={() => {
                const next = volume === 0 ? (volumeBeforeMute.current || 0.7) : 0
                if (volume > 0) volumeBeforeMute.current = volume
                setVolume(next)
              }}
            >
              <Icon name={volume === 0 ? 'volumeMute' : 'volume'} size={17} />
            </button>
            <input
              aria-label="Volume"
              className="range-slider volume-slider"
              type="range"
              min="0"
              max="1"
              step="0.02"
              value={volume}
              style={{ '--fill': `${volume * 100}%` } as React.CSSProperties}
              onChange={(event) => {
                const nextVolume = Number(event.currentTarget.value)
                setVolume(nextVolume)
              }}
            />
          </div>
        </div>
        <audio
          className="player-audio"
          ref={(element) => {
            deckARef.current = element
            if (activeDeckRef.current === 'a' && !isRadioRef.current) audioRef.current = element
          }}
          crossOrigin={desktopShell ? 'anonymous' : undefined}
          preload="auto"
          aria-label="Audio player"
          onDurationChange={(event) => handleAudioDurationChange(event.currentTarget)}
          onEnded={(event) => handleAudioEnded(event.currentTarget)}
          onError={(event) => handleAudioError(event.currentTarget)}
          onLoadedMetadata={(event) => handleAudioLoadedMetadata(event.currentTarget)}
          onPause={(event) => handleAudioPause(event.currentTarget)}
          onPlay={(event) => handleAudioPlay(event.currentTarget)}
          onPlaying={(event) => handleAudioPlaying(event.currentTarget)}
          onSeeked={(event) => handleAudioSeeked(event.currentTarget)}
          onTimeUpdate={(event) => handleAudioTimeUpdate(event.currentTarget)}
        />
        <audio
          className="player-audio"
          ref={(element) => {
            deckBRef.current = element
            if (activeDeckRef.current === 'b' && !isRadioRef.current) audioRef.current = element
          }}
          crossOrigin={desktopShell ? 'anonymous' : undefined}
          preload="auto"
          aria-hidden="true"
          tabIndex={-1}
          onDurationChange={(event) => handleAudioDurationChange(event.currentTarget)}
          onEnded={(event) => handleAudioEnded(event.currentTarget)}
          onError={(event) => handleAudioError(event.currentTarget)}
          onLoadedMetadata={(event) => handleAudioLoadedMetadata(event.currentTarget)}
          onPause={(event) => handleAudioPause(event.currentTarget)}
          onPlay={(event) => handleAudioPlay(event.currentTarget)}
          onPlaying={(event) => handleAudioPlaying(event.currentTarget)}
          onSeeked={(event) => handleAudioSeeked(event.currentTarget)}
          onTimeUpdate={(event) => handleAudioTimeUpdate(event.currentTarget)}
        />
        <audio
          className="player-audio"
          ref={(element) => {
            radioRef.current = element
            if (isRadioRef.current) audioRef.current = element
          }}
          preload="none"
          aria-hidden="true"
          tabIndex={-1}
          onDurationChange={(event) => handleAudioDurationChange(event.currentTarget)}
          onEnded={(event) => handleAudioEnded(event.currentTarget)}
          onError={(event) => handleAudioError(event.currentTarget)}
          onLoadedMetadata={(event) => handleAudioLoadedMetadata(event.currentTarget)}
          onPause={(event) => handleAudioPause(event.currentTarget)}
          onPlay={(event) => handleAudioPlay(event.currentTarget)}
          onPlaying={(event) => handleAudioPlaying(event.currentTarget)}
          onSeeked={(event) => handleAudioSeeked(event.currentTarget)}
          onTimeUpdate={(event) => handleAudioTimeUpdate(event.currentTarget)}
        />
      </section>
      <ScrollToTopButton target={mainScrollRef} />
      {showNowPlaying && currentSong && (
        <NowPlayingPanel
          accessToken={tokens.accessToken}
          currentSong={currentSong}
          onClose={() => setShowNowPlaying(false)}
          onPlayIndex={partyPlayQueueIndex}
          onReorder={reorderPartyQueue}
          onRemoveQueueItem={onRemoveQueueItem}
          onReplaceQueueItem={onReplaceQueueItem}
          canReorder
          canEditQueue={!partyFollowing}
          onShareSong={(song) => setShareTarget({ kind: 'song', song })}
          onOpenArtist={(artist) => {
            setShowNowPlaying(false)
            openArtist(artist)
          }}
          onOpenAlbum={(song) => {
            setShowNowPlaying(false)
            openAlbumFor(song)
          }}
          playlists={playlists}
          onAddToPlaylist={addToPlaylistWithSync}
          ratings={ratings}
          onRateSong={onRateSong}
          queue={playbackQueue}
          queueIndex={playbackQueueIndex}
          queueName={playbackSource}
          radioTuner={radioTuner}
          onTuneRadio={onTuneRadio}
        />
      )}
      {albumDialog && (
        <AlbumDialog
          album={albumDialog}
          accessToken={tokens.accessToken}
          playbackBusy={playbackBusy}
          currentSongId={currentSong?.id ?? null}
          isPlaying={isPlaying}
          onPlaySong={partyPlaySong}
          onShufflePlay={onShufflePlay}
          onAddToQueue={(song) => changePartyQueue(song, 'end')}
          onPlayNext={(song) => changePartyQueue(song, 'next')}
          onOpenArtist={(artist) => {
            setAlbumDialog(null)
            openArtist(artist)
          }}
          onShare={(album) => setShareTarget({
            kind: 'album',
            album: album.album,
            artist: album.artist,
            cover: album.cover ?? album.songs[0] ?? null,
            coverUrl: null,
            deezerUrl: null,
          })}
          onDeleteSong={isAdmin ? (song) => setPendingSongDeletion(song) : undefined}
          onClose={() => setAlbumDialog(null)}
        />
      )}
      {artistDialog && (
        <Suspense fallback={null}>
        <ArtistDialog
          key={artistDialog}
          artist={artistDialog}
          songs={libraryPaged ? pagedArtistSongs : songs}
          accessToken={tokens.accessToken}
          withAccessToken={withAccessToken}
          onClose={() => {
            pagedArtistRequestSeq.current += 1
            setArtistDialog(null)
            setPagedArtistSongs([])
          }}
          onPlaySong={partyPlaySong}
          onShufflePlay={onShufflePlay}
          onOpenAlbum={(song) => {
            setArtistDialog(null)
            openAlbumFor(song)
          }}
          onShare={(artist) => setShareTarget({ kind: 'artist', artist })}
          onShareAlbum={(album) => setShareTarget({
            kind: 'album',
            album: album.title,
            artist: album.artist,
            cover: album.cover,
            coverUrl: album.coverUrl,
            deezerUrl: album.deezerUrl,
          })}
        />
        </Suspense>
      )}
      {shareTarget && (
        <Suspense fallback={null}>
        <ShareDialog
          accessToken={tokens.accessToken}
          currentUserId={tokens.userId}
          target={shareTarget}
          onClose={() => setShareTarget(null)}
        />
        </Suspense>
      )}
      {similarSeed && (
        <Suspense fallback={null}>
        <SimilarSongsDialog
          key={similarSeed.id}
          seed={similarSeed}
          accessToken={tokens.accessToken}
          currentSongId={currentSong?.id ?? null}
          isPlaying={isPlaying}
          playbackBusy={playbackBusy}
          onPlaySong={partyPlaySong}
          onShufflePlay={onShufflePlay}
          onAddToQueue={(song) => changePartyQueue(song, 'end')}
          onPlayNext={(song) => changePartyQueue(song, 'next')}
          onClose={() => setSimilarSeed(null)}
        />
        </Suspense>
      )}
      {showAddSongDialog && activePlaylist && (
        <div
          className="dialog-scrim dialog-scrim--add-song"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget && !addingSelectedSongs) closeAddSongDialog()
          }}
        >
          <section
            className="add-song-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="add-song-dialog-title"
          >
            <header className="add-song-dialog__header">
              <div>
                <h2 id="add-song-dialog-title">Add songs to {activePlaylist.name}</h2>
                
              </div>
              <button
                className="icon-button"
                type="button"
                disabled={addingSelectedSongs}
                onClick={closeAddSongDialog}
                aria-label="Close add song dialog"
              >
                <Icon name="close" size={16} />
              </button>
            </header>
            <label className="add-song-dialog__search">
              <Icon name="search" size={16} />
              <input
                autoFocus
                aria-label="Search songs to add"
                disabled={addingSelectedSongs}
                onChange={(event) => {
                  setAddSongQuery(event.target.value)
                  setAddSongLimit(40)
                }}
                placeholder="Search songs, artists, albums"
                type="search"
                value={addSongQuery}
              />
            </label>
            <div className="add-song-dialog__list" aria-label="Songs in your library">
              {(loading || (libraryPaged && pagedAddLoading && addSongCandidates.length === 0)) ? (
                <div className="library-state" role="status">Loading your library…</div>
              ) : libraryPaged && pagedAddError && addSongCandidates.length === 0 ? (
                <div className="library-state library-state--empty" role="alert">
                  <strong>Could not load your library</strong>
                  <span>{pagedAddError}</span>
                  <button
                    className="text-button"
                    type="button"
                    onClick={() => setPagedAddReload((value) => value + 1)}
                  >
                    Try again
                  </button>
                </div>
              ) : addSongCandidates.length > 0 ? (
                <>
                  {visibleAddSongCandidates.map((song) => {
                    const alreadyInPlaylist = playlistSongIds.has(song.id)
                    return (
                      <label
                        className={`add-song-option${alreadyInPlaylist ? ' add-song-option--present' : ''}`}
                        key={song.id}
                      >
                        <input
                          aria-label={alreadyInPlaylist
                            ? `${song.title} is already in ${activePlaylist.name}`
                            : `Select ${song.title}`}
                          checked={!alreadyInPlaylist && selectedAddSongIds.has(song.id)}
                          disabled={alreadyInPlaylist || addingSelectedSongs}
                          onChange={() => toggleAddSongSelection(song.id)}
                          type="checkbox"
                        />
                        <span className="add-song-option__info">
                          <strong>{song.title}</strong>
                          <small>
                            {getSongByline(song, playlistFolderNames, libraryRoot)} · {typeof song.durationSeconds === 'number' ? formatTime(song.durationSeconds) : 'Duration unavailable'}
                          </small>
                        </span>
                        {alreadyInPlaylist && (
                          <span className="add-song-option__status">
                            Already in playlist
                          </span>
                        )}
                      </label>
                    )
                  })}
                  {(addSongCandidates.length > visibleAddSongCandidates.length
                    || (libraryPaged && pagedAddHasMore)) && (
                    <button
                      className="add-song-dialog__more"
                      type="button"
                      disabled={addingSelectedSongs || pagedAddLoadingMore}
                      onClick={() => {
                        const hasHiddenLoaded = addSongCandidates.length > visibleAddSongCandidates.length
                        const nextLimit = hasHiddenLoaded ? addSongLimit + 40 : addSongLimit
                        if (hasHiddenLoaded) setAddSongLimit(nextLimit)
                        if (libraryPaged && pagedAddHasMore
                          && (!hasHiddenLoaded || nextLimit >= addSongCandidates.length)) {
                          loadMorePagedAddSongs()
                        }
                      }}
                    >
                      {addSongCandidates.length > visibleAddSongCandidates.length
                        ? `Show ${Math.min(40, addSongCandidates.length - visibleAddSongCandidates.length)} more`
                        : pagedAddLoadingMore
                          ? 'Loading more songs…'
                          : pagedAddError ? 'Retry loading more' : 'Load more songs'}
                    </button>
                  )}
                  {libraryPaged && pagedAddLoadingMore && (
                    <div className="library-state" role="status">Loading more songs…</div>
                  )}
                  {libraryPaged && pagedAddError && addSongCandidates.length > 0 && (
                    <p className="add-song-dialog__error" role="alert">{pagedAddError}</p>
                  )}
                </>
              ) : (
                <div className="library-state library-state--empty">
                  <strong>{addSongQuery ? 'No matching songs' : 'Your library is empty'}</strong>
                  <span>{addSongQuery ? 'Try another title, artist, album, or folder.' : 'Scan the server music folder to add songs.'}</span>
                </div>
              )}
            </div>
            {actionError && <p className="add-song-dialog__error" role="alert">{actionError}</p>}
            <footer className="add-song-dialog__footer">
              <span className="add-song-dialog__selection">
                <span role="status">
                  {selectedAddSongIds.size} selected
                  {alreadyInPlaylistCount > 0 && ` · ${alreadyInPlaylistCount} already in playlist`}
                </span>
                <button
                  className="text-button"
                  type="button"
                  disabled={addingSelectedSongs || selectableAddSongIds.length === 0}
                  onClick={toggleSelectAllAddSongs}
                >
                  {allAddSongsSelected ? 'Deselect all' : 'Select all'}
                </button>
              </span>
              <div>
                <button
                  className="dialog-secondary"
                  type="button"
                  disabled={addingSelectedSongs}
                  onClick={closeAddSongDialog}
                >
                  Cancel
                </button>
                <button
                  className="primary-button"
                  type="button"
                  disabled={selectedAddSongIds.size === 0 || addingSelectedSongs}
                  onClick={() => void submitSelectedSongs()}
                >
                  {addingSelectedSongs
                    ? 'Adding…'
                    : selectedAddSongIds.size > 0
                      ? `Add ${selectedAddSongIds.size} ${selectedAddSongIds.size === 1 ? 'song' : 'songs'}`
                      : 'Add selected'}
                </button>
              </div>
            </footer>
          </section>
        </div>
      )}
      {showImportDialog && (
        <div
          className="dialog-scrim dialog-scrim--add-song"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget && !importingSongs) closeImportDialog()
          }}
        >
          <section
            className="import-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="import-dialog-title"
          >
            <header className="add-song-dialog__header">
              <div>
                <h2 id="import-dialog-title">Add new songs</h2>
                <p>Files are copied to the server. Your originals are not changed.</p>
              </div>
              <button
                className="icon-button"
                type="button"
                disabled={importingSongs}
                onClick={closeImportDialog}
                aria-label="Close import dialog"
              >
                <Icon name="close" size={16} />
              </button>
            </header>
            <div className="import-tabpanel" role="region" aria-label="Import">
              <div
                className={`import-dropzone${importDragActive ? ' import-dropzone--active' : ''}`}
                role="region"
                aria-label="Drop audio files here"
                onDragEnter={(event) => {
                  event.preventDefault()
                  setImportDragActive(true)
                }}
                onDragOver={(event) => {
                  event.preventDefault()
                  event.dataTransfer.dropEffect = 'copy'
                  setImportDragActive(true)
                }}
                onDragLeave={(event) => {
                  event.preventDefault()
                  if (!event.currentTarget.contains(event.relatedTarget as Node | null)) {
                    setImportDragActive(false)
                  }
                }}
                onDrop={(event) => {
                  event.preventDefault()
                  setImportDragActive(false)
                  addImportFiles(Array.from(event.dataTransfer.files))
                }}
              >
                <span className="import-dropzone__icon" aria-hidden="true"><Icon name="upload" size={18} /></span>
                <strong>Drop audio files here</strong>
                <span>WAV, MP3, FLAC, M4A, AAC, OGG, OPUS · up to 250 MB in total</span>
                <button
                  className="dialog-secondary import-dropzone__browse"
                  type="button"
                  disabled={importingSongs}
                  onClick={() => importInputRef.current?.click()}
                >
                  Choose files
                </button>
                <input
                  ref={importInputRef}
                  className="import-file-input"
                  type="file"
                  multiple
                  accept=".wav,.mp3,.flac,.m4a,.aac,.ogg,.opus,audio/*"
                  aria-label="Choose audio files"
                  disabled={importingSongs}
                  onChange={(event) => {
                    if (event.currentTarget.files) addImportFiles(Array.from(event.currentTarget.files))
                    event.currentTarget.value = ''
                  }}
                />
              </div>
              {importFiles.length > 0 && (
                <ul className="import-file-list" aria-label="Selected audio files">
                  {importFiles.map((file, index) => (
                    <li key={fileKey(file)}>
                      <span className="import-file-list__badge" aria-hidden="true"><Icon name="music" size={14} /></span>
                      <span className="import-file-list__name" title={file.name}>{file.name}</span>
                      <small>{formatFileSize(file.size)}</small>
                      <button
                        className="icon-button"
                        type="button"
                        aria-label={`Remove ${file.name}`}
                        disabled={importingSongs}
                        onClick={() => {
                          setImportFiles((currentFiles) => currentFiles.filter((_, fileIndex) => fileIndex !== index))
                          setImportError('')
                        }}
                      >
                        <Icon name="close" size={14} />
                      </button>
                    </li>
                  ))}
                </ul>
              )}
              {(importError || actionError) && (
                <p className="add-song-dialog__error" role="alert">{importError || actionError}</p>
              )}
            </div>
            <footer className="add-song-dialog__footer">
              {importFiles.length > 0 ? (
                <>
                  <span role="status">
                    {importFiles.length} {importFiles.length === 1 ? 'file' : 'files'} ·{' '}
                    {formatFileSize(importFiles.reduce((total, file) => total + file.size, 0))}
                  </span>
                  <div>
                    <button
                      className="primary-button"
                      type="button"
                      disabled={importingSongs}
                      onClick={() => void submitImportSongs()}
                    >
                      {importingSongs
                        ? 'Importing…'
                        : importFiles.length === 1
                          ? 'Add song'
                          : `Add ${importFiles.length} songs`}
                    </button>
                  </div>
                </>
              ) : (
                <>
                  <span role="status">No files selected</span>
                  <div>
                    <button className="primary-button" type="button" disabled>
                      Add songs
                    </button>
                  </div>
                </>
              )}
            </footer>
          </section>
        </div>
      )}
      {sharedDialogOpen && (
        <Suspense fallback={null}>
        <SharedPlaylistsDialog
          withAccessToken={withAccessToken}
          initialId={sharedDialogId}
          onClose={() => setSharedDialogOpen(false)}
          onChanged={refreshSharedPlaylists}
          onOpenPlaylist={(playlistId) => {
            setSharedDialogOpen(false)
            refreshSharedPlaylists()
            selectCollection(playlistId)
          }}
        />
        </Suspense>
      )}
      {editingSong && (
        <Suspense fallback={null}>
        <EditSongDialog
          key={editingSong.id}
          albums={editAlbumSuggestions}
          song={editingSong}
          onClose={() => setEditingSong(null)}
          onSave={async (edit) => {
            await onUpdateSong(editingSong.id, edit)
            const updated: Song = {
              ...editingSong,
              title: edit.title,
              artist: edit.artist,
              album: edit.album,
              genre: edit.genre ?? null,
              year: edit.year ?? null,
              country: edit.country ?? null,
            }
            const replace = (list: Song[]) => list.map((song) => (
              song.id === updated.id ? updated : song
            ))
            setPagedSongs(replace)
            setPagedArtistSongs(replace)
            setPagedAddSongs(replace)
            setPagedEditArtistSongs(replace)
            songCacheRef.current.set(updated.id, updated)
            setEditingSong(null)
          }}
        />
        </Suspense>
      )}
      {duplicatePrompt && (
        <div className="dialog-scrim">
          <section
            className="duplicate-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="duplicate-dialog-title"
          >
            <h2 id="duplicate-dialog-title">Song already in playlist</h2>
            <p>
              <strong>{duplicatePrompt.song.title}</strong> is already in{' '}
              <strong>{duplicatePlaylist?.name ?? 'this playlist'}</strong>. Add another copy?
            </p>
            <div className="duplicate-dialog__actions">
              <button
                className="dialog-secondary"
                type="button"
                onClick={onCancelDuplicate}
                disabled={duplicateBusy}
              >
                Cancel
              </button>
              <button
                className="primary-button"
                type="button"
                onClick={onConfirmDuplicate}
                disabled={duplicateBusy}
              >
                {duplicateBusy ? 'Adding…' : 'Add another copy'}
              </button>
            </div>
          </section>
        </div>
      )}
      {pendingSongDeletion && (
        <div className="dialog-scrim">
          <section
            className="delete-song-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="delete-song-dialog-title"
          >
            <h2 id="delete-song-dialog-title">Delete this song?</h2>
            <p>
              This permanently deletes <strong>{pendingSongDeletion.title}</strong> from the server,
              removes it from playlists, and deletes any empty album folders. This cannot be undone.
            </p>
            {actionError && <p className="delete-song-dialog__error" role="alert">{actionError}</p>}
            <div className="duplicate-dialog__actions">
              <button
                className="dialog-secondary"
                type="button"
                onClick={() => setPendingSongDeletion(null)}
                disabled={deletingSong}
              >
                Cancel
              </button>
              <button
                className="danger-button"
                type="button"
                onClick={() => void confirmSongDeletion()}
                disabled={deletingSong}
              >
                {deletingSong ? 'Deleting…' : 'Delete song'}
              </button>
            </div>
          </section>
        </div>
      )}
      {showMembers && activePlaylist && (
        <div
          className="dialog-scrim"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) setShowMembers(false)
          }}
        >
          <section
            className="dialog playlist-members-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="playlist-members-title"
          >
            <header className="dialog__header">
              <div>
                <h2 id="playlist-members-title">People in “{activePlaylist.name}”</h2>
                <p className="playlist-members-dialog__subtitle">
                  Everyone here can add and remove songs. Only you can manage people.
                </p>
              </div>
              <button
                className="icon-button"
                type="button"
                onClick={() => setShowMembers(false)}
                aria-label="Close"
              >
                <Icon name="close" size={16} />
              </button>
            </header>
            <form
              className="playlist-members-dialog__form"
              onSubmit={(event) => void invitePlaylistMember(event)}
            >
              <label>
                <span>Invite by username</span>
                <input
                  autoFocus
                  disabled={membersBusy}
                  onChange={(event) => setMemberName(event.target.value)}
                  placeholder="username"
                  value={memberName}
                />
              </label>
              <button
                className="primary-button"
                type="submit"
                disabled={membersBusy || !memberName.trim()}
              >
                {membersBusy ? 'Working…' : 'Invite'}
              </button>
            </form>
            {membersError && <p className="dialog__error" role="alert">{membersError}</p>}
            {membersNotice && (
              <p className="playlist-members-dialog__notice" role="status">{membersNotice}</p>
            )}
            {playlistMembers.length === 0 ? (
              <p className="user-profile-dialog__empty">Only you so far.</p>
            ) : (
              <ul className="playlist-members">
                {playlistMembers.map((member) => (
                  <li key={member.userId}>
                    <Avatar
                      accessToken={tokens.accessToken}
                      hasAvatar={member.hasAvatar}
                      name={member.username}
                      size={28}
                      userId={member.userId}
                    />
                    <span className="playlist-members__name">
                      {member.username}
                      {member.isOwner && <small>Owner</small>}
                    </span>
                    {!member.isOwner && (
                      <button
                        className="text-button"
                        type="button"
                        disabled={membersBusy}
                        onClick={() => void removeMember(member.userId)}
                      >
                        Remove
                      </button>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </section>
        </div>
      )}
      {showPlaylistForm && (
        <div
          className="dialog-scrim"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              setShowPlaylistForm(false)
              setNewPlaylistName('')
            }
          }}
        >
          <section
            className="dialog create-playlist-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="create-playlist-title"
            onKeyDown={(event) => {
              if (event.key === 'Escape') {
                setShowPlaylistForm(false)
                setNewPlaylistName('')
              }
            }}
          >
            <header className="dialog__header">
              <h2 id="create-playlist-title">New playlist</h2>
              <button
                className="icon-button"
                type="button"
                onClick={() => {
                  setShowPlaylistForm(false)
                  setNewPlaylistName('')
                }}
                aria-label="Close"
              >
                <Icon name="close" size={16} />
              </button>
            </header>
            <form onSubmit={(event) => void submitPlaylist(event)}>
              <label htmlFor="playlist-name">Playlist name</label>
              <input
                autoFocus
                id="playlist-name"
                maxLength={100}
                onChange={(event) => setNewPlaylistName(event.target.value)}
                placeholder="Playlist name"
                value={newPlaylistName}
              />
              <footer className="dialog__footer create-playlist-dialog__footer">
                <button
                  className="dialog-secondary"
                  type="button"
                  onClick={() => {
                    setShowPlaylistForm(false)
                    setNewPlaylistName('')
                  }}
                >
                  Cancel
                </button>
                <button
                  className="primary-button"
                  disabled={!newPlaylistName.trim()}
                  type="submit"
                >
                  Create playlist
                </button>
              </footer>
            </form>
          </section>
        </div>
      )}
      {smartEditor && (
        <Suspense fallback={null}>
        <SmartPlaylistDialog
          withAccessToken={withAccessToken}
          initial={smartEditor.summary}
          onClose={() => setSmartEditor(null)}
          onSaved={(details) => {
            const created = smartEditor.summary === null
            setSmartEditor(null)
            onRefreshSmartPlaylists()
            if (created) {
              selectCollection(`${smartCollectionPrefix}${details.id}`)
            }
          }}
          onDeleted={(id) => {
            setSmartEditor(null)
            onRefreshSmartPlaylists()
            if (activeCollection === `${smartCollectionPrefix}${id}`) {
              selectCollection('library')
            }
          }}
        />
        </Suspense>
      )}
      {songMenu && (
        <SongContextMenu
          song={songMenu.song}
          x={songMenu.x}
          y={songMenu.y}
          onClose={() => setSongMenu(null)}
          onPlay={(song) => playSongFromMenu(song)}
          onPlayNext={(song) => changePartyQueue(song, 'next')}
          onAddToQueue={(song) => changePartyQueue(song, 'end')}
          onToggleLike={(song) => onToggleLike(song)}
          isLiked={likedSongs.some((liked) => liked.id === songMenu.song.id)}
          rating={ratings[songMenu.song.id] ?? 0}
          onRate={(song, rating) => onRateSong(song, rating)}
          playlists={playlists}
          onAddToPlaylist={addToPlaylistWithSync}
          onOpenAlbum={(song) => openAlbumFor(song)}
          onOpenArtist={(song) => openArtist(song.artist)}
          onSimilarSongs={(song) => setSimilarSeed(song)}
          onShare={(song) => setShareTarget({ kind: 'song', song })}
          onRemoveFromPlaylist={activePlaylist
            ? (song) => onRemoveFromPlaylist(song.id, activePlaylist.id)
            : undefined}
          onDeleteSong={isAdmin ? (song) => setPendingSongDeletion(song) : undefined}
        />
      )}
    </div>
  )
}

function App() {
  const [tokens, setTokens] = useState<AuthTokens | null>(readSession)
  // A ref keeps the newest tokens available to stable callbacks without making
  // every one of them reset (and restart their effects) on each refresh. It is
  // written during render, not in an effect, so a child mounted by the same
  // render that signs in reads the new tokens immediately (child effects run
  // before the parent's effects).
  const tokensRef = useRef(tokens)
  tokensRef.current = tokens
  setOfflineAccount(tokens?.userId ?? null)
  const acceptRefreshedTokens = useCallback(
    (refreshed: AuthTokens, expectedRefreshToken: string): AuthTokens | null => {
      const current = tokensRef.current
      // A refresh that started before sign-out or an account switch must not
      // resurrect the old session.
      if (!current || current.userId !== refreshed.userId) return null
      // A concurrent refresh may already have stored this exact rotated pair.
      // Accept it instead of treating the other caller's successful rotation as
      // a sign-out.
      if (current.refreshToken !== expectedRefreshToken
        && current.refreshToken !== refreshed.refreshToken) {
        return null
      }
      if (current.refreshToken === refreshed.refreshToken) return refreshed
      tokensRef.current = refreshed
      setTokens(refreshed)
      return refreshed
    },
    [],
  )
  const storeRefreshedTokens = useCallback(
    (refreshed: AuthTokens, expectedRefreshToken: string): boolean =>
      acceptRefreshedTokens(refreshed, expectedRefreshToken) !== null,
    [acceptRefreshedTokens],
  )
  const [booting, setBooting] = useState(true)
  const [songs, setSongs] = useState<Song[]>([])
  const [likedSongs, setLikedSongs] = useState<Song[]>([])
  const [playlists, setPlaylists] = useState<PlaylistSummary[]>([])
  const [ratings, setRatings] = useState<Record<string, number>>({})
  const [smartPlaylists, setSmartPlaylists] = useState<SmartPlaylistSummary[]>([])
  const [libraryMeta, setLibraryMeta] = useState<LibraryMeta | null>(null)
  const [searchRevision, setSearchRevision] = useState(0)
  const [smartRevision, setSmartRevision] = useState(0)
  const [selectedSmart, setSelectedSmart] = useState<SmartPlaylistDetails | null>(null)
  const [tasteProfile, setTasteProfile] = useState<TasteProfile | null>(null)
  const [tasteBusy, setTasteBusy] = useState(false)
  const [tasteError, setTasteError] = useState('')
  const [selectedPlaylist, setSelectedPlaylist] = useState<PlaylistDetails | null>(null)
  const [playlistCoverVersion, setPlaylistCoverVersion] = useState(0)
  const [activeCollection, setActiveCollection] = useState('home')
  // A downloaded playlist is already on this device, so its copy is the page
  // until the server answers. Derived during render (not written into state by
  // an effect) so opening it never waits on a request that may never come back.
  const downloadedPlaylist = useMemo(() => {
    if (!isPlaylistCollection(activeCollection)) return null
    const saved = getOfflinePlaylist(activeCollection)
    return saved ? offlinePlaylistDetails(saved) : null
  }, [activeCollection, tokens?.userId])
  const shownPlaylist = selectedPlaylist?.id === activeCollection
    ? selectedPlaylist
    : downloadedPlaylist
  const [showProfile, setShowProfile] = useState(false)
  const [showMessages, setShowMessages] = useState(false)
  const [whatsNewVersion, setWhatsNewVersion] = useState<string | null>(null)
  const [messageUnread, setMessageUnread] = useState(0)
  const [messageUnreadVersion, setMessageUnreadVersion] = useState(0)
  const [messagePeer, setMessagePeer] = useState<MessagePerson | null>(null)
  const [quickChat, setQuickChat] = useState<MessagePerson | null>(null)
  const [profile, setProfile] = useState<AccountProfile | null>(null)
  const [profileLoading, setProfileLoading] = useState(false)
  const [profileError, setProfileError] = useState('')
  const [profileNotice, setProfileNotice] = useState('')
  const [loading, setLoading] = useState(() => readSession() !== null)
  const [libraryError, setLibraryError] = useState('')
  const [offlineMode, setOfflineMode] = useState(false)
  const [actionError, setActionError] = useState('')
  const [playlistNotice, setPlaylistNotice] = useState('')
  const [authError, setAuthError] = useState('')
  const [authBusy, setAuthBusy] = useState(false)
  const [authMode, setAuthMode] = useState<AuthMode>('login')
  const [serverUrl, setServerUrlState] = useState(getServerUrl())
  const [query, setQuery] = useState('')
  const [theme, setTheme] = useState<Theme>(readTheme)
  const [currentSong, setCurrentSong] = useState<Song | null>(null)
  const [radioStation, setRadioStation] = useState<RadioStation | null>(null)
  const isRadio = isRadioSong(currentSong)
  const playingRadioId = isRadio && currentSong ? currentSong.id.slice(RADIO_SONG_PREFIX.length) : null
  const [playbackQueue, setPlaybackQueue] = useState<Song[]>([])
  const [playbackQueueName, setPlaybackQueueName] = useState('Your library')
  const [playbackQueueIndex, setPlaybackQueueIndex] = useState(-1)
  const [shuffleEnabled, setShuffleEnabled] = useState(false)
  // The unshuffled order, kept so turning shuffle off can restore it.
  const originalQueueRef = useRef<Song[]>([])
  // Songs the listener queued with "Play next", in the order they were picked.
  // A new pick lands after that lane and before the rest of the queue, so
  // repeated picks play in the order asked for instead of last-in first-out.
  const playNextLaneRef = useRef<string[]>([])
  // The next track resolved for the crossfade standby deck. Keeping it here lets
  // a manual skip reuse that stream ticket and already-buffered deck instead of
  // fetching a second one while the listener waits.
  const preparedNextRef = useRef<PreparedCrossfadeTrack | null>(null)
  // Every startPlayback bumps this so a slow ticket response from an older skip
  // can never overwrite the track the listener actually selected.
  const playbackRequestRef = useRef(0)
  const flushPendingRef = useRef(false)
  const [playbackUrl, setPlaybackUrl] = useState('')
  const [playbackGainDb, setPlaybackGainDb] = useState<number | null>(null)
  const [playbackRevision, setPlaybackRevision] = useState(0)
  const [playbackBusy, setPlaybackBusy] = useState(false)
  const [playbackError, setPlaybackError] = useState('')
  const [duplicatePrompt, setDuplicatePrompt] = useState<DuplicatePrompt | null>(null)
  const [duplicateBusy, setDuplicateBusy] = useState(false)
  const [homeData, setHomeData] = useState<HomeData | null>(null)
  const [homeLoading, setHomeLoading] = useState(false)
  const [homeError, setHomeError] = useState('')
  const [homeNotice, setHomeNotice] = useState('')
  const [homeFilters, setHomeFilters] = useState<HomeFilters>(defaultHomeFilters)
  // The Up Next tuner applies to the radio that follows the current track.
  const [radioTuner, setRadioTuner] = useState<UpNextTuner>('all')
  const homeStale = useRef(true)
  const [homeVersion, setHomeVersion] = useState(0)
  // A nonce sent only by the Refresh picks button; the server turns it into a new
  // sampling seed so the shelf changes immediately.
  const [homeRefresh, setHomeRefresh] = useState<string | undefined>(undefined)
  // The Home shelves follow the listening profile. While the tab is open a
  // finished or skipped track refreshes them, but not more than once every 20s
  // so a quick run of skips cannot hammer the recommendation endpoint.
  const lastHomeRefreshRef = useRef(0)

  // Clears everything that belongs to the signed-in session. Used by the sign-out
  // button and by every automatic sign-out (expired token, another tab), so none
  // of them leaves covers, audio or a half-playing queue behind. Declared early so
  // the session effects below can call it.
  const resetSessionState = useCallback(() => {
    setSongs([])
    setLikedSongs([])
    setPlaylists([])
    setRatings({})
    setSmartPlaylists([])
    setLibraryMeta(null)
    setSearchRevision(0)
    setSmartRevision(0)
    setSelectedSmart(null)
    setTasteProfile(null)
    setTasteBusy(false)
    setTasteError('')
    setSelectedPlaylist(null)
    setHomeData(null)
    setHomeError('')
    homeStale.current = true
    setShowProfile(false)
    setShowMessages(false)
    setMessageUnread(0)
    setMessagePeer(null)
    setQuickChat(null)
    setProfile(null)
    setCurrentSong(null)
    setPlaybackUrl('')
    setPlaybackGainDb(null)
    setPlaybackError('')
    setPlaybackQueue([])
    setPlaybackQueueIndex(-1)
    setPlaybackQueueName('Your library')
    preparedNextRef.current = null
    playbackRequestRef.current += 1
    playNextLaneRef.current = []
    // The listening log and the radio queue belong to the previous account too:
    // a late finishActivePlay must not report its song under the new session.
    activePlayRef.current = null
    playSessionRef.current = null
    listenedSecondsRef.current = 0
    lastPositionRef.current = 0
    finishPlayRef.current = null
    radioReasonsRef.current.clear()
    radioAppendRef.current = null
    radioGenerationRef.current += 1
    radioSeedRef.current = null
    radioStartedAtRef.current = null
    radioAvoidRef.current = []
    localRadioQueueRef.current = []
    localRadioCursorRef.current = 0
    radioModeRef.current = false
    radioTunerRef.current = 'all'
    setRadioStation(null)
    setRadioTuner('all')
    setShuffleEnabled(false)
    setOfflineMode(false)
    clearMediaSession()
    setDuplicatePrompt(null)
    setQuery('')
    // Covers and avatars are keyed by id only; drop them so switching servers or
    // accounts never shows artwork from the previous one.
    clearCovers()
    clearAudioCache()
    clearAvatarCache()
    clearOfflineMemoryUrls()
    setOfflineAccount(null)
    // The desktop shell lives outside React: clear Discord RPC, the macOS Now
    // Playing entry and the Windows taskbar thumbnail on every sign-out.
    syncNativeMediaState({
      canPrevious: false,
      canNext: false,
      canSeek: false,
      canLike: false,
      liked: false,
      canShuffle: false,
      shuffle: false,
      playing: false,
      position: 0,
      duration: 0,
      title: '',
      artist: '',
      album: '',
      coverUrl: '',
      discordPresence: false,
      reassert: false,
    })
  }, [])

  // Jobs (imports, analysis, genre lookup) change the shelves and the facets
  // without touching the filters, so bump a version to make the Home effect run.
  const markHomeStale = useCallback(() => {
    homeStale.current = true
    setHomeVersion((version) => version + 1)
  }, [])
  // An explicit refresh re-rolls the shelf right away instead of waiting for the
  // three-hour rotation or the impression cooldown.
  const refreshHome = useCallback(() => {
    homeStale.current = true
    setHomeRefresh(`${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`)
    setHomeVersion((version) => version + 1)
  }, [])
  // Listening log: one session id per sitting plus the track playing right now, so
  // the server learns how much of it was heard when the next one starts.
  const playSessionRef = useRef<{ id: string; lastAt: number } | null>(null)
  const activePlayRef = useRef<{ songId: string; sessionId: string } | null>(null)
  const listenedSecondsRef = useRef(0)
  const lastPositionRef = useRef(0)
  const finishPlayRef = useRef<(() => void) | null>(null)
  const mediaTrackGenRef = useRef(0)
  // Tracks the radio appended, with the reason to show in the listening log.
  const radioReasonsRef = useRef(new Map<string, string>())
  // One radio request at a time; everyone waiting shares its result. The
  // generation makes an answer that arrives after a new queue started useless.
  const radioAppendRef = useRef<Promise<{ songs: Song[]; startIndex: number }> | null>(null)
  const radioGenerationRef = useRef(0)
  // A queue owned by the radio keeps RADIO_TAIL songs after the one playing.
  // Playlists and albums keep the length the user chose until they end. The ref
  // drives the radio fill; the state lets the player disable shuffle for it.
  const radioModeRef = useRef(false)
  const [radioMode, setRadioMode] = useState(false)
  // The track the queue started from (or the last one a playlist ended on). The
  // server leans toward its genre and towards what this listener usually plays
  // after it, so a new start changes the recommendations instead of repeating.
  const radioSeedRef = useRef<string | null>(null)
  // When the current station started, so the server's live window begins there
  // even if the first recommendation request beats the play row.
  const radioStartedAtRef = useRef<string | null>(null)
  const radioAvoidRef = useRef<string[]>([])
  // Liked songs and smart playlists can hold the whole library. A local radio
  // source feeds them into the queue one tail at a time instead of queueing
  // thousands of rows at once; the recommendation radio takes over at the end.
  const localRadioQueueRef = useRef<Song[]>([])
  const localRadioCursorRef = useRef(0)
  const playbackQueueRef = useRef<Song[]>([])
  const playbackQueueIndexRef = useRef(-1)
  useEffect(() => {
    playbackQueueRef.current = playbackQueue
    playbackQueueIndexRef.current = playbackQueueIndex
  })

  // Queue edits also write the refs immediately. A radio fill that resolves
  // between the edit and the next render must see the new queue; otherwise it
  // replaced the whole queue with the older snapshot and dropped the edit.
  function writeQueue(next: Song[]) {
    playbackQueueRef.current = next
    setPlaybackQueue(next)
  }

  function writeQueueIndex(next: number) {
    playbackQueueIndexRef.current = next
    setPlaybackQueueIndex(next)
  }

  function writeRadioMode(next: boolean) {
    radioModeRef.current = next
    setRadioMode(next)
  }

  // Shuffle only makes sense for a queue the listener chose (a playlist or an
  // album). A single library song and a Home recommendation hand the queue to
  // the radio, where the order is the recommender's, not the listener's.
  const shuffleAvailable = !isRadio && !radioMode && playbackQueue.length > 1
  // The filters every radio request uses. Home filters still drive a fresh start;
  // the tuner only overrides its own knobs until the queue is replaced.
  const radioFiltersRef = useRef<HomeFilters>(homeFilters)
  // The tail fill reads the tuner through a ref: a request started by the tap
  // must use the new mode before React commits the toolbar state.
  const radioTunerRef = useRef<UpNextTuner>('all')
  useEffect(() => {
    radioFiltersRef.current = upNextFilters(homeFilters, radioTuner)
    radioTunerRef.current = radioTuner
  }, [homeFilters, radioTuner])

  // The player's source follows the track that is actually playing: songs the
  // recommendation radio appended say so instead of keeping the original queue
  // name ("Recently played", a playlist and so on).
  const playbackSourceName = useMemo(() => {
    if (!currentSong) return playbackQueueName
    if (isRadioSong(currentSong)) return 'Radio'
    return radioReasonsRef.current.has(currentSong.id) ? 'Recommendations' : playbackQueueName
  }, [currentSong, playbackQueueName])

  useEffect(() => {
    finishPlayRef.current = () => finishActivePlay()
  })

  // The theme paints `::selection` in the accent, so a stray drag across the
  // tracklist reads as "every song got selected". Block text selection in the app
  // chrome; form fields and lyrics keep it so text can still be copied.
  useEffect(() => {
    function blockStraySelection(event: Event) {
      const target = event.target
      if (target instanceof Element
        && target.closest('input, textarea, select, [contenteditable="true"], .lyrics__scroll')) {
        return
      }
      event.preventDefault()
    }

    document.addEventListener('selectstart', blockStraySelection)
    return () => document.removeEventListener('selectstart', blockStraySelection)
  }, [])

  // Closing the window should still record what was heard of the last track.
  useEffect(() => {
    const flush = () => finishPlayRef.current?.()
    window.addEventListener('pagehide', flush)
    window.addEventListener('beforeunload', flush)
    return () => {
      window.removeEventListener('pagehide', flush)
      window.removeEventListener('beforeunload', flush)
    }
  }, [])
  const roleRefreshNeeded = useRef(sessionNeedsRoleRefresh())
  const playlistLoading = isPlaylistCollection(activeCollection)
    && shownPlaylist?.id !== activeCollection
    || (isSmartCollection(activeCollection)
      && selectedSmart?.id !== activeCollection.slice(smartCollectionPrefix.length))

  useEffect(() => {
    document.documentElement.dataset.theme = theme
    localStorage.setItem(themeKey, theme)
  }, [theme])

  useEffect(() => {
    const current = tokensRef.current
    if (!current || !roleRefreshNeeded.current) return
    roleRefreshNeeded.current = false
    refreshTokens(current.refreshToken)
      .then((refreshed) => storeRefreshedTokens(refreshed, current.refreshToken))
      .catch(() => undefined)
  }, [tokens?.userId, storeRefreshedTokens])

  useEffect(() => {
    const area = sessionArea()
    rememberAuthTokens(tokens)
    if (tokens) {
      area.setItem(sessionKey, JSON.stringify(tokens))
    } else {
      area.removeItem(sessionKey)
    }

    // Drop the per-tab copy older builds wrote so it never shadows the shared one.
    if (area !== sessionStorage) sessionStorage.removeItem(sessionKey)
  }, [tokens])

  // Keep tabs of the same browser in step: when one refreshes the token pair or
  // signs out, the others follow instead of replaying a token that is now stale.
  useEffect(() => {
    function onStorage(event: StorageEvent) {
      if (event.key !== sessionKey) return
      if (!event.newValue) {
        rememberAuthTokens(null)
        tokensRef.current = null
        setTokens(null)
        resetSessionState()
        return
      }

      try {
        const next = JSON.parse(event.newValue) as AuthTokens
        rememberAuthTokens(next)
        const current = tokensRef.current
        if (current && current.userId !== next.userId) {
          // Another tab signed in as someone else: drop this tab's library so it
          // never shows or writes the previous account's data under the new one.
          tokensRef.current = next
          setTokens(next)
          resetSessionState()
          return
        }
        setTokens((latest) => latest?.refreshToken === next.refreshToken ? latest : next)
      } catch {
        // Ignore a payload another build wrote in an unexpected shape.
      }
    }

    window.addEventListener('storage', onStorage)
    return () => window.removeEventListener('storage', onStorage)
  }, [resetSessionState])

  // Announce the client update once per installed build, after the first screen
  // is ready so the card never competes with the boot splash.
  useEffect(() => {
    if (!tokens || booting) return
    let active = true
    void resolveClientVersion(desktopShell).then((version) => {
      if (!active) return
      const pending = pendingWhatsNewVersion(version)
      if (pending) setWhatsNewVersion(pending)
    })
    return () => {
      active = false
    }
  }, [booting, tokens?.userId])

  const dismissWhatsNew = useCallback(() => {
    setWhatsNewVersion((current) => {
      if (current) markWhatsNewSeen(current)
      return null
    })
  }, [])

  // Hold the splash until the first screen can actually be used: the library and
  // Home data are in (signed in), or the sign-in form has mounted (signed out).
  // The deadline keeps an unreachable server from trapping the user behind it.
  useEffect(() => {
    if (!booting) return

    const ready = !tokens || !loading
    const wait = ready ? (tokens ? 900 : 1100) : 6000

    const timer = window.setTimeout(() => setBooting(false), wait)
    return () => window.clearTimeout(timer)
  }, [booting, loading, tokens?.userId])

  // Refresh a minute before the access token expires so a long idle session never
  // gets signed out by the first request after waking up.
  useEffect(() => {
    if (!tokens) return
    const expiresAt = Date.parse(tokens.accessTokenExpiresAt)
    if (Number.isNaN(expiresAt)) return

    const refreshIn = expiresAt - Date.now() - 60_000
    // Already expired: the next request refreshes on its own 401 instead.
    if (refreshIn <= 0) return

    const timer = window.setTimeout(() => {
      const current = tokensRef.current
      if (!current || current.refreshToken !== tokens.refreshToken) return
      refreshTokens(tokens.refreshToken)
        .then((refreshed) => storeRefreshedTokens(refreshed, tokens.refreshToken))
        .catch(() => undefined)
    }, Math.min(refreshIn, 2_000_000_000))
    return () => window.clearTimeout(timer)
  }, [tokens, storeRefreshedTokens])

  useEffect(() => {
    if (!tokens?.userId) return
    const session = tokensRef.current
    if (!session) return

    let active = true

    scanLibraryWithTimeout(session, 3_000)
      .then(loadLibraryForSession)
      .then((result) => {
        if (!active) return
        setSongs(result.songs)
        setLikedSongs(result.likedSongs)
        setPlaylists(result.playlists)
        setRatings(result.ratings)
        setSmartPlaylists(result.smartPlaylists)
        setLibraryMeta(result.meta)
        setOfflineMode(false)
        if (result.tokens.accessToken !== session.accessToken) {
          storeRefreshedTokens(result.tokens, session.refreshToken)
        }
      })
      .catch(async (error: unknown) => {
        if (!active) return

        if (error instanceof ApiError && error.status === 401) {
          rememberAuthTokens(null)
          tokensRef.current = null
          setTokens(null)
          resetSessionState()
          setAuthError('Your session expired. Please sign in again.')
          return
        }

        // Only a real connection failure switches to the downloaded playlists.
        // A 5xx or a 409 from a busy server shows a normal error instead of the
        // misleading "You are offline" banner.
        const downloaded = isOfflineError(error) ? getOfflinePlaylists() : []
        if (downloaded.length > 0) {
          setSongs(getOfflineSongs())
          setLikedSongs([])
          setPlaylists(getOfflineSummaries())
          setOfflineMode(true)
          setLibraryError('')
          // Home needs the server; open the downloaded playlists instead.
          setActiveCollection((current) => current === 'home' ? 'library' : current)
          return
        }

        if (active) {
          setLibraryError(error instanceof Error ? error.message : 'Could not load your library.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })

    return () => {
      active = false
    }
  }, [resetSessionState, tokens?.userId, storeRefreshedTokens])

  useEffect(() => {
    if (!tokens?.userId || !isPlaylistCollection(activeCollection)) {
      return
    }

    let active = true
    const loadPlaylist = async () => {
      const session = tokensRef.current
      if (!session) return
      try {
        let playlist: PlaylistDetails
        try {
          playlist = await getPlaylist(session.accessToken, activeCollection)
        } catch (error) {
          if (!(error instanceof ApiError) || error.status !== 401) throw error
          const refreshed = await refreshTokens(session.refreshToken)
          if (!active || !storeRefreshedTokens(refreshed, session.refreshToken)) return
          playlist = await getPlaylist(refreshed.accessToken, activeCollection)
        }
        if (active) setSelectedPlaylist(playlist)
      } catch (error) {
        // A failed refresh must not replace the downloaded copy with an error:
        // the local list is the playlist until the server answers again.
        if (getOfflinePlaylist(activeCollection)) return
        if (active) setLibraryError(error instanceof Error ? error.message : 'Could not load this playlist.')
      }
    }
    void loadPlaylist()

    return () => {
      active = false
    }
  }, [activeCollection, tokens?.userId, storeRefreshedTokens])

  useEffect(() => {
    if (!tokens?.userId || !isSmartCollection(activeCollection)) {
      setSelectedSmart(null)
      return
    }

    const smartId = activeCollection.slice(smartCollectionPrefix.length)
    let active = true
    const loadSmart = async () => {
      const session = tokensRef.current
      if (!session) return
      try {
        let detail: SmartPlaylistDetails
        try {
          detail = await getSmartPlaylist(session.accessToken, smartId)
        } catch (error) {
          if (!(error instanceof ApiError) || error.status !== 401) throw error
          const refreshed = await refreshTokens(session.refreshToken)
          if (!active || !storeRefreshedTokens(refreshed, session.refreshToken)) return
          detail = await getSmartPlaylist(refreshed.accessToken, smartId)
        }
        if (active) setSelectedSmart(detail)
      } catch (error) {
        if (active) {
          setLibraryError(error instanceof Error ? error.message : 'Could not load this smart playlist.')
        }
      }
    }
    void loadSmart()

    return () => {
      active = false
    }
  }, [activeCollection, smartRevision, tokens?.userId, storeRefreshedTokens])

  useEffect(() => {
    if (!tokens?.userId || activeCollection !== 'home' || !homeStale.current) return

    let active = true
    const loadHome = async () => {
      const session = tokensRef.current
      if (!session) return
      setHomeLoading(true)
      setHomeError('')
      // Only the Refresh picks button adds the nonce, so a normal load keeps the
      // request unchanged.
      const fetchHome = (accessToken: string) => homeRefresh
        ? getHome(accessToken, homeFilters, homeRefresh)
        : getHome(accessToken, homeFilters)
      try {
        let home: HomeData
        try {
          home = await fetchHome(session.accessToken)
        } catch (error) {
          if (!(error instanceof ApiError) || error.status !== 401) throw error
          const refreshed = await refreshTokens(session.refreshToken)
          if (!active || !storeRefreshedTokens(refreshed, session.refreshToken)) return
          home = await fetchHome(refreshed.accessToken)
        }
        if (!active) return
        homeStale.current = false
        setHomeData(home)
        // The nonce did its job; later loads return to the clock-based rotation.
        setHomeRefresh(undefined)
      } catch (error) {
        if (!active) return
        setHomeError(error instanceof ApiError && error.status === 404
          ? 'Recommendations need a newer server version. Restart the server to update it.'
          : error instanceof Error ? error.message : 'Could not load recommendations.')
      } finally {
        if (active) setHomeLoading(false)
      }
    }
    void loadHome()

    return () => {
      active = false
    }
  }, [activeCollection, homeFilters, homeRefresh, homeVersion, tokens?.userId, storeRefreshedTokens])

  function changeHomeFilters(patch: Partial<HomeFilters>) {
    setHomeFilters((current) => ({ ...current, ...patch }))
    // The effect only fetches when the shelf is stale.
    homeStale.current = true
  }

  async function handleRecommendationFeedback(song: Song, kind: RecommendationFeedback) {
    if (!tokens) return
    try {
      await withFreshAccessToken((accessToken) =>
        sendRecommendationFeedback(accessToken, song.id, kind))
      if (kind === 'less') {
        setHomeData((current) => current
          ? {
              ...current,
              recommended: current.recommended.filter((item) => item.song.id !== song.id),
              community: current.community?.filter((item) => item.song.id !== song.id),
            }
          : current)
      }
      // Recompute the shelves right away: the feedback changes the next mix.
      markHomeStale()
      setHomeNotice(kind === 'more'
        ? 'More like this is in your mix now.'
        : 'Got it — less like this.')
      window.setTimeout(() => setHomeNotice(''), 4000)
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not save that feedback.')
    }
  }

  const withFreshAccessToken = useCallback(
    async <T,>(action: (accessToken: string) => Promise<T>): Promise<T> => {
      const current = tokensRef.current
      if (!current) throw new Error('Sign in to manage your library.')
      try {
        return await action(current.accessToken)
      } catch (error) {
        if (!(error instanceof ApiError) || error.status !== 401) throw error
        let refreshed: AuthTokens
        try {
          refreshed = await refreshTokens(current.refreshToken)
        } catch (refreshError) {
          // The refresh token was revoked (another device signed out or the
          // password changed). Clear the session instead of leaving the logged-in
          // UI failing every request with 401 until a manual reload.
          if (refreshError instanceof ApiError && refreshError.status === 401) {
            rememberAuthTokens(null)
            tokensRef.current = null
            setTokens(null)
            resetSessionState()
            setAuthError('Your session expired. Please sign in again.')
          }
          throw refreshError
        }
        // The session may have been signed out or replaced while the refresh was in
        // flight; never resurrect a session the user just left. A concurrent refresh
        // that already stored this same rotated pair is not a sign-out.
        const accepted = acceptRefreshedTokens(refreshed, current.refreshToken)
        if (!accepted) {
          throw new ApiError('Signed out.', 401)
        }
        return action(accepted.accessToken)
      }
    },
    [acceptRefreshedTokens, resetSessionState],
  )

  // The Messages badge is shared by every tab: poll the unread count while the
  // session is open, and let Messages clear it as soon as a chat is read.
  useEffect(() => {
    if (!tokens?.userId) {
      return
    }

    let active = true
    const load = async () => {
      if (!tokensRef.current) return
      try {
        const result = await withFreshAccessToken(getUnreadMessageCount)
        if (active) setMessageUnread(result.count)
      } catch {
        // The next tick retries; a transient server restart must not hide the badge.
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), 25_000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [tokens?.userId, withFreshAccessToken])

  const refreshSmartPlaylists = useCallback(async () => {
    try {
      const list = await withFreshAccessToken((accessToken) => getSmartPlaylists(accessToken))
      setSmartPlaylists(list)
    } catch {
      // Keep the current list when the refresh fails; the library still works.
    }
    setSmartRevision((value) => value + 1)
    markHomeStale()
  }, [markHomeStale, withFreshAccessToken])

  useEffect(() => {
    if (!tokens?.userId) {
      setTasteProfile(null)
      return
    }
    let active = true
    void withFreshAccessToken((accessToken) => getTasteProfile(accessToken))
      .then((profile) => {
        if (active) setTasteProfile(profile)
      })
      .catch(() => {
        if (active) setTasteProfile(null)
      })
    return () => {
      active = false
    }
  }, [tokens?.userId, withFreshAccessToken])

  async function saveTaste(selection: TasteSelection) {
    setTasteBusy(true)
    setTasteError('')
    try {
      const next = await withFreshAccessToken((accessToken) =>
        updateTasteProfile(accessToken, selection))
      setTasteProfile(next)
      await refreshSmartPlaylists()
    } catch (error) {
      setTasteError(error instanceof Error ? error.message : 'Could not save your taste.')
    } finally {
      setTasteBusy(false)
    }
  }

  // Onboarding needs songs to offer anything; an empty server waits until the
  // admin adds music instead of showing an empty picker.
  const showTasteOnboarding = Boolean(tokens)
    && !booting
    && !loading
    && tasteProfile !== null
    && !tasteProfile.configured
    && (libraryMeta?.searchMode === 'paged' ? libraryMeta.songCount : songs.length) > 0

  // Warm the covers around the active track (previous 2 + current + next 8) so
  // both the player bar and the macOS notch swap artwork in the same frame.
  useEffect(() => {
    if (!tokens || isRadio || playbackQueue.length === 0) return
    const start = Math.max(0, playbackQueueIndex - 2)
    const end = Math.min(playbackQueue.length, playbackQueueIndex + 9)
    // A track can start long after the last request, so refresh the token before
    // warming: an expired token made the first song of a playlist fall back to
    // the app icon in the notch while later songs (warmed with a fresh token) worked.
    void withFreshAccessToken(async (accessToken) => {
      for (let index = start; index < end; index += 1) {
        const song = playbackQueue[index]
        if (!song) continue
        if (index >= playbackQueueIndex - 1 && index <= playbackQueueIndex + 2) {
          await loadMediaArtwork(accessToken, song.id)
        } else {
          await loadSongCover(accessToken, song.id)
        }
      }
    }).catch(() => undefined)
  }, [tokens, isRadio, playbackQueue, playbackQueueIndex, withFreshAccessToken])

  /**
   * Replays the listening-log writes kept on this device. A downloaded track
   * plays without the server, so a play heard while the connection was gone is
   * kept and sent here, in order, once the server answers again.
   */
  const flushPendingPlays = useCallback(async () => {
    const current = tokensRef.current
    if (!current) return
    if (flushPendingRef.current) return
    flushPendingRef.current = true
    try {
      const server = currentServerKey()
      const userId = current.userId
      for (const entry of pendingPlays(server, userId)) {
        // Stop if the signed-in account changed while the queue was replaying.
        if (tokensRef.current?.userId !== userId) return
        try {
          await withFreshAccessToken((accessToken) => entry.kind === 'play'
            ? recordPlay(accessToken, entry.songId, entry.start)
            : recordListened(accessToken, entry.songId, entry.result))
          forgetPendingPlays([entry.id])
        } catch (error) {
          const status = error instanceof ApiError ? error.status : 0
          // Unreachable, signed out, throttled or a server hiccup: keep this one
          // and the rest for a later attempt instead of losing listens.
          if (status === 0 || status === 401 || status === 403 || status === 429 || status >= 500) {
            return
          }
          // The request itself is invalid (deleted song, bad payload): drop it
          // instead of blocking the writes behind it.
          forgetPendingPlays([entry.id])
        }
      }
    } finally {
      flushPendingRef.current = false
    }
  }, [withFreshAccessToken])

  useEffect(() => {
    if (!tokens) return
    void flushPendingPlays()
    const onOnline = () => { void flushPendingPlays() }
    window.addEventListener('online', onOnline)
    return () => { window.removeEventListener('online', onOnline) }
  }, [flushPendingPlays, tokens])

  // Keep the songs around the one playing downloaded: the next six start from
  // disk instead of waiting for the server, and the two behind make "previous"
  // just as quick. The window follows every skip and the cache keeps nine tracks
  // at most, so a long radio session does not accumulate audio.
  const prefetchRunRef = useRef(0)
  const prefetchAbortRef = useRef<AbortController | null>(null)

  useEffect(() => {
    // A new window replaces the previous one, even when playback stops or moves
    // to a radio station: its downloads are no longer useful.
    const runId = prefetchRunRef.current + 1
    prefetchRunRef.current = runId
    prefetchAbortRef.current?.abort()
    prefetchAbortRef.current = null

    if (!currentSong || isRadioSong(currentSong)) {
      markPlayingSong(null)
      setProtectedAudioSongs([])
      return
    }

    markPlayingSong(currentSong.id)
    // The active song, the prepared next track and the previous one all have an
    // <audio> deck pointing at their blob URL; eviction must never revoke those.
    setProtectedAudioSongs([
      currentSong.id,
      playbackQueue[playbackQueueIndex + 1]?.id,
      playbackQueue[playbackQueueIndex - 1]?.id,
    ])
    if (playbackQueue.length === 0 || playbackQueueIndex < 0) return

    const upcoming = playbackQueue.slice(
      playbackQueueIndex + 1,
      playbackQueueIndex + 1 + audioPrefetchAhead,
    )
    const recent = playbackQueue.slice(
      Math.max(0, playbackQueueIndex - audioPrefetchBehind),
      playbackQueueIndex,
    )
    const window = [...upcoming, ...recent]
    if (window.length === 0) return

    // Covers are part of the track too: warming the same window means the queue
    // and the OS media widget paint the artwork as a track starts.
    void withFreshAccessToken(async (accessToken) => {
      await Promise.all(
        [currentSong, ...window].map((track) => loadSongCover(accessToken, track.id)),
      )
    })

    const controller = new AbortController()
    prefetchAbortRef.current = controller
    // Kept per window, not per component: a track still downloading for the
    // previous window must not make the new window skip it after the abort.
    const inFlight = new Set<string>()

    const load = async (track: Song) => {
      if (inFlight.has(track.id)) return
      inFlight.add(track.id)
      const cacheGeneration = audioCacheGeneration()
      try {
        if (getCachedAudioUrl(track.id)) return
        if (await loadCachedAudioUrl(track.id)) return
        const ticket = await withFreshAccessToken(
          (accessToken) => getPlaybackTicket(accessToken, track.id))
        if (controller.signal.aborted) return
        const response = await fetch(playbackUrlFor(ticket), { signal: controller.signal })
        if (!response.ok) return
        const blob = await response.blob()
        if (controller.signal.aborted || audioCacheGeneration() !== cacheGeneration) return
        await storeCachedAudio(track.id, blob, cacheGeneration, ticket.gainDb)
      } catch {
        // Best effort: the ticketed stream still plays when the track is needed.
      } finally {
        inFlight.delete(track.id)
      }
    }

    void (async () => {
      // Two at a time keeps the queue warm without saturating the connection,
      // so the track that is playing keeps enough bandwidth to start cleanly.
      const lanes = 2
      await Promise.all(Array.from({ length: lanes }, async (_, lane) => {
        for (let index = lane; index < window.length; index += lanes) {
          if (prefetchRunRef.current !== runId || controller.signal.aborted) return
          const track = window[index]
          if (track) await load(track)
        }
      }))
    })()
  }, [currentSong, playbackQueue, playbackQueueIndex, withFreshAccessToken])

  // Keep RADIO_TAIL songs queued after the current one. Topping the tail up on
  // every advance, instead of waiting for the queue to run dry, means reaching
  // the last known song never triggers a large recommendation fetch or a burst
  // of audio downloads. The queue helpers are rebuilt every render, so the
  // effect reaches the newest one through this ref.
  const extendRadioRef = useRef<(playFirst: boolean, count?: number) => void>(() => {})
  useEffect(() => {
    extendRadioRef.current = (playFirst, count) => { void extendQueueWithRadio(playFirst, count) }
  })

  useEffect(() => {
    if (!tokens || !currentSong || isRadioSong(currentSong)) return
    if (!radioModeRef.current || playbackQueueIndex < 0) return
    const remaining = playbackQueue.length - 1 - playbackQueueIndex
    if (remaining >= RADIO_TAIL) return
    if (radioAppendRef.current) return
    extendRadioRef.current(false, RADIO_TAIL - remaining)
  }, [currentSong, playbackQueue.length, playbackQueueIndex, tokens])

  function handlePlaylistCopied(playlist: PlaylistSummary) {
    setPlaylists((current) =>
      [...current.filter((item) => item.id !== playlist.id), playlist]
        .sort((left, right) => left.name.localeCompare(right.name)))
  }

  async function handleInvitePlaylistMember(playlistId: string, username: string): Promise<void> {
    await withFreshAccessToken((accessToken) =>
      addPlaylistMember(accessToken, playlistId, username))
    await reloadPlaylistDetails(playlistId)
  }

  async function handleRemovePlaylistMember(playlistId: string, memberUserId: string): Promise<void> {
    await withFreshAccessToken((accessToken) =>
      removePlaylistMember(accessToken, playlistId, memberUserId))
    await reloadPlaylistDetails(playlistId)
  }

  async function reloadPlaylistDetails(playlistId: string) {
    const details = await withFreshAccessToken((accessToken) =>
      getPlaylist(accessToken, playlistId))
    setSelectedPlaylist((current) => (current?.id === playlistId ? details : current))
  }

  async function refreshCollections() {
    const [nextLikes, nextPlaylists] = await withFreshAccessToken((accessToken) =>
      Promise.all([getLikedSongs(accessToken), getPlaylists(accessToken)]))
    setLikedSongs(nextLikes)
    setPlaylists(nextPlaylists)
  }

  async function handleOpenProfile() {
    setShowMessages(false)
    setShowProfile(true)
    setProfileError('')
    setProfileNotice('')

    // Always refresh: the profile may have changed on another device while the
    // cached copy was still loaded in this session.
    setProfileLoading(true)
    try {
      setProfile(await withFreshAccessToken((accessToken) => getAccountProfile(accessToken)))
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not load your profile.')
    } finally {
      setProfileLoading(false)
    }
  }

  async function handleUpdateEmail(email: string): Promise<boolean> {
    setProfileError('')
    setProfileNotice('')
    const normalizedEmail = email.trim().toLowerCase()
    try {
      await withFreshAccessToken((accessToken) => updateAccountEmail(accessToken, normalizedEmail))
      setProfile((current) => current ? { ...current, email: normalizedEmail } : current)
      setProfileNotice('Email address updated.')
      return true
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not update your email address.')
      return false
    }
  }

  async function handleChangePassword(
    currentPassword: string,
    newPassword: string,
  ): Promise<boolean> {
    setProfileError('')
    setProfileNotice('')
    try {
      const updatedTokens = await withFreshAccessToken((accessToken) =>
        changeAccountPassword(accessToken, currentPassword, newPassword))
      const current = tokensRef.current
      if (!current
        || current.userId !== updatedTokens.userId
        || !acceptRefreshedTokens(updatedTokens, current.refreshToken)) {
        return false
      }
      setProfileNotice('Password updated. Your other sessions have been signed out.')
      return true
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not update your password.')
      return false
    }
  }

  async function handleUploadAvatar(file: File): Promise<boolean> {
    setProfileError('')
    setProfileNotice('')
    try {
      await withFreshAccessToken((accessToken) => uploadAvatar(accessToken, file))
      if (tokens) clearAvatarCache(tokens.userId)
      setProfile((current) => (current ? { ...current, hasAvatar: true } : current))
      setProfileNotice('Profile picture updated.')
      return true
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not update your picture.')
      return false
    }
  }

  async function handleRemoveAvatar(): Promise<boolean> {
    setProfileError('')
    setProfileNotice('')
    try {
      await withFreshAccessToken((accessToken) => deleteAvatar(accessToken))
      if (tokens) clearAvatarCache(tokens.userId)
      setProfile((current) => (current ? { ...current, hasAvatar: false } : current))
      setProfileNotice('Profile picture removed.')
      return true
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not remove your picture.')
      return false
    }
  }

  async function handleDeleteAccount(): Promise<boolean> {
    setProfileError('')
    setProfileNotice('')
    try {
      await withFreshAccessToken((accessToken) => deleteAccount(accessToken))
      setProfile(null)
      // The server already deleted every token and device for this account.
      void handleLogout(false)
      return true
    } catch (error) {
      setProfileError(error instanceof Error ? error.message : 'Could not delete your account.')
      return false
    }
  }

  async function handleAuth(
    username: string,
    email: string,
    password: string,
    inviteCode: string,
  ) {
    setAuthBusy(true)
    setAuthError('')
    setLibraryError('')
    try {
      const result = authMode === 'login'
        ? await login(username, password)
        : await registerAccount(username, email, password, inviteCode)
      setLoading(true)
      setActiveCollection('home')
      setShowProfile(false)
      setProfile(null)
      homeStale.current = true
      setHomeData(null)
      rememberUsername(getServerUrl(), result.username)
      // Remember it before any screen can start refreshing this session.
      rememberAuthTokens(result)
      setTokens(result)
    } catch (error) {
      setAuthError(error instanceof Error ? error.message : 'Could not sign in.')
    } finally {
      setAuthBusy(false)
    }
  }

  function handleChangeServer(origin: string) {
    if (origin === getServerUrl()) return
    // Accounts and tokens belong to one server, so drop the old session first.
    const refreshToken = tokensRef.current?.refreshToken
    if (refreshToken) void logout(refreshToken).catch(() => undefined)
    setServerUrl(origin)
    setServerUrlState(origin)
    setAuthError('')
    void handleLogout(false)
  }

  // Clears everything that belongs to the signed-in session. Used by the sign-out
  // button and by the automatic sign-out when the refresh token is rejected, so
  // neither path leaves covers, audio or a half-playing queue behind.
  async function handleLogout(revoke = true) {
    const currentSession = tokensRef.current
    const refreshToken = currentSession?.refreshToken
    // Take this window offline immediately and stop publishing playback, so a
    // signed-out desktop does not keep a stale presence or Now Playing entry.
    if (currentSession) {
      void clearPresence(currentSession.accessToken, getClientId()).catch(() => undefined)
    }
    rememberAuthTokens(null)
    tokensRef.current = null
    setTokens(null)
    resetSessionState()
    if (!refreshToken || !revoke) return

    try {
      await logout(refreshToken)
    } catch {
      setAuthError('Signed out here, but the server could not revoke this refresh token.')
    }
  }

  const reloadSongs = useCallback(async () => {
    const session = tokensRef.current
    if (!session) return
    const sessionUserId = session.userId
    setLoading(true)
    setLibraryError('')
    try {
      const scannedTokens = await scanLibraryForSession(session)
      const result = await loadLibraryForSession(scannedTokens)
      // The account may have signed out or changed while the library loaded.
      if (tokensRef.current?.userId !== sessionUserId) return
      setSongs(result.songs)
      setLikedSongs(result.likedSongs)
      setPlaylists(result.playlists)
      setRatings(result.ratings)
      setSmartPlaylists(result.smartPlaylists)
      setLibraryMeta(result.meta)
      setOfflineMode(false)
      if (result.tokens.accessToken !== session.accessToken) {
        storeRefreshedTokens(result.tokens, session.refreshToken)
      }
      if (isPlaylistCollection(activeCollection)) {
        const detail = await getPlaylist(result.tokens.accessToken, activeCollection)
        setSelectedPlaylist(detail)
      }
      // A rescan can add or re-read tracks, so the Home shelf (and its reasons)
      // must be rebuilt instead of keeping the recommendation set from before it.
      markHomeStale()
    } catch (error) {
      if (tokensRef.current?.userId !== sessionUserId) return
      if (error instanceof ApiError && error.status === 401) {
        rememberAuthTokens(null)
        tokensRef.current = null
        setTokens(null)
        resetSessionState()
        setAuthError('Your session expired. Please sign in again.')
      } else {
        setLibraryError(error instanceof Error ? error.message : 'Could not load your library.')
      }
    } finally {
      setLoading(false)
    }
  }, [activeCollection, markHomeStale, resetSessionState, storeRefreshedTokens])

  useEffect(() => {
    if (!tokens?.userId) return

    let wasVisible = document.visibilityState === 'visible'
    let checkInFlight = false
    async function checkLibraryVersion() {
      if (checkInFlight) return
      const session = tokensRef.current
      if (!session) return
      checkInFlight = true
      try {
        // A connection that came back while the downloaded playlists were showing
        // must reload from the server instead of keeping the offline snapshot.
        if (offlineMode) {
          await reloadSongs()
          return
        }
        // The server watches the music folder itself; a resume only needs the
        // small meta response to know whether the library changed.
        const meta = await withFreshAccessToken((accessToken) => getLibraryMeta(accessToken))
        const current = libraryMeta
        if (!current) return
        if (meta.libraryVersion !== current.libraryVersion
          || meta.searchMode !== current.searchMode) {
          await reloadSongs()
          return
        }
        const differs = (key: keyof LibraryMeta) => {
          const next = meta[key]
          const previous = current[key]
          return (next ?? '') !== (previous ?? '')
        }
        const tasks: Promise<unknown>[] = []
        if (differs('likedVersion')) {
          tasks.push(withFreshAccessToken(getLikedSongs).then((likes) => {
            setLikedSongs(likes)
            // A like from another device also steers the Home shelves.
            markHomeStale()
          }))
        }
        if (differs('ratingsVersion')) {
          tasks.push(withFreshAccessToken((accessToken) => getRatings(accessToken))
            .catch(() => null)
            .then((list) => {
              if (!list) return
              const next: Record<string, number> = {}
              for (const item of list) next[item.songId] = item.rating
              setRatings(next)
            }))
        }
        if (differs('playlistsVersion')) {
          tasks.push((async () => {
            const [nextLikes, nextPlaylists, nextSmart] = await withFreshAccessToken((accessToken) =>
              Promise.all([
                getLikedSongs(accessToken),
                getPlaylists(accessToken),
                getSmartPlaylists(accessToken).catch(() => null),
              ]))
            setLikedSongs(nextLikes)
            setPlaylists(nextPlaylists)
            if (nextSmart) setSmartPlaylists(nextSmart)
            if (isPlaylistCollection(activeCollection)) {
              const detail = await withFreshAccessToken((accessToken) =>
                getPlaylist(accessToken, activeCollection))
              setSelectedPlaylist(detail)
            }
          })())
        }
        if (differs('messagesVersion')) {
          tasks.push(withFreshAccessToken(getUnreadMessageCount)
            .then((result) => {
              setMessageUnread(result.count)
              // Let an open chat pick up the new message right away.
              setMessageUnreadVersion((value) => value + 1)
            })
            .catch(() => undefined))
        }
        if (differs('profileVersion')) {
          tasks.push((async () => {
            const taste = await withFreshAccessToken(getTasteProfile).catch(() => null)
            if (taste) setTasteProfile(taste)
            if (showProfile) {
              setProfile(await withFreshAccessToken((accessToken) => getAccountProfile(accessToken)))
            } else {
              // Reload the profile next time it opens instead of showing old data.
              setProfile(null)
            }
          })())
        }
        if (differs('homeVersion')) {
          markHomeStale()
        }
        await Promise.allSettled(tasks)
        setLibraryMeta((previous) => (previous ? { ...previous, ...meta } : meta))
      } catch {
        // Keep the loaded library when the background check fails; the next
        // resume retries.
      } finally {
        checkInFlight = false
      }
    }
    function refreshWhenVisible() {
      const isVisible = document.visibilityState === 'visible'
      if (isVisible && !wasVisible) void checkLibraryVersion()
      wasVisible = isVisible
    }
    function refreshOnFocus() {
      if (document.visibilityState === 'visible') void checkLibraryVersion()
    }
    function refreshOnOnline() {
      void checkLibraryVersion()
    }

    document.addEventListener('visibilitychange', refreshWhenVisible)
    window.addEventListener('focus', refreshOnFocus)
    window.addEventListener('online', refreshOnOnline)
    // A window kept focusable on a second monitor never fires focus or
    // visibility events, so check the cheap meta response on a slow timer too.
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') void checkLibraryVersion()
    }, 60_000)
    return () => {
      document.removeEventListener('visibilitychange', refreshWhenVisible)
      window.removeEventListener('focus', refreshOnFocus)
      window.removeEventListener('online', refreshOnOnline)
      window.clearInterval(timer)
    }
  }, [activeCollection, libraryMeta, markHomeStale, offlineMode, reloadSongs, showProfile, tokens?.userId, withFreshAccessToken])

  async function handleCreatePlaylist(name: string) {
    setActionError('')
    try {
      const playlist = await withFreshAccessToken((accessToken) => createPlaylist(accessToken, name))
      await refreshCollections()
      setActiveCollection(playlist.id)
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not create the playlist.')
    }
  }

  /** Rebuilds a playlist from a portable file, keeping only the songs this server has. */
  async function handleImportPlaylistFile(file: File) {
    setActionError('')
    setPlaylistNotice('')
    try {
      const text = await file.text()
      const fallbackName = file.name.replace(/\.[^.]+$/, '') || 'Imported playlist'
      const parsed = parsePlaylistFile(text, fallbackName)
      // In paged mode `songs` is intentionally empty; fetch the full list once
      // for matching so importing a playlist file still works.
      const sourceSongs = libraryMeta?.searchMode === 'paged' && songs.length === 0
        ? await withFreshAccessToken((accessToken) => getSongs(accessToken))
        : songs
      const { songs: matched, missing } = matchPlaylistSongs(parsed, sourceSongs)
      if (matched.length === 0) {
        setActionError(`No song from “${parsed.name}” is in this library.`)
        return
      }
      const created = await withFreshAccessToken((accessToken) =>
        createPlaylist(accessToken, parsed.name))
      for (const song of matched) {
        await withFreshAccessToken((accessToken) =>
          addSongToPlaylist(accessToken, created.id, song.id, true))
      }
      await refreshCollections()
      setActiveCollection(created.id)
      setPlaylistNotice(missing.length === 0
        ? `Imported “${parsed.name}” with ${matched.length} song${matched.length === 1 ? '' : 's'}.`
        : `Imported “${parsed.name}” with ${matched.length} of ${parsed.songs.length} songs; ${missing.length} not in this library.`)
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not import that playlist file.')
    }
  }

  async function handleDeletePlaylist(playlistId: string) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => deletePlaylist(accessToken, playlistId))
      // The playlist is gone from the server, so its downloaded copy would be
      // unreachable; drop it unless another download still needs the files.
      await removeOfflinePlaylist(playlistId).catch(() => undefined)
      await refreshCollections()
      if (activeCollection === playlistId) setActiveCollection('home')
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not delete the playlist.')
    }
  }

  async function handleLeavePlaylist(playlistId: string) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => leavePlaylist(accessToken, playlistId))
      // A playlist the listener left cannot be opened again, so its downloaded
      // copy is an orphan unless another download shares the files.
      await removeOfflinePlaylist(playlistId).catch(() => undefined)
      await refreshCollections()
      if (activeCollection === playlistId) {
        setSelectedPlaylist(null)
        setActiveCollection('library')
      }
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not leave the playlist.')
    }
  }

  async function handleSetPlaylistVisibility(playlistId: string, isPublic: boolean) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) =>
        setPlaylistVisibility(accessToken, playlistId, isPublic))
      setPlaylists((current) => current.map((playlist) =>
        playlist.id === playlistId ? { ...playlist, isPublic } : playlist))
      setSelectedPlaylist((current) => current && current.id === playlistId
        ? { ...current, isPublic }
        : current)
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not change the playlist visibility.')
    }
  }

  function setPlaylistHasCover(playlistId: string, hasCover: boolean) {
    setPlaylists((current) => current.map((playlist) =>
      playlist.id === playlistId ? { ...playlist, hasCover } : playlist))
    setSelectedPlaylist((current) => current && current.id === playlistId
      ? { ...current, hasCover }
      : current)
    setPlaylistCoverVersion((version) => version + 1)
  }

  async function handleUploadPlaylistCover(playlistId: string, file: File): Promise<boolean> {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => uploadPlaylistCover(accessToken, playlistId, file))
      setPlaylistHasCover(playlistId, true)
      return true
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not update the playlist cover.')
      return false
    }
  }

  async function handleRemovePlaylistCover(playlistId: string): Promise<boolean> {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => deletePlaylistCover(accessToken, playlistId))
      setPlaylistHasCover(playlistId, false)
      return true
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not remove the playlist cover.')
      return false
    }
  }

  async function handleDeleteSong(songId: string): Promise<boolean> {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => deleteSong(accessToken, songId))
      setSearchRevision((revision) => revision + 1)
      setSongs((currentSongs) => currentSongs.filter((song) => song.id !== songId))
      setLikedSongs((currentSongs) => currentSongs.filter((song) => song.id !== songId))
      setLibraryMeta((current) => current
        ? { ...current, songCount: Math.max(0, current.songCount - 1) }
        : current)
      const deletedQueueIndex = playbackQueue.findIndex((song) => song.id === songId)
      setPlaybackQueue((currentQueue) => currentQueue.filter((song) => song.id !== songId))
      originalQueueRef.current = originalQueueRef.current.filter((song) => song.id !== songId)
      if (deletedQueueIndex >= 0 && deletedQueueIndex < playbackQueueIndex) {
        setPlaybackQueueIndex((currentIndex) => Math.max(0, currentIndex - 1))
      }
      if (currentSong?.id === songId) {
        setCurrentSong(null)
        setPlaybackUrl('')
        setPlaybackError('')
        setPlaybackQueue([])
        setPlaybackQueueIndex(-1)
      }

      try {
        await refreshCollections()
        if (isPlaylistCollection(activeCollection)) {
          const playlist = await withFreshAccessToken((accessToken) =>
            getPlaylist(accessToken, activeCollection))
          setSelectedPlaylist(playlist)
        }
      } catch (error) {
        setActionError(error instanceof Error
          ? `Song deleted, but the library could not be refreshed: ${error.message}`
          : 'Song deleted, but the library could not be refreshed.')
      }
      return true
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not delete this song.')
      return false
    }
  }

  async function handleUpdateSong(songId: string, edit: SongEdit): Promise<void> {
    const updated = await withFreshAccessToken((accessToken) => updateSong(accessToken, songId, edit))
    setSearchRevision((revision) => revision + 1)
    setSongs((current) => replaceSong(current, updated))
    setLikedSongs((current) => replaceSong(current, updated))
    setSelectedPlaylist((current) => current
      ? { ...current, songs: replaceSong(current.songs, updated) }
      : current)
    setCurrentSong((current) => current?.id === updated.id ? updated : current)
    setPlaybackQueue((current) => replaceSong(current, updated))
    setHomeData((current) => current
      ? {
          ...current,
          recommended: current.recommended.map((item) =>
            item.song.id === updated.id ? { ...item, song: updated } : item),
          recentlyPlayed: replaceSong(current.recentlyPlayed, updated),
          recommendedAlbums: (current.recommendedAlbums ?? []).map((album) => ({
            ...album,
            songs: replaceSong(album.songs, updated),
          })),
        }
      : current)
  }

  /**
   * Id of the current listening session. A gap longer than half an hour starts a
   * new sitting, which is what session-based analysis expects.
   */
  function currentPlaySession(): string {
    const now = Date.now()
    const current = playSessionRef.current
    if (current && now - current.lastAt <= 30 * 60_000) {
      current.lastAt = now
      return current.id
    }

    const created = { id: createId(), lastAt: now }
    playSessionRef.current = created
    return created.id
  }

  /** Where the play started, so a shelf or a playlist can be credited for it. */
  function playContextFor(song: Song, sessionId: string): PlayStart {
    const base: PlayStart = { sessionId, device: desktopShell ? 'desktop' : 'web' }
    // The radio keeps playing after a queue ends, on whatever screen is open.
    const radioReason = radioReasonsRef.current.get(song.id)
    if (radioReason) {
      return { ...base, source: 'recommendation', recommendationReason: radioReason }
    }

    if (showProfile) return { ...base, source: 'profile' }
    if (activeCollection === 'home') {
      const rank = homeData?.recommended.findIndex((item) => item.song.id === song.id) ?? -1
      if (homeData && rank >= 0) {
        return {
          ...base,
          source: 'recommendation',
          recommendationReason: homeData.recommended[rank].reason,
          recommendationRank: rank,
        }
      }

      return { ...base, source: 'home' }
    }

    if (activeCollection === 'liked') return { ...base, source: 'liked' }
    const playlist = playlists.find((item) => item.id === activeCollection)
    if (playlist) return { ...base, source: 'playlist', sourceId: playlist.id }
    return { ...base, source: 'library' }
  }

  /** Accumulates the seconds actually heard, ignoring the jumps made by a seek. */
  function handlePlaybackTime(position: number) {
    const delta = position - lastPositionRef.current
    if (activePlayRef.current && delta > 0 && delta <= 2) {
      listenedSecondsRef.current += delta
    }

    lastPositionRef.current = position
  }

  /**
   * Sends a play to the listening log. A lost connection keeps it on this
   * device instead of dropping it, so a downloaded track heard offline still
   * counts once the server answers again.
   */
  function recordPlayOrQueue(songId: string, start: PlayStart) {
    const current = tokensRef.current
    if (!current) return
    void withFreshAccessToken((accessToken) => recordPlay(accessToken, songId, start))
      .catch((error: unknown) => {
        // Only a lost connection is worth replaying; a request the server itself
        // rejected would fail again.
        if (!(error instanceof ApiError) || error.status !== 0) return
        queuePendingPlay(currentServerKey(), current.userId, { kind: 'play', songId, start })
      })
  }

  /** Ends the current track in the listening log with the seconds actually heard. */
  function finishActivePlay() {
    const active = activePlayRef.current
    if (!active) return
    activePlayRef.current = null
    const listened = Math.round(listenedSecondsRef.current)
    listenedSecondsRef.current = 0
    lastPositionRef.current = 0
    if (!tokens) return
    const result = {
      sessionId: active.sessionId,
      listenedSeconds: listened,
      // The server recomputes both flags from the duration when it knows it.
      completed: listened >= 30,
      skipped: listened < 30,
    } satisfies PlayResult
    void withFreshAccessToken((accessToken) => recordListened(accessToken, active.songId, result))
      .then(() => {
        // A skip or a finished track changes the listening profile. Only the Home
        // tab shows that profile, and only it needs the new mix right away.
        if (activeCollection !== 'home') return
        const now = Date.now()
        if (now - lastHomeRefreshRef.current < 20_000) return
        lastHomeRefreshRef.current = now
        markHomeStale()
      })
      .catch((error: unknown) => {
        const current = tokensRef.current
        if (!current || !(error instanceof ApiError) || error.status !== 0) return
        queuePendingPlay(currentServerKey(), current.userId, {
          kind: 'listened',
          songId: active.songId,
          result,
        })
      })
  }

  async function startPlayback(song: Song) {
    if (!tokens) return
    const request = playbackRequestRef.current + 1
    playbackRequestRef.current = request
    const preparedNext = preparedNextRef.current
    preparedNextRef.current = null
    // A blob URL evicted from the audio cache is dead: fall back to a fresh
    // ticket instead of starting the standby deck from a revoked source.
    const preparedForSong = preparedNext?.song.id === song.id
      && !preparedTrackExpired(preparedNext)
      && (!preparedNext.url.startsWith('blob:') || isCachedAudioUrl(preparedNext.url))
      ? preparedNext
      : null
    // A normal song always replaces whatever radio station was playing.
    setRadioStation(null)
    // A click that lands while a button is being disabled can leave a text
    // selection behind; the accent-coloured selection looks like the whole list
    // was selected, so drop it as soon as playback starts.
    const selection = window.getSelection()
    if (selection && !selection.isCollapsed) selection.removeAllRanges()
    // The track that was playing ends here, with the seconds it was actually heard.
    finishActivePlay()
    setPlaybackBusy(true)
    setPlaybackError('')
    setPlaybackUrl('')
    setCurrentSong(song)
    const mediaGen = ++mediaTrackGenRef.current
    const cachedArtwork = getCachedMediaArtwork(coverKeys.song(song.id))
    // Push the new track immediately with its cached data URL (or clear the
    // previous cover when uncached) so the notch never lingers on the old art.
    setMediaSessionTrack(song, cachedArtwork)
    try {
      // A skip to the track the crossfade already resolved reuses that URL and
      // its buffered standby deck, avoiding a second ticket round trip.
      if (preparedForSong) {
        const sessionId = currentPlaySession()
        activePlayRef.current = { songId: song.id, sessionId }
        homeStale.current = true
        if (!cachedArtwork) {
          void withFreshAccessToken((accessToken) => loadMediaArtwork(accessToken, song.id))
            .then((resolved) => {
              if (mediaTrackGenRef.current !== mediaGen) return
              if (resolved) setMediaSessionTrack(song, resolved)
            })
            .catch(() => undefined)
        }
        setMediaSessionPlaybackState('playing')
        recordPlayOrQueue(song.id, playContextFor(song, sessionId))
        markPlayingSong(song.id)
        setPlaybackUrl(preparedForSong.url)
        setPlaybackGainDb(preparedForSong.gainDb)
        setPlaybackRevision((revision) => revision + 1)
        return
      }

      // A downloaded track plays from this device even when the server is away;
      // the listening log catches up the next time the server answers.
      if (isSongDownloaded(song.id)) {
        const offlineAudio = await offlineSongUrl(song.id)
        if (playbackRequestRef.current !== request) return
        if (offlineAudio) {
          const sessionId = currentPlaySession()
          activePlayRef.current = { songId: song.id, sessionId }
          homeStale.current = true
          // The offline branch used to return before publishing artwork, so the
          // webview Media Session (notch, lock screen) kept an empty cover even
          // though the UI could fetch it.
          if (!cachedArtwork) {
            void withFreshAccessToken((accessToken) => loadMediaArtwork(accessToken, song.id))
              .then((resolved) => {
                if (mediaTrackGenRef.current !== mediaGen) return
                if (resolved) setMediaSessionTrack(song, resolved)
              })
              .catch(() => undefined)
          }
          setMediaSessionPlaybackState('playing')
          recordPlayOrQueue(song.id, playContextFor(song, sessionId))
          markPlayingSong(song.id)
          setPlaybackUrl(offlineAudio)
          setPlaybackGainDb(offlineSongGain(song.id))
          setPlaybackRevision((revision) => revision + 1)
          return
        }
      }

      // A prefetched track is already in memory. Start it before asking for a
      // ticket: skipping then needs no round trip, which is what made playback
      // feel slow when the link to the server was busy.
      const prefetchedAudio = getCachedAudioUrl(song.id)
      if (prefetchedAudio) {
        const sessionId = currentPlaySession()
        activePlayRef.current = { songId: song.id, sessionId }
        homeStale.current = true
        if (!cachedArtwork) {
          void withFreshAccessToken((accessToken) => loadMediaArtwork(accessToken, song.id))
            .then((resolved) => {
              if (mediaTrackGenRef.current !== mediaGen) return
              if (resolved) setMediaSessionTrack(song, resolved)
            })
            .catch(() => undefined)
        }
        setMediaSessionPlaybackState('playing')
        recordPlayOrQueue(song.id, playContextFor(song, sessionId))
        markPlayingSong(song.id)
        setPlaybackUrl(prefetchedAudio)
        setPlaybackGainDb(getCachedAudioGain(song.id))
        setPlaybackRevision((revision) => revision + 1)
        return
      }

      let activeToken = tokens.accessToken
      const ticket = await withFreshAccessToken((accessToken) => {
        activeToken = accessToken
        return getPlaybackTicket(accessToken, song.id)
      })
      // Another skip or a new selection started while this ticket was in flight.
      if (playbackRequestRef.current !== request) return
      const sessionId = currentPlaySession()
      activePlayRef.current = { songId: song.id, sessionId }
      homeStale.current = true
      if (!cachedArtwork) {
        const fallbackUrl = ticket.ticket
          ? new URL(
            `${apiUrl(`/api/songs/${encodeURIComponent(song.id)}/artwork`)}?ticket=${encodeURIComponent(ticket.ticket)}`,
            window.location.origin,
          ).href
          : null
        void loadMediaArtwork(activeToken, song.id).then((resolved) => {
          if (mediaTrackGenRef.current !== mediaGen) return
          const artwork = resolved ?? fallbackUrl
          if (artwork) setMediaSessionTrack(song, artwork)
        })
      }
      setMediaSessionPlaybackState('playing')
      recordPlayOrQueue(song.id, playContextFor(song, sessionId))
      // Stream straight away. Reading the disk cache here put the Cache Storage
      // latency on every start (noticeable in the Windows and Linux webviews);
      // the prefetch warms the upcoming tracks into memory instead.
      markPlayingSong(song.id)
      setPlaybackUrl(playbackUrlFor(ticket))
      setPlaybackGainDb(ticket.gainDb ?? null)
      setPlaybackRevision((revision) => revision + 1)
    } catch (error) {
      if (playbackRequestRef.current === request) {
        setPlaybackError(error instanceof Error ? error.message : 'Could not start playback.')
      }
    } finally {
      if (playbackRequestRef.current === request) setPlaybackBusy(false)
    }
  }

  /**
   * Resolves the next queued track (audio URL and gain) so the idle deck can
   * buffer it while the current track is still playing. Does not advance state.
   */
  async function prepareCrossfadeNextTrack(): Promise<PreparedCrossfadeTrack | null> {
    if (!tokens || isRadioSong(currentSong)) return null
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (index < 0) return null
    const nextSong = queue[index + 1]
    if (!nextSong || isRadioSong(nextSong)) {
      preparedNextRef.current = null
      return null
    }
    const preparedForTrack = (track: PreparedCrossfadeTrack) => {
      preparedNextRef.current = track
      return track
    }
    try {
      if (isSongDownloaded(nextSong.id)) {
        const offlineAudio = await offlineSongUrl(nextSong.id)
        if (offlineAudio) {
          return preparedForTrack({
            song: nextSong,
            index: index + 1,
            url: offlineAudio,
            gainDb: offlineSongGain(nextSong.id),
          })
        }
      }
      const cachedAudio = getCachedAudioUrl(nextSong.id) ?? await loadCachedAudioUrl(nextSong.id)
      if (cachedAudio) {
        return preparedForTrack({
          song: nextSong,
          index: index + 1,
          url: cachedAudio,
          gainDb: getCachedAudioGain(nextSong.id),
        })
      }
      const ticket = await withFreshAccessToken((accessToken) => getPlaybackTicket(accessToken, nextSong.id))
      return preparedForTrack({
        song: nextSong,
        index: index + 1,
        url: playbackUrlFor(ticket),
        gainDb: ticket.gainDb ?? null,
        expiresAt: ticket.expiresAt,
      })
    } catch {
      // The normal ended handler still advances to the next track if preloading fails.
      return null
    }
  }

  /**
   * Commits a track whose audio is already loaded and playing in the second
   * deck. Mirrors startPlayback's bookkeeping without replacing the audio URL,
   * so the crossfade is not restarted from the beginning.
   */
  function activateCrossfadeTrack(prepared: PreparedCrossfadeTrack): boolean {
    if (!tokens) return false
    preparedNextRef.current = null
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (index < 0 || prepared.index !== index + 1 || queue[prepared.index]?.id !== prepared.song.id) {
      return false
    }
    const song = prepared.song
    writeQueueIndex(prepared.index)
    setRadioStation(null)
    finishActivePlay()
    setPlaybackBusy(false)
    setPlaybackError('')
    const sessionId = currentPlaySession()
    activePlayRef.current = { songId: song.id, sessionId }
    homeStale.current = true
    const mediaGen = ++mediaTrackGenRef.current
    const cachedArtwork = getCachedMediaArtwork(coverKeys.song(song.id))
    setMediaSessionTrack(song, cachedArtwork)
    if (!cachedArtwork) {
      void withFreshAccessToken((accessToken) => loadMediaArtwork(accessToken, song.id))
        .then((resolved) => {
          if (mediaTrackGenRef.current !== mediaGen) return
          if (resolved) setMediaSessionTrack(song, resolved)
        })
        .catch(() => undefined)
    }
    setMediaSessionPlaybackState('playing')
    recordPlayOrQueue(song.id, playContextFor(song, sessionId))
    markPlayingSong(song.id)
    setCurrentSong(song)
    setPlaybackUrl(prepared.url)
    setPlaybackGainDb(prepared.gainDb)
    setPlaybackRevision((revision) => revision + 1)
    return true
  }

  async function handlePlaySong(
    song: Song,
    queue: Song[],
    queueName: string,
    queueIndex: number,
    seedRadio = true,
    radioQueue?: Song[],
  ) {
    originalQueueRef.current = queue
    playNextLaneRef.current = []
    // A new queue starts here, so anything the radio added earlier is forgotten.
    radioReasonsRef.current.clear()
    radioGenerationRef.current += 1
    radioAppendRef.current = null
    // When shuffle is on, keep the chosen track first and shuffle every other
    // track, not only the ones after it, so the whole playlist is in play. The
    // filter is by position so a playlist that lists the same song twice keeps
    // both copies.
    const nextQueue = shuffleEnabled
      ? [song, ...shuffleSongs(queue.filter((_, index) => index !== queueIndex))]
      : queue
    // Only a single-song start hands the queue to the radio. A playlist or an
    // album keeps the tracks the user chose; the radio takes over at its end.
    const seedsRadio = seedRadio && nextQueue.length <= 1
    writeRadioMode(seedsRadio)
    // A queue the radio owns has no order for the listener to shuffle.
    if (seedsRadio) setShuffleEnabled(false)
    if (seedsRadio && radioQueue && radioQueue.length > 0) {
      const sourceIndex = radioQueue.findIndex((item) => item.id === song.id)
      localRadioQueueRef.current = radioQueue
      localRadioCursorRef.current = sourceIndex >= 0 ? sourceIndex + 1 : 0
    } else {
      localRadioQueueRef.current = []
      localRadioCursorRef.current = 0
    }
    radioSeedRef.current = seedsRadio ? song.id : null
    radioStartedAtRef.current = seedsRadio ? new Date().toISOString() : null
    if (seedsRadio) {
      // A song picked on Home keeps the rest of its shelf out of the mix, so
      // playing a recommendation starts a fresh run.
      const rank = activeCollection === 'home'
        ? homeData?.recommended.findIndex((item) => item.song.id === song.id) ?? -1
        : -1
      radioAvoidRef.current = rank >= 0
        ? (homeData?.recommended ?? []).map((item) => item.song.id)
        : []
    } else {
      radioAvoidRef.current = []
    }
    setPlaybackQueue(nextQueue)
    setPlaybackQueueName(queueName)
    setPlaybackQueueIndex(shuffleEnabled ? 0 : queueIndex)
    setRadioTuner('all')
    await startPlayback(song)
  }

  async function handleShufflePlay(queue: Song[], queueName: string) {
    if (queue.length === 0) return
    originalQueueRef.current = queue
    playNextLaneRef.current = []
    radioReasonsRef.current.clear()
    radioGenerationRef.current += 1
    radioAppendRef.current = null
    writeRadioMode(false)
    radioSeedRef.current = null
    radioStartedAtRef.current = null
    radioAvoidRef.current = []
    localRadioQueueRef.current = []
    localRadioCursorRef.current = 0
    const shuffled = shuffleSongs(queue)
    const first = shuffled[0]
    if (!first) return
    setShuffleEnabled(true)
    setPlaybackQueue(shuffled)
    setPlaybackQueueName(queueName)
    setPlaybackQueueIndex(0)
    setRadioTuner('all')
    await startPlayback(first)
  }

  /**
   * Internet radio: the station's own stream plays directly, without a playback
   * ticket or a listening-log entry, because a station is not a library song.
   */
  function handlePlayRadio(station: RadioStation) {
    const tags = station.tags
      ?.split(',')
      .map((tag) => tag.trim())
      .filter(Boolean)
      .slice(0, 3)
      .join(', ')
    const now = new Date().toISOString()
    const radioSong: Song = {
      id: `${RADIO_SONG_PREFIX}${station.id}`,
      title: station.name,
      artist: [station.country, tags].filter(Boolean).join(' · ') || 'Internet radio',
      album: null,
      filePath: station.streamUrl,
      format: station.codec ?? 'stream',
      durationSeconds: null,
      sizeBytes: 0,
      modifiedAt: now,
      indexedAt: now,
    }

    finishActivePlay()
    radioReasonsRef.current.clear()
    radioGenerationRef.current += 1
    radioAppendRef.current = null
    playNextLaneRef.current = []
    writeRadioMode(false)
    radioSeedRef.current = null
    radioStartedAtRef.current = null
    radioAvoidRef.current = []
    localRadioQueueRef.current = []
    localRadioCursorRef.current = 0
    setRadioStation(station)
    setCurrentSong(radioSong)
    setPlaybackQueue([radioSong])
    setPlaybackQueueIndex(0)
    setPlaybackQueueName('Radio')
    preparedNextRef.current = null
    setShuffleEnabled(false)
    setPlaybackBusy(false)
    setPlaybackError('')
    markPlayingSong(null)
    setPlaybackUrl(station.streamUrl)
    setPlaybackRevision((revision) => revision + 1)
    mediaTrackGenRef.current += 1
    setMediaSessionTrack(radioSong, station.favicon)
    setMediaSessionPlaybackState('playing')
  }

  /**
   * Appends up to `count` recommendations that are not already queued. The tail
   * effect asks for exactly the number of songs missing after the current one,
   * so the queue grows one step at a time instead of in bursts.
   */
  function ensureRadioTracks(
    queue: Song[],
    avoidIds: string[] = [],
    count = RADIO_TAIL,
    options: { filters?: HomeFilters } = {},
  ) {
    if (radioAppendRef.current) return radioAppendRef.current
    const generation = radioGenerationRef.current

    const request = (async () => {
      const queued = queue.map((song) => song.id)
      // The Similar tuner swaps the recommender for the sound-alike ranking:
      // same seed, but a queue ordered by how close each track sounds. The
      // endpoint has no exclusion list, so ask for the whole ranked set and
      // drop what is already queued below.
      const similarSeed = radioTunerRef.current === 'similar' ? radioSeedRef.current : null
      const items = await withFreshAccessToken((accessToken) =>
        similarSeed
          ? getSimilarSongs(
            accessToken,
            similarSeed,
            Math.max(1, Math.min(50, count + queued.length)),
          )
          : getRadioRecommendations(
            accessToken,
            [...queued.slice(-200), ...avoidIds],
            Math.max(1, Math.min(50, count)),
            // The seed, filters and station start must describe the queue being
            // extended, not an old one: the refs always hold the current values,
            // and a tuner that rebuilds the tail passes its own filters and base.
            {
              seedSongId: radioSeedRef.current,
              filters: options.filters ?? radioFiltersRef.current,
              stationStartedAt: radioStartedAtRef.current,
            },
          ))
      // A different queue started while this was in flight; the answer no longer applies.
      if (generation !== radioGenerationRef.current) {
        return { songs: [] as Song[], startIndex: -1 }
      }

      const current = playbackQueueRef.current
      const known = new Set([...queued, ...avoidIds, ...current.map((song) => song.id)])
      // Never queue more than the requested tail, even if a server returns extra.
      const fresh = items.filter((item) => !known.has(item.song.id)).slice(0, count)
      const songs = fresh.map((item) => item.song)
      if (songs.length === 0) {
        return { songs, startIndex: -1 }
      }

      // The reasons come back with the tracks, so the listening log can still say
      // why an autoplayed song was played.
      for (const item of fresh) radioReasonsRef.current.set(item.song.id, item.reason)
      const startIndex = current.length
      writeQueue([...current, ...songs])
      return { songs, startIndex }
    })().finally(() => {
      // Only the request that still owns the slot may clear it: a newer queue may
      // have replaced it while this one was in flight.
      if (radioAppendRef.current === request) {
        radioAppendRef.current = null
      }
    })

    radioAppendRef.current = request
    return request
  }

  /**
   * Takes up to `count` tracks from a local collection source (Liked songs or a
   * smart playlist). The list is already loaded for the UI; only this small tail
   * joins the queue, so starting a huge collection never enqueues every row.
   */
  function takeLocalRadioSongs(count: number): Song[] {
    const source = localRadioQueueRef.current
    if (source.length === 0 || count <= 0) return []
    const known = new Set(playbackQueueRef.current.map((song) => song.id))
    const picked: Song[] = []
    while (localRadioCursorRef.current < source.length && picked.length < count) {
      const song = source[localRadioCursorRef.current]
      localRadioCursorRef.current += 1
      if (!song || known.has(song.id)) continue
      known.add(song.id)
      picked.push(song)
    }
    if (localRadioCursorRef.current >= source.length) {
      localRadioQueueRef.current = []
      localRadioCursorRef.current = 0
    }
    return picked
  }

  async function extendQueueWithRadio(playFirst: boolean, count = RADIO_TAIL) {
    if (!tokens) return
    const local = takeLocalRadioSongs(count)
    if (local.length > 0) {
      const localStart = playbackQueueRef.current.length
      writeQueue([...playbackQueueRef.current, ...local])
      // Once the collection is exhausted the recommendations continue from the
      // last song it provided, not from the first one that started the run.
      radioSeedRef.current = local[local.length - 1]!.id
      if (playFirst) {
        writeQueueIndex(localStart)
        void startPlayback(local[0]!)
      }
    }
    const remaining = count - local.length
    if (remaining <= 0) return
    try {
      const { songs, startIndex } = await ensureRadioTracks(
        playbackQueueRef.current,
        radioAvoidRef.current,
        remaining,
      )
      if (!playFirst || local.length > 0 || songs.length === 0 || startIndex < 0) return
      writeQueueIndex(startIndex)
      void startPlayback(songs[0]!)
    } catch {
      // The radio is unreachable: local songs keep playing; without any, stop
      // rather than skipping tracks.
    }
  }

  /**
   * Up Next tuner: keeps everything up to the playing track and replaces only the
   * radio tail, so one tap reshapes what follows without restarting the song.
   */
  async function handleTuneRadio(tuner: UpNextTuner) {
    setRadioTuner(tuner)
    // The fill below must see the new mode before the state effect runs.
    radioTunerRef.current = tuner
    if (!tokens || !currentSong || isRadioSong(currentSong) || playbackQueueIndexRef.current < 0) return
    const kept = playbackQueueRef.current.slice(0, playbackQueueIndexRef.current + 1)
    if (kept.length === 0) return

    const filters = upNextFilters(homeFilters, tuner)
    // This request must use the new knobs before React commits the state change.
    radioFiltersRef.current = filters
    writeRadioMode(true)
    setShuffleEnabled(false)
    radioSeedRef.current = currentSong.id
    radioStartedAtRef.current ??= new Date().toISOString()
    localRadioQueueRef.current = []
    localRadioCursorRef.current = 0
    radioGenerationRef.current += 1
    radioAppendRef.current = null
    if (!shuffleEnabled) originalQueueRef.current = kept
    playNextLaneRef.current = []
    writeQueue(kept)
    writeQueueIndex(kept.length - 1)

    try {
      await ensureRadioTracks(kept, radioAvoidRef.current, RADIO_TAIL, { filters })
    } catch {
      // The current track keeps playing even when the tuner cannot reach the server.
    }
  }

  function handleToggleShuffle() {
    // Only a playlist or album queue has an order worth shuffling: a live stream
    // has no queue, and a radio's picks are already its own order.
    if (!shuffleAvailable) return
    if (shuffleEnabled) {
      const original = originalQueueRef.current
      const current = playbackQueue[playbackQueueIndex]
      if (original.length > 0) {
        setPlaybackQueue(original)
        if (current) {
          const restoredIndex = original.findIndex((song) => song.id === current.id)
          if (restoredIndex >= 0) setPlaybackQueueIndex(restoredIndex)
        }
      }
      playNextLaneRef.current = []
      setShuffleEnabled(false)
      return
    }
    // Shuffle the whole queue, keeping the current track first, like the phone
    // does. Shuffling only what comes after left the earlier songs unplayable.
    // The filter is by position so a repeated song keeps its other copies.
    originalQueueRef.current = playbackQueue
    const currentEntry = playbackQueue[playbackQueueIndex]
    const rest = currentEntry
      ? playbackQueue.filter((_, index) => index !== playbackQueueIndex)
      : playbackQueue
    setPlaybackQueue(currentEntry ? [currentEntry, ...shuffleSongs(rest)] : shuffleSongs(playbackQueue))
    setPlaybackQueueIndex(0)
    playNextLaneRef.current = []
    setShuffleEnabled(true)
  }

  function handlePlayPrevious() {
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (isRadioSong(currentSong) || playbackBusy || index <= 0) return
    const previousSong = queue[index - 1]
    if (!previousSong) return
    writeQueueIndex(index - 1)
    void startPlayback(previousSong)
  }

  function handleEnqueueNext(song: Song) {
    // Read the refs, not this render's state: Play next and Add to queue can be
    // clicked one after the other before React commits the first edit.
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (queue.length === 0 || index < 0) {
      void handlePlaySong(song, [song], 'Queue', 0)
      return
    }

    const current = queue[index]
    if (!current || current.id === song.id) return

    // Move the track instead of adding a duplicate: drop any existing entry and
    // insert it at the end of the play-next lane, so picks made one after the
    // other play in the order they were asked for and still ahead of the queue.
    const before = queue.slice(0, index).filter((item) => item.id !== song.id)
    const after = queue.slice(index + 1).filter((item) => item.id !== song.id)
    const lane = playNextLaneRef.current.filter(
      (id) => id !== song.id && after.some((item) => item.id === id),
    )
    const laneIds = new Set(lane)
    let queuedNext = 0
    while (queuedNext < after.length && laneIds.has(after[queuedNext]!.id)) {
      queuedNext += 1
    }
    const nextQueue = [
      ...before,
      current,
      ...after.slice(0, queuedNext),
      song,
      ...after.slice(queuedNext),
    ]
    playNextLaneRef.current = [...lane, song.id]
    writeQueue(nextQueue)
    writeQueueIndex(before.length)
    if (!shuffleEnabled) originalQueueRef.current = nextQueue
  }

  function handleEnqueueLast(song: Song) {
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (queue.length === 0 || index < 0) {
      void handlePlaySong(song, [song], 'Queue', 0)
      return
    }

    const current = queue[index]
    if (!current || current.id === song.id) return

    const before = queue.slice(0, index).filter((item) => item.id !== song.id)
    const after = queue.slice(index + 1).filter((item) => item.id !== song.id)
    // Appending must not disturb the radio tail that is already queued, and a
    // track moved to the end is no longer part of the play-next lane.
    const nextQueue = [...before, current, ...after, song]
    playNextLaneRef.current = playNextLaneRef.current.filter((id) => id !== song.id)
    writeQueue(nextQueue)
    writeQueueIndex(before.length)
    if (!shuffleEnabled) originalQueueRef.current = nextQueue
  }

  function handlePlayNext() {
    const queue = playbackQueueRef.current
    const index = playbackQueueIndexRef.current
    if (isRadioSong(currentSong) || playbackBusy || index < 0) return
    const nextIndex = index + 1
    const nextSong = queue[nextIndex]
    if (!nextSong) {
      // The end of the queue is where the radio takes over. The tail effect
      // keeps this from happening on a radio queue, but a playlist still needs
      // the first recommendation played here. It continues from the last track
      // the listener heard, so the next picks follow that song.
      radioSeedRef.current = currentSong?.id ?? null
      radioStartedAtRef.current = new Date().toISOString()
      writeRadioMode(true)
      setShuffleEnabled(false)
      void extendQueueWithRadio(true)
      return
    }

    writeQueueIndex(nextIndex)
    void startPlayback(nextSong)
  }

  function handlePlayQueueIndex(index: number) {
    const queue = playbackQueueRef.current
    if (playbackBusy || index < 0 || index >= queue.length) return
    const song = queue[index]
    if (!song) return
    writeQueueIndex(index)
    void startPlayback(song)
  }

  /** Applies the host's queue to a guest without restarting the current track. */
  function handleSyncPartyQueue(nextQueue: Song[], nextIndex: number, name: string) {
    if (nextQueue.length === 0) return
    const index = Math.max(0, Math.min(nextIndex, nextQueue.length - 1))
    // The host owns a party queue; a guest must not grow it with its own radio.
    writeRadioMode(false)
    radioSeedRef.current = null
    radioStartedAtRef.current = null
    radioAvoidRef.current = []
    localRadioQueueRef.current = []
    localRadioCursorRef.current = 0
    playNextLaneRef.current = []
    writeQueue(nextQueue)
    writeQueueIndex(index)
    setPlaybackQueueName(name)
    originalQueueRef.current = nextQueue
  }

  function handleReorderQueue(fromIndex: number, toIndex: number) {
    const queue = playbackQueueRef.current
    if (fromIndex === toIndex) return
    if (fromIndex < 0 || toIndex < 0 || fromIndex >= queue.length || toIndex >= queue.length) return
    const next = [...queue]
    const [moved] = next.splice(fromIndex, 1)
    if (!moved) return
    next.splice(toIndex, 0, moved)
    writeQueue(next)
    // Manual order becomes the new baseline so toggling shuffle off keeps it.
    if (!shuffleEnabled) originalQueueRef.current = next
    // Keep the currently playing track pointing at the same song after the move.
    const index = playbackQueueIndexRef.current
    const nextIndex = fromIndex === index
      ? toIndex
      : index < fromIndex
        ? (toIndex <= index ? index + 1 : index)
        : (toIndex <= index - 1 ? index : index - 1)
    writeQueueIndex(nextIndex)
  }

  /** Drops one queued track; the radio tops the tail back up by itself. */
  function handleRemoveQueueItem(index: number) {
    const currentQueue = playbackQueueRef.current
    const playing = playbackQueueIndexRef.current
    if (!currentQueue[index] || index === playing) return
    const next = currentQueue.filter((_, position) => position !== index)
    writeQueue(next)
    if (!shuffleEnabled) originalQueueRef.current = next
    if (index < playing) writeQueueIndex(playing - 1)
  }

  /** Swaps one queued track for a fresh recommendation at the same position. */
  async function handleReplaceQueueItem(index: number) {
    if (!tokens) return
    const target = playbackQueueRef.current[index]
    if (!target || index === playbackQueueIndexRef.current) return
    const known = playbackQueueRef.current.map((song) => song.id)
    // Avoid both sides of every earlier swap as well as the queue: the track the
    // listener replaced has left the queue, so without this, pressing Replace on
    // the same slot would alternate between the same two songs forever.
    const exclude = Array.from(new Set([...known.slice(-200), ...radioAvoidRef.current]))
    const seed = radioSeedRef.current ?? currentSong?.id ?? null
    try {
      const items = await withFreshAccessToken((accessToken) =>
        getRadioRecommendations(
          accessToken,
          exclude,
          5,
          {
            seedSongId: seed,
            filters: radioFiltersRef.current,
            stationStartedAt: radioStartedAtRef.current,
          },
        ))
      const replacement = items.find((item) => !known.includes(item.song.id))
      if (!replacement) return
      // The queue may have advanced while the request was in flight; only the
      // same entry, still at the same position, is replaced.
      if (playbackQueueRef.current[index]?.id !== target.id) return
      radioAvoidRef.current = Array.from(new Set([
        ...radioAvoidRef.current,
        target.id,
        replacement.song.id,
      ])).slice(-200)
      radioReasonsRef.current.set(replacement.song.id, replacement.reason)
      const next = [...playbackQueueRef.current]
      next[index] = replacement.song
      writeQueue(next)
      if (!shuffleEnabled) originalQueueRef.current = next
    } catch {
      // Keep the queue as it is when the radio cannot answer.
    }
  }

  // Next is always available while something is playing: the radio takes over at
  // the end of the queue instead of the button going dead.
  const canPlayNext = playbackQueueIndex >= 0 && playbackQueue.length > 0 && !isRadioSong(currentSong)

  async function handleToggleLike(song: Song) {
    setActionError('')
    try {
      const isLiked = likedSongs.some((likedSong) => likedSong.id === song.id)
      await withFreshAccessToken((accessToken) =>
        isLiked ? unlikeSong(accessToken, song.id) : likeSong(accessToken, song.id))
      const updatedLikes = await withFreshAccessToken(getLikedSongs)
      setLikedSongs(updatedLikes)
      // A like steers the recommendations; let the Home shelves pick it up.
      markHomeStale()
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not update liked songs.')
    }
  }

  async function handleRateSong(song: Song, rating: number) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) =>
        rating > 0
          ? rateSong(accessToken, song.id, rating)
          : clearRating(accessToken, song.id))
      setRatings((current) => {
        const next = { ...current }
        if (rating > 0) {
          next[song.id] = rating
        } else {
          delete next[song.id]
        }
        return next
      })
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not save that rating.')
    }
  }

  async function handleAddToPlaylist(
    song: Song,
    playlistId: string,
    allowDuplicate = false,
  ) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) =>
        addSongToPlaylist(accessToken, playlistId, song.id, allowDuplicate))
      setDuplicatePrompt(null)
      await refreshCollections()
      if (activeCollection === playlistId) {
        const detail = await withFreshAccessToken((accessToken) => getPlaylist(accessToken, playlistId))
        setSelectedPlaylist(detail)
      }
    } catch (error) {
      if (error instanceof ApiError && error.status === 409 && !allowDuplicate) {
        setDuplicatePrompt({ song, playlistId })
        return
      }
      setActionError(error instanceof Error ? error.message : 'Could not add this song to the playlist.')
    }
  }

  async function handleAddSongsToPlaylist(selectedSongs: Song[], playlistId: string): Promise<boolean> {
    if (!tokens) {
      setActionError('Your session has expired. Sign in again to add songs.')
      return false
    }

    setActionError('')
    let batchTokens = tokens
    let addedCount = 0
    const failures: string[] = []

    async function withBatchAccessToken<T>(request: (accessToken: string) => Promise<T>): Promise<T> {
      try {
        return await request(batchTokens.accessToken)
      } catch (error) {
        if (!(error instanceof ApiError) || error.status !== 401) throw error
        const expectedRefreshToken = batchTokens.refreshToken
        const refreshed = await refreshTokens(expectedRefreshToken)
        const accepted = acceptRefreshedTokens(refreshed, expectedRefreshToken)
        if (!accepted) {
          throw new ApiError('Signed out.', 401)
        }
        batchTokens = accepted
        return request(accepted.accessToken)
      }
    }

    for (const song of selectedSongs) {
      try {
        await withBatchAccessToken((accessToken) => addSongToPlaylist(accessToken, playlistId, song.id))
        addedCount += 1
      } catch (error) {
        const reason = error instanceof ApiError && error.status === 409
          ? 'is already in this playlist'
          : error instanceof Error ? error.message : 'could not be added'
        failures.push(`${song.title} ${reason}`)
      }
    }

    if (addedCount > 0) {
      try {
        const [nextLikes, nextPlaylists] = await withBatchAccessToken((accessToken) =>
          Promise.all([getLikedSongs(accessToken), getPlaylists(accessToken)]))
        setLikedSongs(nextLikes)
        setPlaylists(nextPlaylists)
        if (activeCollection === playlistId) {
          const detail = await withBatchAccessToken((accessToken) => getPlaylist(accessToken, playlistId))
          setSelectedPlaylist(detail)
        }
      } catch (error) {
        setActionError(error instanceof Error ? error.message : 'Songs were added, but the playlist could not be refreshed.')
        return addedCount > 0
      }
    }

    if (failures.length > 0) {
      setActionError(`Could not add ${failures.join('; ')}.`)
      return addedCount > 0
    }
    return true
  }

  async function handleImportSongs(files: File[]): Promise<boolean> {
    if (!tokens) {
      setActionError('Your session has expired. Sign in again to import songs.')
      return false
    }

    setActionError('')
    const sessionUserId = tokens.userId
    let activeTokens = tokens

    async function withActiveAccessToken<T>(request: (accessToken: string) => Promise<T>): Promise<T> {
      try {
        return await request(activeTokens.accessToken)
      } catch (error) {
        if (!(error instanceof ApiError) || error.status !== 401) throw error
        const expectedRefreshToken = activeTokens.refreshToken
        const refreshed = await refreshTokens(expectedRefreshToken)
        const accepted = acceptRefreshedTokens(refreshed, expectedRefreshToken)
        if (!accepted) {
          throw new ApiError('Signed out.', 401)
        }
        activeTokens = accepted
        return request(accepted.accessToken)
      }
    }

    try {
      await withActiveAccessToken((accessToken) => importSongs(accessToken, files))
      const library = await loadLibraryForSession(activeTokens)
      // The account may have signed out or switched while the files imported.
      if (tokensRef.current?.userId !== sessionUserId) return true
      setSongs(library.songs)
      setLikedSongs(library.likedSongs)
      setPlaylists(library.playlists)
      setLibraryMeta(library.meta)
      if (library.tokens.accessToken !== activeTokens.accessToken) {
        acceptRefreshedTokens(library.tokens, activeTokens.refreshToken)
      }
      return true
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not import these audio files.')
      return false
    }
  }

  async function handleConfirmDuplicate() {
    if (!duplicatePrompt || duplicateBusy) return
    setDuplicateBusy(true)
    await handleAddToPlaylist(duplicatePrompt.song, duplicatePrompt.playlistId, true)
    setDuplicateBusy(false)
  }

  async function handleRemoveFromPlaylist(songId: string, playlistId: string) {
    setActionError('')
    try {
      await withFreshAccessToken((accessToken) => removeSongFromPlaylist(accessToken, playlistId, songId))
      await refreshCollections()
      const detail = await withFreshAccessToken((accessToken) => getPlaylist(accessToken, playlistId))
      setSelectedPlaylist(detail)
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Could not remove this song from the playlist.')
    }
  }

  const toggleTheme = () => setTheme((current) => current === 'dark' ? 'light' : 'dark')

  if (!tokens) {
    return (
      <>
        {booting && <JestySplash />}
        {desktopShell && <WindowDragRegion />}
        <LoginScreen
          key={serverUrl}
          busy={authBusy}
          error={authError}
          isDesktop={desktopShell}
          mode={authMode}
          onSubmit={handleAuth}
          onChangeServer={handleChangeServer}
          serverUrl={serverUrl}
          onToggleTheme={toggleTheme}
          setMode={(mode) => {
            setAuthMode(mode)
            setAuthError('')
          }}
          theme={theme}
        />
      </>
    )
  }

  return (
    <>
      {booting && <JestySplash />}
      {desktopShell && <WindowDragRegion />}
      <LibraryScreen
        actionError={actionError}
        playlistNotice={playlistNotice}
        onDismissPlaylistNotice={() => setPlaylistNotice('')}
        activeCollection={activeCollection}
        libraryPaged={!offlineMode && libraryMeta?.searchMode === 'paged'}
        libraryTotal={libraryMeta?.songCount ?? songs.length}
        libraryVersion={libraryMeta?.libraryVersion ?? ''}
        searchRevision={searchRevision}
        sharedPlaylistsVersion={libraryMeta?.sharedPlaylistsVersion ?? ''}
        messagesVersion={libraryMeta?.messagesVersion ?? ''}
        currentSong={currentSong}
        duplicateBusy={duplicateBusy}
        duplicatePrompt={duplicatePrompt}
        error={libraryError}
        likedSongs={likedSongs}
        ratings={ratings}
        smartPlaylists={smartPlaylists}
        selectedSmart={selectedSmart}
        onRefreshSmartPlaylists={() => void refreshSmartPlaylists()}
        playbackGainDb={playbackGainDb}
        loading={loading}
        offlineMode={offlineMode}
        onAddToPlaylist={(song, playlistId) => handleAddToPlaylist(song, playlistId)}
        onAddSongsToPlaylist={handleAddSongsToPlaylist}
        onImportSongs={handleImportSongs}
        onDeleteSong={handleDeleteSong}
        onUpdateSong={handleUpdateSong}
        homeData={homeData}
        homeLoading={homeLoading}
        homeError={homeError}
        homeNotice={homeNotice}
        homeFilters={homeFilters}
        onHomeFiltersChange={changeHomeFilters}
        onRefreshHome={refreshHome}
        onRecommendationFeedback={(song, kind) => void handleRecommendationFeedback(song, kind)}
        onClearActionError={() => setActionError('')}
        onSetActionError={setActionError}
        onCancelDuplicate={() => setDuplicatePrompt(null)}
        onConfirmDuplicate={() => void handleConfirmDuplicate()}
        onCreatePlaylist={handleCreatePlaylist}
        onImportPlaylist={handleImportPlaylistFile}
        onDeletePlaylist={(playlistId) => void handleDeletePlaylist(playlistId)}
        onLeavePlaylist={(playlistId) => void handleLeavePlaylist(playlistId)}
        onSetPlaylistVisibility={(playlistId, isPublic) =>
          void handleSetPlaylistVisibility(playlistId, isPublic)}
        onUploadPlaylistCover={handleUploadPlaylistCover}
        onRemovePlaylistCover={handleRemovePlaylistCover}
        onPlaylistCopied={handlePlaylistCopied}
        onInvitePlaylistMember={handleInvitePlaylistMember}
        onRemovePlaylistMember={handleRemovePlaylistMember}
        playlistCoverVersion={playlistCoverVersion}
        onPlayPrevious={handlePlayPrevious}
        onPlayNext={handlePlayNext}
        onPlaySong={(song, queue, queueName, queueIndex, seedRadio, radioQueue) =>
          void handlePlaySong(song, queue, queueName, queueIndex, seedRadio, radioQueue)}
        onPlayNextInQueue={handleEnqueueNext}
        onAddToQueue={handleEnqueueLast}
        onShufflePlay={(queue, queueName) => void handleShufflePlay(queue, queueName)}
        onPlayRadio={handlePlayRadio}
        isRadio={isRadio}
        playingRadioId={playingRadioId}
        radioFavicon={radioStation?.favicon ?? null}
        onRemoveFromPlaylist={(songId, playlistId) => void handleRemoveFromPlaylist(songId, playlistId)}
        onLogout={() => void handleLogout()}
        onRefresh={reloadSongs}
        onLibraryChanged={markHomeStale}
        onSelectCollection={(collection) => {
          setActiveCollection(collection)
          setShowProfile(false)
          setShowMessages(false)
          setLibraryError('')
          setActionError('')
        }}
        onOpenProfile={() => void handleOpenProfile()}
        onUpdateEmail={handleUpdateEmail}
        onChangePassword={handleChangePassword}
        onUploadAvatar={handleUploadAvatar}
        onRemoveAvatar={handleRemoveAvatar}
        onDeleteAccount={handleDeleteAccount}
        withAccessToken={withFreshAccessToken}
        onToggleLike={(song) => void handleToggleLike(song)}
        onRateSong={(song, rating) => void handleRateSong(song, rating)}
        onToggleShuffle={handleToggleShuffle}
        onToggleTheme={toggleTheme}
        canPlayNext={canPlayNext}
        shuffleAvailable={shuffleAvailable}
        playbackBusy={playbackBusy}
        playbackError={playbackError}
        playbackQueue={playbackQueue}
        playbackQueueIndex={playbackQueueIndex}
        playbackSource={playbackSourceName}
        playbackRevision={playbackRevision}
        onPrepareCrossfadeNext={prepareCrossfadeNextTrack}
        onCrossfadeActivate={activateCrossfadeTrack}
        onPlaybackTime={handlePlaybackTime}
        onPlaybackEnded={finishActivePlay}
        onPlayQueueIndex={handlePlayQueueIndex}
        onSyncQueue={handleSyncPartyQueue}
        onReorderQueue={handleReorderQueue}
        onRemoveQueueItem={handleRemoveQueueItem}
        onReplaceQueueItem={handleReplaceQueueItem}
        radioTuner={radioTuner}
        onTuneRadio={handleTuneRadio}
        playbackUrl={playbackUrl}
        playlistLoading={playlistLoading}
        playlists={playlists}
        profile={profile}
        profileError={profileError}
        profileLoading={profileLoading}
        profileNotice={profileNotice}
        query={query}
        setQuery={setQuery}
        songs={songs}
        selectedPlaylist={shownPlaylist}
        shuffleEnabled={shuffleEnabled}
        showProfile={showProfile}
        showMessages={showMessages}
        onSelectMessages={() => {
          setShowMessages(true)
          setShowProfile(false)
          setMessagePeer(null)
          setActionError('')
        }}
        messageUnread={messageUnread}
        messageUnreadVersion={messageUnreadVersion}
        onMessagesRead={() => {
          setMessageUnread(0)
          setMessageUnreadVersion((version) => version + 1)
        }}
        messagePeer={messagePeer}
        quickChat={quickChat}
        onCloseQuickChat={() => setQuickChat(null)}
        onMessageUser={(person) => {
          setQuickChat(person)
          setShowProfile(false)
          setActionError('')
        }}
        theme={theme}
        tokens={tokens}
      />
      {whatsNewVersion && !showTasteOnboarding && (
        <WhatsNewDialog version={whatsNewVersion} onClose={dismissWhatsNew} />
      )}
      {showTasteOnboarding && tasteProfile && (
        <Suspense fallback={null}>
        <TastePickerDialog
          busy={tasteBusy}
          error={tasteError}
          mode="onboarding"
          onSave={(selection) => void saveTaste(selection)}
          onSkip={() => void saveTaste({ genres: [], origins: [], artists: [] })}
          profile={tasteProfile}
        />
        </Suspense>
      )}
    </>
  )
}

export default App
