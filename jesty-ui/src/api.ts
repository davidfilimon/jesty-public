import { apiUrl, getServerUrl } from './serverUrl'
import { getClientId, getPartyClientId } from './clientId'

export type UserRole = 'admin' | 'user'

/** Runs an authenticated request, refreshing the access token once on a 401. */
export type WithAccessToken = <T>(action: (accessToken: string) => Promise<T>) => Promise<T>

export interface AuthTokens {
  userId: string
  username: string
  accessToken: string
  accessTokenExpiresAt: string
  refreshToken: string
  refreshTokenExpiresAt: string
  role: UserRole
}

export interface AccountProfile {
  userId: string
  username: string
  email: string | null
  role: UserRole
  hasAvatar: boolean
}

export interface SessionInfo {
  id: string
  deviceName: string | null
  clientId: string | null
  createdAt: string
  lastSeenAt: string
  expiresAt: string
  current: boolean
}

export interface RegistrationStatus {
  registrationOpen: boolean
  requiresInvite: boolean
}

export interface Invite {
  id: string
  code: string
  note: string | null
  createdAt: string
  expiresAt: string | null
  maxUses: number | null
  useCount: number
  lastUsedAt: string | null
  lastUsedByUsername: string | null
}

export interface ServerSettings {
  requireInvite: boolean
}

export interface ActivityUser {
  userId: string
  username: string
  role: UserRole
  songId: string | null
  songTitle: string | null
  songArtist: string | null
  hasAvatar: boolean
  isOnline: boolean
}

export interface Song {
  id: string
  title: string
  artist: string | null
  album: string | null
  genre?: string | null
  country?: string | null
  year?: number | null
  /** Deezer track rank (0–1,000,000); missing when the lookup had no match. */
  externalPopularity?: number | null
  filePath: string
  format: string
  durationSeconds: number | null
  sizeBytes: number
  modifiedAt: string
  indexedAt: string
  metadataEdited?: boolean
}

export interface Recommendation {
  song: Song
  reason: string
}

export interface AlbumRecommendation {
  album: string
  artist: string | null
  coverSongId: string
  reason: string
  songs: Song[]
}

export interface HomeData {
  recommended: Recommendation[]
  recentlyPlayed: Song[]
  recommendedAlbums?: AlbumRecommendation[]
  /** Tracks other listeners play that this listener has not heard yet. */
  community?: Recommendation[]
  genres?: string[]
  /** Origin/scene groups present in the library, e.g. "romanian", "latin". */
  origins?: string[]
  yearMin?: number | null
  yearMax?: number | null
  analyzedSongs?: number
  dailyMixes?: DailyMix[]
  /** Newest tracks for Home when the client does not keep the whole library in memory. */
  recentlyAdded?: Song[]
  /** Human labels for origin ids, e.g. "za" -> "South Africa". */
  originLabels?: Record<string, string>
}

export type HomePreset = 'for-you' | 'right-now' | 'rediscover' | 'deep-cuts' | 'fresh'

/** The Home "mix" controls. Familiarity runs from discovery (0) to habits (1). */
export interface HomeFilters {
  preset: HomePreset
  familiarity: number
  hideRecent: boolean
  likedArtistsOnly: boolean
  genre: string | null
  origin: string | null
  sameType: boolean
  yearFrom: number | null
  yearTo: number | null
  energy: number | null
  valence: number | null
}

export type RecommendationFeedback = 'more' | 'less'

export interface SongEdit {
  title: string
  artist: string | null
  album: string | null
  genre?: string | null
  year?: number | null
  country?: string | null
}

export interface SongLyrics {
  syncedLyrics: string | null
  plainLyrics: string | null
  instrumental: boolean
  source: string
}

/** A station from the Radio Browser directory. Nothing about it is stored. */
export interface RadioStation {
  id: string
  name: string
  streamUrl: string
  favicon: string | null
  tags: string | null
  country: string | null
  countryCode: string | null
  language: string | null
  bitrate: number
  codec: string | null
  hls: boolean
}

export interface RadioCountry {
  code: string
  name: string
  stationCount: number
}

export interface PlaylistSummary {
  id: string
  name: string
  createdAt: string
  updatedAt: string
  songCount: number
  hasCover?: boolean
  ownerUserId?: string
  ownerUsername?: string
  isOwner?: boolean
  isShared?: boolean
  isPublic?: boolean
}

export interface PlaylistMemberInfo {
  userId: string
  username: string
  hasAvatar: boolean
  isOwner: boolean
}

export interface PlaylistDetails extends PlaylistSummary {
  songs: Song[]
  canEdit?: boolean
  members?: PlaylistMemberInfo[]
}

export interface FavoriteArtist {
  name: string
  playCount: number
}

export interface RecentPlay {
  song: Song
  playedAt: string
}

export interface UserSearchResult {
  userId: string
  username: string
  role: UserRole
  hasAvatar: boolean
  isOnline: boolean
}

export interface PublicUserProfile {
  userId: string
  username: string
  role: UserRole
  createdAt: string
  lastSeenAt: string | null
  isOnline: boolean
  hasAvatar: boolean
  currentSong: Song | null
  playlistCount: number
  likedSongCount: number
  playCount: number
  playlists: PlaylistSummary[]
  recentPlays: RecentPlay[]
  favoriteArtists: FavoriteArtist[]
  radioName?: string | null
  radioDetail?: string | null
}

export interface PlaybackTicket {
  streamUrl: string
  ticket?: string
  expiresAt: string
  /** ReplayGain-style volume adjustment in dB from the analysed loudness. */
  gainDb?: number | null
}

export interface SongRatingInfo {
  songId: string
  rating: number
}

export interface SmartPlaylistRules {
  genres: string[]
  origins: string[]
  artists: string[]
  yearFrom: number | null
  yearTo: number | null
  minRating: number | null
  likedOnly: boolean
  unplayedOnly: boolean
  sort: 'newest' | 'title' | 'artist' | 'year' | 'rating'
}

export interface SmartPlaylistSummary {
  id: string
  name: string
  description: string
  songCount: number
  custom?: boolean
  rules?: SmartPlaylistRules | null
}

export interface SmartPlaylistDetails extends SmartPlaylistSummary {
  songs: Song[]
}

export interface TasteFacet {
  id: string
  label: string
  songCount: number
}

export interface TasteArtistFacet {
  name: string
  songCount: number
}

export interface TasteProfile {
  configured: boolean
  genres: string[]
  origins: string[]
  artists: string[]
  availableGenres: TasteFacet[]
  availableOrigins: TasteFacet[]
  availableArtists: TasteArtistFacet[]
}

export interface UpdateTasteProfileRequest {
  genres: string[]
  origins: string[]
  artists: string[]
}

export interface DailyMix {
  id: string
  title: string
  subtitle: string
  songs: Song[]
}

export interface RecapSong {
  song: Song
  playCount: number
  listeningSeconds: number
}

export interface RecapArtist {
  name: string
  playCount: number
  listeningSeconds: number
}

export interface RecapGenre {
  name: string
  playCount: number
}

export interface YearRecap {
  year: number
  totalPlays: number
  completedPlays: number
  listeningSeconds: number
  uniqueSongs: number
  uniqueArtists: number
  monthlyPlays: number[]
  topSongs: RecapSong[]
  topArtists: RecapArtist[]
  topGenres: RecapGenre[]
}

// MARK: - Listening parties

export type PartySongMode = 'next' | 'end'

export type PartyCommandAction =
  | 'next'
  | 'previous'
  | 'play'
  | 'pause'
  | 'seek'
  | 'playSong'
  | 'queueNext'
  | 'queueEnd'
  | 'queueMove'

export interface PartyCommandInfo {
  id: string
  action: PartyCommandAction
  songId: string | null
  queue: string[] | null
  queueIndex: number | null
  positionSeconds: number | null
  requestedByUserId: string
  requestedByUsername: string
  createdAt: string
}

export interface PartyCommandInput {
  action: PartyCommandAction
  songId?: string
  queue?: string[]
  queueIndex?: number
  positionSeconds?: number
}

export interface PartyMemberInfo {
  userId: string
  username: string
  isHost: boolean
  hasAvatar: boolean
  joinedAt: string
}

export interface PartyRequestInfo {
  id: string
  songId: string
  mode: PartySongMode
  requestedByUserId: string
  requestedByUsername: string
  createdAt: string
}

export interface PartyRadioDjInfo {
  clipId: string
  script: string
  voiceLabel: string
  positionSeconds: number
}

export interface PartyState {
  id: string
  code: string
  hostUserId: string
  hostUsername: string
  hostClientId: string
  members: PartyMemberInfo[]
  songId: string | null
  queue: string[]
  queueIndex: number
  queueName: string | null
  positionSeconds: number
  isPlaying: boolean
  requests: PartyRequestInfo[]
  updatedAt: string
  /** Missing on a server from before shared transport commands existed. */
  commands?: PartyCommandInfo[]
  /** The host's current Radio DJ clip, when the host is speaking. */
  radioDj?: PartyRadioDjInfo | null
  /** Guests stay on the shared queue but keep their own audio silent. */
  hostOnlyAudio?: boolean
}

export interface PartyPlaybackState {
  songId: string | null
  queue: string[]
  queueIndex: number
  queueName: string | null
  positionSeconds: number
  isPlaying: boolean
  radioDjActive?: boolean
  radioDj?: PartyRadioDjInfo | null
}

/** The URL the player uses for a ticketed stream. */
export function playbackUrlFor(ticket: PlaybackTicket): string {
  // A remote server can't see our same-site cookie, so hand it the ticket explicitly.
  return getServerUrl() && ticket.ticket
    ? `${apiUrl(ticket.streamUrl)}?ticket=${encodeURIComponent(ticket.ticket)}`
    : apiUrl(ticket.streamUrl)
}

export interface ScanResult {
  discoveredCount: number
  addedCount: number
  updatedCount: number
  removedCount: number
}

export class ApiError extends Error {
  readonly status: number
  /** Parsed response body, when the server sent one. */
  readonly body: unknown

  constructor(message: string, status: number, body?: unknown) {
    super(message)
    this.status = status
    this.body = body
    this.name = 'ApiError'
  }
}

async function request<T>(
  path: string,
  init?: RequestInit,
  unauthorizedMessage = 'Your session expired. Please sign in again.',
): Promise<T> {
  let response: Response
  try {
    response = await fetch(apiUrl(path), init)
  } catch (error) {
    if (isAbortError(error)) throw error
    throw new ApiError(describeNetworkFailure(path, error), 0)
  }

  if (!response.ok) {
    const text = await response.text().catch(() => '')
    const { message, body } = explainError(text, response.status, unauthorizedMessage)
    throw new ApiError(message, response.status, body)
  }

  if (response.status === 204) return undefined as T
  return await response.json() as T
}

function isAbortError(error: unknown): boolean {
  return typeof error === 'object'
    && error !== null
    && (error as { name?: unknown }).name === 'AbortError'
}

/** Turns a network failure into something the user can act on. */
function describeNetworkFailure(path: string, error: unknown): string {
  const target = apiUrl(path)
  const detail = error instanceof Error && error.message ? ` (${error.message})` : ''
  return `Could not reach the Jesty server at ${target}. Check that it is running and that you are on the same network${detail}.`
}

/**
 * Reads the reason out of an error response. The server answers every failure
 * with a readable `error` field, but proxies and older builds may send a
 * ProblemDetails body or plain text, so all of them are handled here.
 */
async function readErrorMessage(response: Response, fallback: string): Promise<string> {
  const text = await response.text().catch(() => '')
  return explainError(text, response.status, fallback).message
}

function explainError(
  text: string,
  status: number,
  fallback: string,
): { message: string; body: unknown } {
  let body: unknown
  if (text.trim()) {
    try {
      body = JSON.parse(text)
      const typed = body as {
        error?: unknown
        detail?: unknown
        title?: unknown
        errors?: Record<string, unknown>
      }
      if (typeof typed.error === 'string' && typed.error.trim()) {
        return { message: typed.error, body }
      }
      if (typeof typed.detail === 'string' && typed.detail.trim()) {
        return { message: typed.detail, body }
      }
      if (typeof typed.title === 'string' && typed.title.trim()) {
        return { message: typed.title, body }
      }
      if (typed.errors && typeof typed.errors === 'object') {
        const first = Object.values(typed.errors).flat().find((value) =>
          typeof value === 'string' && value.trim())
        if (typeof first === 'string') return { message: first, body }
      }
    } catch {
      // Not JSON; the raw text below is usually the proxy's explanation.
      if (text.length <= 300) return { message: text.trim(), body: undefined }
    }
  }

  if (status === 401) return { message: fallback, body }
  return { message: statusMessage(status), body }
}

function statusMessage(status: number): string {
  switch (status) {
    case 400:
      return 'The server could not understand the request. Check the values and try again.'
    case 403:
      return 'Your account is not allowed to do that.'
    case 404:
      return 'The requested item could not be found on the server.'
    case 409:
      return 'That change conflicts with the current server state. Refresh and try again.'
    case 413:
      return 'The upload is too large for this server.'
    case 415:
      return 'This file type is not supported.'
    case 429:
      return 'Too many attempts. Wait a minute and try again.'
    default:
      return status >= 500
        ? `The server ran into a problem (status ${status}). Try again in a moment.`
        : `The server rejected the request (status ${status}).`
  }
}

function jsonRequest(method: 'POST' | 'PUT', body: unknown, token?: string): RequestInit {
  return {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(body),
  }
}

/** A readable label for the sessions list; the server keeps it as typed. */
function deviceLabel(): string {
  if (typeof navigator === 'undefined') return 'Web client'
  const ua = navigator.userAgent
  const platform = /iPhone|iPad|iPod/.test(ua)
    ? 'iOS'
    : /Android/.test(ua)
      ? 'Android'
      : /Macintosh|Mac OS X/.test(ua)
        ? 'macOS'
        : /Windows/.test(ua)
          ? 'Windows'
          : /Linux/.test(ua)
            ? 'Linux'
            : 'Web'
  const desktop = typeof window !== 'undefined' && '__TAURI_INTERNALS__' in window
  if (desktop) return `Jesty desktop (${platform})`
  const browser = /Edg\//.test(ua)
    ? 'Edge'
    : /OPR\/|Opera/.test(ua)
      ? 'Opera'
      : /Firefox\//.test(ua)
        ? 'Firefox'
        : /Chrome\//.test(ua) && !/Chromium/.test(ua)
          ? 'Chrome'
          : /Safari\//.test(ua)
            ? 'Safari'
            : 'Browser'
  return `${browser} on ${platform}`
}

export function login(username: string, password: string): Promise<AuthTokens> {
  return request(
    '/api/auth/login',
    jsonRequest('POST', {
      username,
      password,
      clientId: getClientId(),
      deviceName: deviceLabel(),
    }),
    'Incorrect username or password.',
  )
}

export function registerAccount(
  username: string,
  email: string,
  password: string,
  inviteCode?: string,
): Promise<AuthTokens> {
  return request(
    '/api/auth/register',
    jsonRequest('POST', {
      username,
      email,
      password,
      inviteCode: inviteCode?.trim() || null,
      clientId: getClientId(),
      deviceName: deviceLabel(),
    }),
  )
}

export function getRegistrationStatus(): Promise<RegistrationStatus> {
  return request('/api/auth/registration')
}

export function getInvites(accessToken: string): Promise<Invite[]> {
  return request('/api/invites', authorizedRequest(accessToken))
}

export function createInvite(
  accessToken: string,
  note: string | null,
  expiresInDays: number | null,
  maxUses: number | null,
): Promise<Invite> {
  return request(
    '/api/invites',
    jsonRequest('POST', { note, expiresInDays, maxUses }, accessToken),
  )
}

export function revokeInvite(accessToken: string, inviteId: string): Promise<void> {
  return request(`/api/invites/${encodeURIComponent(inviteId)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

/** One account as the admin list shows it. */
export interface AdminUserSummary {
  id: string
  username: string
  email: string | null
  role: UserRole
  createdAt: string
  locked: boolean
}

/** The one-time password an admin reset produced for another account. */
export interface AdminPasswordReset {
  userId: string
  username: string
  password: string
}

/** Admin-only account list and password reset for someone who forgot theirs. */
export function getAdminUsers(accessToken: string): Promise<AdminUserSummary[]> {
  return request('/api/admin/users', authorizedRequest(accessToken))
}

export function resetUserPassword(
  accessToken: string,
  userId: string,
): Promise<AdminPasswordReset> {
  return request(`/api/admin/users/${encodeURIComponent(userId)}/reset-password`, {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

export function getServerSettings(accessToken: string): Promise<ServerSettings> {
  return request('/api/server/settings', authorizedRequest(accessToken))
}

export function updateServerSettings(
  accessToken: string,
  requireInvite: boolean,
): Promise<ServerSettings> {
  return request('/api/server/settings', jsonRequest('PUT', { requireInvite }, accessToken))
}

/** Where the server stores imported music. Admin-only. */
export interface LibraryLocation {
  path: string
  defaultPath: string
  configurable: boolean
}

export function getLibraryLocation(accessToken: string): Promise<LibraryLocation> {
  return request('/api/server/library-location', authorizedRequest(accessToken))
}

export function updateLibraryLocation(
  accessToken: string,
  path: string,
): Promise<LibraryLocation> {
  return request('/api/server/library-location', jsonRequest('PUT', { path }, accessToken))
}

/** The folder imported music is stored in. Available to every signed-in user. */
export function getLibraryRoot(accessToken: string): Promise<{ path: string }> {
  return request('/api/library/root', authorizedRequest(accessToken))
}

export interface ServerPeerInfo {
  id: string
  name: string
  baseUrl: string
  createdAt: string
  lastSyncAt: string | null
  lastSyncError: string | null
}

export interface SyncStatus {
  running: boolean
  peerId: string | null
  peerName: string | null
  total: number
  processed: number
  downloaded: number
  skipped: number
  playlists: number
  currentTitle: string | null
  message: string | null
  startedAt: string | null
  finishedAt: string | null
}

export interface SyncConfig {
  syncKey: string | null
  peers: ServerPeerInfo[]
  status: SyncStatus | null
}

export interface SharedPlaylistInfo {
  id: string
  name: string
  peerName: string
  songCount: number
  availableSongCount: number
  imported: boolean
  localPlaylistId: string | null
  dismissed: boolean
}

export interface SharedPlaylistTrack {
  songId: string | null
  title: string
  artist: string | null
  album: string | null
  durationSeconds: number | null
  available: boolean
}

export interface SharedPlaylistDetails {
  id: string
  name: string
  peerName: string
  songCount: number
  availableSongCount: number
  imported: boolean
  localPlaylistId: string | null
  dismissed: boolean
  songs: SharedPlaylistTrack[]
}

export interface SharedPlaylistImportResult {
  playlistId: string
  name: string
  songCount: number
}

export interface ServerConnectInfo {
  url: string
  inviteCode: string | null
  requireInvite: boolean
}

export interface SyncPairing {
  code: string
  url: string
  key: string
}

/** Sync settings and peers. Admin only. */
export function getSyncConfig(accessToken: string): Promise<SyncConfig> {
  return request('/api/sync/config', authorizedRequest(accessToken))
}

export function rotateSyncKey(accessToken: string): Promise<{ syncKey: string }> {
  return request('/api/sync/key/rotate', jsonRequest('POST', {}, accessToken))
}

export function addServerPeer(
  accessToken: string,
  name: string,
  url: string,
  key: string,
): Promise<ServerPeerInfo> {
  return request('/api/sync/peers', jsonRequest('POST', { name, url, key }, accessToken))
}

export function removeServerPeer(accessToken: string, peerId: string): Promise<void> {
  return request(`/api/sync/peers/${encodeURIComponent(peerId)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function runServerSync(accessToken: string, peerId: string): Promise<SyncStatus | null> {
  return request(
    `/api/sync/peers/${encodeURIComponent(peerId)}/run`,
    jsonRequest('POST', {}, accessToken),
  )
}

export function getSyncStatus(accessToken: string): Promise<SyncStatus | null> {
  return request('/api/sync/status', authorizedRequest(accessToken))
}

export function cancelServerSync(accessToken: string): Promise<SyncStatus | null> {
  return request('/api/sync/cancel', jsonRequest('POST', {}, accessToken))
}

/** A one-line code that lets another server pull from this one. */
export function getSyncPairing(accessToken: string): Promise<SyncPairing> {
  return request('/api/sync/pairing', authorizedRequest(accessToken))
}

/** Adds the server named by a pairing code. */
export function pairServer(
  accessToken: string,
  code: string,
  name?: string,
): Promise<ServerPeerInfo> {
  return request(
    '/api/sync/peers/pair',
    jsonRequest('POST', { code, name: name?.trim() || null }, accessToken),
  )
}

/** Playlists a synced server offers; every listener picks the ones they want. */
export function getSharedPlaylists(accessToken: string): Promise<SharedPlaylistInfo[]> {
  return request('/api/sync/shared-playlists', authorizedRequest(accessToken))
}

export function getSharedPlaylist(
  accessToken: string,
  sharedPlaylistId: string,
): Promise<SharedPlaylistDetails> {
  return request(
    `/api/sync/shared-playlists/${encodeURIComponent(sharedPlaylistId)}`,
    authorizedRequest(accessToken),
  )
}

export function dismissSharedPlaylist(accessToken: string, sharedPlaylistId: string): Promise<void> {
  return request(
    `/api/sync/shared-playlists/${encodeURIComponent(sharedPlaylistId)}/dismiss`,
    jsonRequest('POST', {}, accessToken),
  )
}

export function restoreSharedPlaylist(accessToken: string, sharedPlaylistId: string): Promise<void> {
  return request(`/api/sync/shared-playlists/${encodeURIComponent(sharedPlaylistId)}/dismiss`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function importSharedPlaylist(
  accessToken: string,
  sharedPlaylistId: string,
): Promise<SharedPlaylistImportResult> {
  return request(
    `/api/sync/shared-playlists/${encodeURIComponent(sharedPlaylistId)}/import`,
    jsonRequest('POST', {}, accessToken),
  )
}

/** Where a phone should connect, with the invite code when one is required. */
export function getServerConnectInfo(accessToken: string): Promise<ServerConnectInfo> {
  return request('/api/server/connect', authorizedRequest(accessToken))
}

export interface ArtistAlbum {
  title: string
  coverUrl: string | null
  releaseDate: string | null
  recordType: string
  link: string | null
}

export interface ArtistProfile {
  name: string
  pictureUrl: string | null
  deezerUrl: string | null
  fans: number | null
  albums: ArtistAlbum[]
}

/** The artist's photo and discography as Deezer knows them. */
export function getArtist(accessToken: string, name: string): Promise<ArtistProfile> {
  return request(
    `/api/artists?name=${encodeURIComponent(name)}`,
    authorizedRequest(accessToken),
  )
}

export async function getServerConnectQr(
  accessToken: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(
    apiUrl('/api/server/connect/qr.png'),
    { ...authorizedRequest(accessToken), signal },
  )
  if (!response.ok) return null
  return await response.blob()
}

export interface PresenceAck {
  shouldPause: boolean
}

export function sendPresence(
  accessToken: string,
  songId: string | null,
  isPlaying: boolean,
  clientId: string,
  radioName: string | null = null,
  radioDetail: string | null = null,
  deviceName: string | null = null,
  canTransfer = false,
): Promise<PresenceAck> {
  return request(
    '/api/presence',
    jsonRequest(
      'POST',
      { songId, isPlaying, clientId, radioName, radioDetail, deviceName, canTransfer },
      accessToken,
    ),
  )
}

export function clearPresence(accessToken: string, clientId: string): Promise<void> {
  return request(
    `/api/presence?clientId=${encodeURIComponent(clientId)}`,
    { ...authorizedRequest(accessToken), method: 'DELETE' },
  )
}

export interface DeviceInfo {
  clientId: string
  name: string | null
  songId: string | null
  songTitle: string | null
  songArtist: string | null
  radioName: string | null
  isPlaying: boolean
  lastSeenAt: string
  canTransfer: boolean
}

export interface DeviceCommand {
  type: 'play' | 'pause' | string
  songId: string | null
  positionSeconds: number | null
}

export interface DevicesResponse {
  devices: DeviceInfo[]
  activeClientId: string | null
  shouldPause: boolean
  command: DeviceCommand | null
}

/** The signed-in account's online clients, plus any pending transfer command. */
export function getDevices(accessToken: string, clientId: string): Promise<DevicesResponse> {
  return request(
    `/api/devices?clientId=${encodeURIComponent(clientId)}`,
    authorizedRequest(accessToken),
  )
}

/** Moves playback to another device of the same account. */
export function transferPlayback(
  accessToken: string,
  target: { targetClientId: string; songId: string | null; positionSeconds: number | null; isPlaying: boolean },
): Promise<void> {
  return request('/api/devices/transfer', jsonRequest('POST', target, accessToken))
}

export function getActivity(accessToken: string): Promise<ActivityUser[]> {
  return request('/api/server/activity', authorizedRequest(accessToken))
}

export function getUserProfile(accessToken: string, userId: string): Promise<PublicUserProfile> {
  return request(
    `/api/users/${encodeURIComponent(userId)}/profile`,
    authorizedRequest(accessToken),
  )
}

export function searchUsers(
  accessToken: string,
  query: string,
): Promise<UserSearchResult[]> {
  return request(
    `/api/users/search?q=${encodeURIComponent(query)}`,
    authorizedRequest(accessToken),
  )
}

export interface ArtistSearchResult {
  name: string
  songCount: number
  coverSongId: string | null
  pictureUrl?: string | null
  /** Sum of the local tracks' Deezer popularity ranks. */
  popularity?: number
}

export function searchArtists(
  accessToken: string,
  query: string,
  limit = 8,
): Promise<ArtistSearchResult[]> {
  return request(
    `/api/artists/search?q=${encodeURIComponent(query)}&limit=${limit}`,
    authorizedRequest(accessToken),
  )
}

export interface AlbumSearchResult {
  name: string
  artist: string | null
  songCount: number
  coverSongId: string | null
  popularity: number
}

export interface SearchTopResult {
  kind: 'song' | 'artist' | 'album' | 'account'
  title: string
  subtitle: string
  songId: string | null
  artistName: string | null
  userId: string | null
}

export interface UnifiedSearchResponse {
  query: string
  topResult: SearchTopResult | null
  songs: Song[]
  hasMoreSongs: boolean
  artists: ArtistSearchResult[]
  albums: AlbumSearchResult[]
  accounts: UserSearchResult[]
}

export function searchLibrary(
  accessToken: string,
  query: string,
  options: { limit?: number; likedOnly?: boolean; signal?: AbortSignal } = {},
): Promise<UnifiedSearchResponse> {
  const params = [`q=${encodeURIComponent(query)}`]
  if (options.limit !== undefined) params.push(`limit=${options.limit}`)
  if (options.likedOnly) params.push('liked=true')
  const init: RequestInit = authorizedRequest(accessToken)
  if (options.signal) init.signal = options.signal
  return request(`/api/search?${params.join('&')}`, init)
}

export type MessageKind = 'text' | 'song' | 'artist' | 'album' | 'playlist'

export interface MessagePerson {
  userId: string
  username: string
  hasAvatar: boolean
  isOnline: boolean
}

export interface ChatMessage {
  id: string
  sender: MessagePerson
  recipient: MessagePerson
  kind: MessageKind
  song: Song | null
  artist: string | null
  album: string | null
  albumArtist: string | null
  albumCoverUrl: string | null
  albumUrl: string | null
  playlistId: string | null
  playlistName: string | null
  playlistSongCount: number | null
  text: string | null
  createdAt: string
  isRead: boolean
}

export interface MessageThread {
  person: MessagePerson
  lastMessage: ChatMessage | null
  unreadCount: number
  updatedAt: string
}

export interface SendMessageInput {
  recipientUserId: string
  kind: MessageKind
  songId?: string | null
  artist?: string | null
  album?: string | null
  albumArtist?: string | null
  albumCoverUrl?: string | null
  albumUrl?: string | null
  playlistId?: string | null
  text?: string | null
}

export function getMessageThreads(accessToken: string): Promise<MessageThread[]> {
  return request('/api/messages/threads', authorizedRequest(accessToken))
}

export function getConversation(
  accessToken: string,
  withUserId: string,
  before?: string,
): Promise<ChatMessage[]> {
  const params = new URLSearchParams({ withUserId })
  if (before) params.set('before', before)
  return request(`/api/messages?${params.toString()}`, authorizedRequest(accessToken))
}

export function sendChatMessage(
  accessToken: string,
  input: SendMessageInput,
): Promise<ChatMessage> {
  return request('/api/messages', jsonRequest('POST', input, accessToken))
}

export function markMessagesRead(accessToken: string, withUserId: string): Promise<void> {
  return request(
    '/api/messages/read',
    jsonRequest('POST', { withUserId }, accessToken),
  )
}

export function getUnreadMessageCount(accessToken: string): Promise<{ count: number }> {
  return request('/api/messages/unread', authorizedRequest(accessToken))
}

/** The playlist behind a shared card, including private playlists the friend sent. */
export function getMessagePlaylist(
  accessToken: string,
  messageId: string,
): Promise<PlaylistDetails> {
  return request(
    `/api/messages/${encodeURIComponent(messageId)}/playlist`,
    authorizedRequest(accessToken),
  )
}

export function copyMessagePlaylist(
  accessToken: string,
  messageId: string,
): Promise<PlaylistSummary> {
  return request(
    `/api/messages/${encodeURIComponent(messageId)}/playlist/copy`,
    jsonRequest('POST', {}, accessToken),
  )
}

/** The shared playlist's own cover, readable by both accounts in the chat. */
export async function getMessagePlaylistCover(
  accessToken: string,
  messageId: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(
    apiUrl(`/api/messages/${encodeURIComponent(messageId)}/playlist/cover`),
    { ...authorizedRequest(accessToken), signal },
  )
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(`Could not load the playlist cover (${response.status}).`, response.status)
  }
  return response.blob()
}

// MARK: - Listening parties

function partyAuthorizedRequest(accessToken: string, method?: 'DELETE'): RequestInit {
  return {
    ...(method ? { method } : {}),
    headers: {
      Authorization: `Bearer ${accessToken}`,
      'X-Jesty-Party-Client': getPartyClientId(),
    },
  }
}

export function getCurrentParty(accessToken: string): Promise<PartyState | null> {
  return request('/api/parties/current', partyAuthorizedRequest(accessToken))
}

function partyRequest(
  accessToken: string,
  method: 'POST' | 'PUT',
  body?: unknown,
): RequestInit {
  return {
    method,
    headers: {
      Authorization: `Bearer ${accessToken}`,
      'X-Jesty-Party-Client': getPartyClientId(),
      ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
    },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  }
}

export function createParty(accessToken: string): Promise<PartyState> {
  return request('/api/parties', partyRequest(accessToken, 'POST'), 'Could not start the party.')
}

export function joinParty(accessToken: string, code: string): Promise<PartyState> {
  return request(
    '/api/parties/join',
    {
      ...jsonRequest('POST', { code }, accessToken),
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${accessToken}`,
        'X-Jesty-Party-Client': getPartyClientId(),
      },
    },
    'Could not join that party.',
  )
}

export function getParty(accessToken: string, partyId: string): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}`,
    partyAuthorizedRequest(accessToken),
  )
}

export function leaveParty(accessToken: string, partyId: string): Promise<void> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}`,
    partyAuthorizedRequest(accessToken, 'DELETE'),
  )
}

export function updatePartyPlayback(
  accessToken: string,
  partyId: string,
  state: PartyPlaybackState,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/state`,
    partyRequest(accessToken, 'PUT', state),
  )
}

export function setPartyHostOnlyAudio(
  accessToken: string,
  partyId: string,
  enabled: boolean,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/host-only-audio`,
    partyRequest(accessToken, 'PUT', { enabled }),
    'Could not change where the audio plays.',
  )
}

export function requestPartySong(
  accessToken: string,
  partyId: string,
  songId: string,
  mode: PartySongMode,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/requests`,
    jsonRequest('POST', { songId, mode }, accessToken),
  )
}

export function acknowledgePartyRequest(
  accessToken: string,
  partyId: string,
  requestId: string,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/requests/${encodeURIComponent(requestId)}/ack`,
    partyRequest(accessToken, 'POST'),
  )
}

export function requestPartyCommand(
  accessToken: string,
  partyId: string,
  command: PartyCommandInput,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/commands`,
    jsonRequest('POST', command, accessToken),
    'Could not change the party playback.',
  )
}

export function acknowledgePartyCommand(
  accessToken: string,
  partyId: string,
  commandId: string,
): Promise<PartyState> {
  return request(
    `/api/parties/${encodeURIComponent(partyId)}/commands/${encodeURIComponent(commandId)}/ack`,
    partyRequest(accessToken, 'POST'),
  )
}

export function getUserPlaylist(
  accessToken: string,
  userId: string,
  playlistId: string,
): Promise<PlaylistDetails> {
  return request(
    `/api/users/${encodeURIComponent(userId)}/playlists/${encodeURIComponent(playlistId)}`,
    authorizedRequest(accessToken),
  )
}

export async function getUserPlaylistCover(
  accessToken: string,
  userId: string,
  playlistId: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(
    apiUrl(`/api/users/${encodeURIComponent(userId)}/playlists/${encodeURIComponent(playlistId)}/cover`),
    { ...authorizedRequest(accessToken), signal },
  )
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(`Could not load the playlist cover (${response.status}).`, response.status)
  }
  return response.blob()
}

// Refresh tokens rotate on the server and reusing one ends every session for the
// account. Several screens can notice the expired access token at the same time,
// so they all share a single request per refresh token. A caller that still holds
// a token another screen already rotated past gets the current pair instead of
// replaying a revoked one, which the server treats as theft and answers by ending
// every session on the account.
const refreshRequests = new Map<string, Promise<AuthTokens>>()
let currentTokens: AuthTokens | null = null

/** Remembers the newest token pair so a late caller never replays an old one. */
export function rememberAuthTokens(tokens: AuthTokens | null): void {
  currentTokens = tokens
}

export function refreshTokens(refreshToken: string): Promise<AuthTokens> {
  if (currentTokens && currentTokens.refreshToken !== refreshToken) {
    // This session already rotated past the caller's token; hand back the pair it
    // would have received, without rotating again.
    return Promise.resolve(currentTokens)
  }

  const pending = refreshRequests.get(refreshToken)
  if (pending) return pending

  const request$ = request<AuthTokens>(
    '/api/auth/refresh',
    jsonRequest('POST', {
      refreshToken,
      clientId: getClientId(),
      deviceName: deviceLabel(),
    }),
  )
    .then((tokens) => {
      currentTokens = tokens
      return tokens
    })
    .catch((error: unknown) => {
      // Another screen may have rotated the pair while this request was in flight
      // (its token is stored before ours is answered). That pair works, so adopt it
      // instead of signing this screen out for a token it no longer holds.
      if (currentTokens && currentTokens.refreshToken !== refreshToken) {
        return currentTokens
      }
      throw error
    })
    .finally(() => refreshRequests.delete(refreshToken))
  refreshRequests.set(refreshToken, request$)
  return request$
}

export function getAccountProfile(accessToken: string): Promise<AccountProfile> {
  return request('/api/account/profile', authorizedRequest(accessToken))
}

export function uploadAvatar(accessToken: string, file: File): Promise<void> {
  const formData = new FormData()
  formData.append('file', file, file.name)
  return request('/api/account/avatar', {
    method: 'PUT',
    headers: { Authorization: `Bearer ${accessToken}` },
    body: formData,
  })
}

export function deleteAccount(accessToken: string): Promise<void> {
  return request('/api/account', {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function deleteAvatar(accessToken: string): Promise<void> {
  return request('/api/account/avatar', {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export async function getAvatar(
  accessToken: string,
  userId: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(apiUrl(`/api/account/avatar/${encodeURIComponent(userId)}`), {
    ...authorizedRequest(accessToken),
    signal,
  })
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(`Could not load the avatar (${response.status}).`, response.status)
  }
  return response.blob()
}

export function updateAccountEmail(accessToken: string, email: string): Promise<void> {
  return request(
    '/api/account/profile/email',
    jsonRequest('PUT', { email }, accessToken),
  )
}

export function changeAccountPassword(
  accessToken: string,
  currentPassword: string,
  newPassword: string,
): Promise<AuthTokens> {
  return request(
    '/api/account/profile/password',
    jsonRequest('PUT', {
      currentPassword,
      newPassword,
      clientId: getClientId(),
      deviceName: deviceLabel(),
    }, accessToken),
  )
}

export interface ScrobblingSettings {
  listenBrainzConnected: boolean
}

export function getSessions(accessToken: string): Promise<SessionInfo[]> {
  return request('/api/auth/sessions', authorizedRequest(accessToken))
}

export function revokeSession(accessToken: string, id: string): Promise<void> {
  return request(`/api/auth/sessions/${encodeURIComponent(id)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function getScrobbling(accessToken: string): Promise<ScrobblingSettings> {
  return request('/api/account/scrobbling', authorizedRequest(accessToken))
}

export function updateScrobbling(
  accessToken: string,
  listenBrainzToken: string | null,
): Promise<ScrobblingSettings> {
  return request(
    '/api/account/scrobbling',
    jsonRequest('PUT', { listenBrainzToken }, accessToken),
  )
}

export async function logout(refreshToken: string): Promise<void> {
  await request('/api/auth/logout', jsonRequest('POST', { refreshToken }))
}

export function getSongs(accessToken: string): Promise<Song[]> {
  return request('/api/songs', authorizedRequest(accessToken))
}

export function getSong(accessToken: string, songId: string): Promise<Song> {
  return request(`/api/songs/${encodeURIComponent(songId)}`, authorizedRequest(accessToken))
}

export interface LibraryMeta {
  songCount: number
  libraryVersion: string
  searchMode: 'full' | 'paged'
  threshold: number
  /** Per-shelf stamps: a resume reloads only what changed. Optional for older servers. */
  likedVersion?: string
  ratingsVersion?: string
  playlistsVersion?: string
  messagesVersion?: string
  profileVersion?: string
  homeVersion?: string
  sharedPlaylistsVersion?: string
}

export interface PagedSongsResponse {
  songs: Song[]
  total: number
  page: number
  pageSize: number
  hasMore: boolean
}

export interface SongsQuery {
  page?: number
  pageSize?: number
  q?: string
  sort?: 'title' | 'album' | 'added' | 'artist' | 'popularity'
  direction?: 'asc' | 'desc'
  artist?: string
  album?: string
}

function songsQueryString(query: SongsQuery): string {
  const params = new URLSearchParams()
  if (query.page !== undefined) params.set('page', String(query.page))
  if (query.pageSize !== undefined) params.set('pageSize', String(query.pageSize))
  if (query.q?.trim()) params.set('q', query.q.trim())
  if (query.sort) params.set('sort', query.sort)
  if (query.direction) params.set('direction', query.direction)
  if (query.artist?.trim()) params.set('artist', query.artist.trim())
  if (query.album?.trim()) params.set('album', query.album.trim())
  const value = params.toString()
  return value ? `?${value}` : ''
}

export function getLibraryMeta(
  accessToken: string,
  mode?: 'paged' | 'full',
): Promise<LibraryMeta> {
  const query = mode ? `?mode=${mode}` : ''
  return request(`/api/library/meta${query}`, authorizedRequest(accessToken))
}

export function getSongsPage(
  accessToken: string,
  query: SongsQuery = {},
): Promise<PagedSongsResponse> {
  return request(`/api/songs${songsQueryString(query)}`, authorizedRequest(accessToken))
}

export function getLikedSongsPage(
  accessToken: string,
  query: SongsQuery = {},
): Promise<PagedSongsResponse> {
  return request(`/api/songs/liked${songsQueryString(query)}`, authorizedRequest(accessToken))
}

export async function getSongCover(
  accessToken: string,
  songId: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(
    apiUrl(`/api/songs/${encodeURIComponent(songId)}/cover`),
    { ...authorizedRequest(accessToken), signal },
  )
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(
      await readErrorMessage(response, `Could not load the cover art (${response.status}).`),
      response.status,
    )
  }
  return response.blob()
}

export async function getSongCoverUrl(
  accessToken: string,
  songId: string,
  signal?: AbortSignal,
): Promise<string | null> {
  const response = await fetch(
    apiUrl(`/api/songs/${encodeURIComponent(songId)}/cover-url`),
    { ...authorizedRequest(accessToken), signal },
  )
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(
      await readErrorMessage(response, `Could not resolve the cover URL (${response.status}).`),
      response.status,
    )
  }
  const result = await response.json() as { url?: string | null }
  return typeof result.url === 'string' && result.url.length > 0 ? result.url : null
}

export async function getSongLyrics(
  accessToken: string,
  songId: string,
  signal?: AbortSignal,
): Promise<SongLyrics | null> {
  const response = await fetch(
    apiUrl(`/api/songs/${encodeURIComponent(songId)}/lyrics`),
    { ...authorizedRequest(accessToken), signal },
  )
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(
      await readErrorMessage(response, `Could not load the lyrics (${response.status}).`),
      response.status,
    )
  }
  return response.json() as Promise<SongLyrics>
}

export function deleteSong(accessToken: string, songId: string): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function updateSong(accessToken: string, songId: string, edit: SongEdit): Promise<Song> {
  return request(
    `/api/songs/${encodeURIComponent(songId)}`,
    jsonRequest('PUT', {
      title: edit.title,
      artist: edit.artist,
      album: edit.album,
      // The server treats a missing field as null, so sending only the text
      // fields cleared the genre and year on every edit.
      genre: edit.genre,
      year: edit.year,
      country: edit.country,
    }, accessToken),
  )
}

/** Where a play started, so the server can attribute it to a shelf or a playlist. */
export interface PlayStart {
  sessionId?: string
  source?: 'home' | 'library' | 'liked' | 'playlist' | 'album' | 'profile' | 'search' | 'recommendation'
  sourceId?: string
  recommendationReason?: string
  recommendationRank?: number
  device?: 'web' | 'desktop' | 'ios'
}

/** What happened to a play, reported when the track ends, is skipped or the app closes. */
export interface PlayResult {
  sessionId?: string
  listenedSeconds: number
  completed: boolean
  skipped: boolean
}

export function recordPlay(accessToken: string, songId: string, start?: PlayStart): Promise<void> {
  const path = `/api/songs/${encodeURIComponent(songId)}/played`
  return request(
    path,
    start
      ? jsonRequest('POST', start, accessToken)
      : { ...authorizedRequest(accessToken), method: 'POST' },
  )
}

/** Tells the server how much of the track was heard, ending it in the listening log. */
export function recordListened(accessToken: string, songId: string, result: PlayResult): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}/listened`, jsonRequest('POST', result, accessToken))
}

export function getHome(
  accessToken: string,
  filters?: HomeFilters,
  refresh?: string,
): Promise<HomeData> {
  const params = new URLSearchParams()
  if (filters) {
    if (filters.preset !== 'for-you') params.set('preset', filters.preset)
    if (Math.abs(filters.familiarity - 0.5) > 0.001) {
      params.set('familiarity', filters.familiarity.toFixed(2))
    }
    if (filters.hideRecent) params.set('hideRecent', 'true')
    if (filters.likedArtistsOnly) params.set('likedArtistsOnly', 'true')
    if (filters.genre) params.set('genre', filters.genre)
    if (filters.origin) params.set('origin', filters.origin)
    if (filters.yearFrom !== null) params.set('yearFrom', String(filters.yearFrom))
    if (filters.yearTo !== null) params.set('yearTo', String(filters.yearTo))
    if (filters.energy !== null) params.set('energy', filters.energy.toFixed(2))
    if (filters.valence !== null) params.set('valence', filters.valence.toFixed(2))
  }
  // An explicit Refresh picks click re-rolls the shelf now instead of waiting
  // for the three-hour rotation window.
  if (refresh) params.set('refresh', refresh)
  const query = params.toString()
  return request(`/api/home${query ? `?${query}` : ''}`, authorizedRequest(accessToken))
}

/** "more" asks for similar tracks; "less" hides this one and cools its artist/album. */
export function sendRecommendationFeedback(
  accessToken: string,
  songId: string,
  kind: RecommendationFeedback,
): Promise<void> {
  return request(
    '/api/recommendations/feedback',
    jsonRequest('POST', { songId, kind }, accessToken),
  )
}

/** Artists this listener asked to keep out of Home and the radio. */
export function getBlockedArtists(accessToken: string): Promise<string[]> {
  return request('/api/recommendations/blocked-artists', authorizedRequest(accessToken))
}

export function blockArtist(accessToken: string, artist: string): Promise<void> {
  return request(
    '/api/recommendations/blocked-artists',
    jsonRequest('POST', { artist }, accessToken),
  )
}

export function unblockArtist(accessToken: string, artist: string): Promise<void> {
  return request(
    `/api/recommendations/blocked-artists?artist=${encodeURIComponent(artist)}`,
    { ...authorizedRequest(accessToken), method: 'DELETE' },
  )
}

export interface AudioAnalysisStatus {
  running: boolean
  processed: number
  total: number
  analyzed: number
  message: string | null
  startedAt: string
  finishedAt: string | null
}

export function getAudioAnalysis(accessToken: string): Promise<AudioAnalysisStatus | null> {
  return request('/api/library/analysis', authorizedRequest(accessToken))
}

export async function startAudioAnalysis(accessToken: string): Promise<AudioAnalysisStatus> {
  try {
    return await request('/api/library/analysis', {
      ...authorizedRequest(accessToken),
      method: 'POST',
    })
  } catch (error) {
    // A second start is refused with the running job in the body. Hand it back
    // instead of an error, so the UI can show where the run actually is.
    const running = error instanceof ApiError && error.status === 409
      ? (error.body as { status?: AudioAnalysisStatus } | undefined)?.status
      : undefined
    if (running) return running
    throw error
  }
}

export function cancelAudioAnalysis(accessToken: string): Promise<AudioAnalysisStatus> {
  return request('/api/library/analysis/cancel', {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

export interface GenreMatch {
  songId: string
  title: string
  artist: string | null
  album: string | null
  genre: string | null
  cover: boolean
  moved?: boolean
  previousTitle: string | null
}

export interface GenreLookupStatus {
  running: boolean
  processed: number
  total: number
  tagged: number
  message: string | null
  startedAt: string
  finishedAt: string | null
  matches?: GenreMatch[]
}

export function getGenreLookup(accessToken: string): Promise<GenreLookupStatus | null> {
  return request('/api/library/genres', authorizedRequest(accessToken))
}

/** Read-only job progress available to every listener, not only admins. */
export interface LibraryJobStatus {
  analysis: AudioAnalysisStatus | null
  genres: GenreLookupStatus | null
}

export function getLibraryStatus(accessToken: string): Promise<LibraryJobStatus> {
  return request('/api/library/status', authorizedRequest(accessToken))
}

export function startGenreLookup(accessToken: string): Promise<GenreLookupStatus> {
  return request('/api/library/genres', {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

/**
 * Tracks to keep playing with once a queue runs out. The ids already queued are
 * sent along so the server can avoid handing them back.
 */
export interface RadioRecommendationOptions {
  /** The track the queue started from; the server leans toward its genre and sound. */
  seedSongId?: string | null
  /** The Home controls, applied to the radio too so the queue keeps the mix. */
  filters?: HomeFilters
  /** ISO time when this station started, so its live window begins there. */
  stationStartedAt?: string | null
}

export function getRadioRecommendations(
  accessToken: string,
  exclude: string[],
  count = 10,
  options?: RadioRecommendationOptions,
): Promise<Recommendation[]> {
  return request('/api/recommendations', jsonRequest('POST', {
    exclude,
    count,
    seedSongId: options?.seedSongId ?? null,
    filters: options?.filters ?? null,
    stationStartedAt: options?.stationStartedAt ?? null,
  }, accessToken))
}

/**
 * Songs that sound like one chosen track, from the whole library. The server
 * ranks by content only, so a familiar track and one the listener has never
 * played compete the same way.
 */
export function getSimilarSongs(
  accessToken: string,
  songId: string,
  count = 20,
): Promise<Recommendation[]> {
  return request(
    `/api/songs/${songId}/similar?count=${count}`,
    authorizedRequest(accessToken),
  )
}

/** A new album or EP by an artist this listener plays, from the release check. */
export interface ReleaseNotification {
  artist: string
  album: string
  releaseDate: string | null
  recordType: string
  coverUrl: string | null
  url: string | null
}

/** New releases for the artists on this listener's history, cached on the server. */
export function getReleaseNotifications(accessToken: string): Promise<ReleaseNotification[]> {
  return request('/api/notifications/releases', authorizedRequest(accessToken))
}

/** The newest release date this account has opened the bell on, across every device. */
export interface ReleaseSeenState {
  seenDate: string | null
}

export function getReleaseSeen(accessToken: string): Promise<ReleaseSeenState> {
  return request('/api/notifications/releases/seen', authorizedRequest(accessToken))
}

/** Marks the bell as opened so the badge clears on the other devices too. */
export function markReleaseSeen(accessToken: string, date: string): Promise<ReleaseSeenState> {
  return request(
    '/api/notifications/releases/seen',
    jsonRequest('POST', { date }, accessToken),
  )
}

/** Searches the public radio directory; the server does the lookup, the client streams. */
export function searchRadioStations(
  accessToken: string,
  options: { query?: string; country?: string; tag?: string; limit?: number } = {},
): Promise<RadioStation[]> {
  const params = new URLSearchParams()
  if (options.query?.trim()) params.set('q', options.query.trim())
  if (options.country) params.set('country', options.country)
  if (options.tag) params.set('tag', options.tag)
  params.set('limit', String(options.limit ?? 36))
  return request(`/api/radio/search?${params.toString()}`, authorizedRequest(accessToken))
}

export function getRadioCountries(accessToken: string): Promise<RadioCountry[]> {
  return request('/api/radio/countries', authorizedRequest(accessToken))
}

export function scanSongsIfNeeded(accessToken: string): Promise<ScanResult> {
  return request('/api/songs/scan?ifCountChanged=true', {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

/** Full rescan: re-reads tags for every file, including genre and year. */
export function scanLibrary(accessToken: string): Promise<ScanResult> {
  return request('/api/songs/scan', {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

export function importSongs(accessToken: string, files: File[]): Promise<ScanResult> {
  const formData = new FormData()
  for (const file of files) {
    formData.append('files', file, file.name)
  }
  return request('/api/songs/import', {
    method: 'POST',
    headers: { Authorization: `Bearer ${accessToken}` },
    body: formData,
  })
}

export interface ServerUpdateStatus {
  supported: boolean
  available: boolean
  currentRevision: string | null
  latestRevision: string | null
  branch: string | null
  reason: string | null
  checkedAt: string
  updateRunning: boolean
  partyRunning: boolean
}

export function getServerUpdate(accessToken: string): Promise<ServerUpdateStatus> {
  return request('/api/server/update', authorizedRequest(accessToken))
}

export interface ServerUpdateState {
  supported: boolean
  available: boolean
  currentRevision: string | null
  latestRevision: string | null
  updateRunning: boolean
  partyRunning: boolean
}

/** Cheap local check (no remote fetch) used while an update is running. */
export function getServerUpdateState(accessToken: string): Promise<ServerUpdateState> {
  return request('/api/server/update/state', authorizedRequest(accessToken))
}

export function startServerUpdate(accessToken: string): Promise<{ message?: string }> {
  return request(
    '/api/server/update',
    { ...authorizedRequest(accessToken), method: 'POST' },
    'Could not start the server update.',
  )
}

export function getLikedSongs(accessToken: string): Promise<Song[]> {
  return request('/api/songs/liked', authorizedRequest(accessToken))
}

export function getRatings(accessToken: string): Promise<SongRatingInfo[]> {
  return request('/api/ratings', authorizedRequest(accessToken))
}

export function rateSong(accessToken: string, songId: string, rating: number): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}/rating`, {
    ...jsonRequest('PUT', { rating }, accessToken),
  })
}

export function clearRating(accessToken: string, songId: string): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}/rating`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function getSmartPlaylists(accessToken: string): Promise<SmartPlaylistSummary[]> {
  return request('/api/smart-playlists', authorizedRequest(accessToken))
}

export function getSmartPlaylist(
  accessToken: string,
  playlistId: string,
): Promise<SmartPlaylistDetails> {
  return request(
    `/api/smart-playlists/${encodeURIComponent(playlistId)}`,
    authorizedRequest(accessToken),
  )
}

export function createSmartPlaylist(
  accessToken: string,
  name: string,
  rules: SmartPlaylistRules,
): Promise<SmartPlaylistDetails> {
  return request(
    '/api/smart-playlists',
    jsonRequest('POST', { name, rules }, accessToken),
  )
}

export function updateSmartPlaylist(
  accessToken: string,
  playlistId: string,
  name: string,
  rules: SmartPlaylistRules,
): Promise<SmartPlaylistDetails> {
  return request(
    `/api/smart-playlists/${encodeURIComponent(playlistId)}`,
    jsonRequest('PUT', { name, rules }, accessToken),
  )
}

export async function deleteSmartPlaylist(
  accessToken: string,
  playlistId: string,
): Promise<void> {
  await request(`/api/smart-playlists/${encodeURIComponent(playlistId)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function getTasteProfile(accessToken: string): Promise<TasteProfile> {
  return request('/api/account/taste', authorizedRequest(accessToken))
}

export function updateTasteProfile(
  accessToken: string,
  profile: UpdateTasteProfileRequest,
): Promise<TasteProfile> {
  return request('/api/account/taste', jsonRequest('PUT', profile, accessToken))
}

export function getRecap(accessToken: string, year?: number): Promise<YearRecap> {
  const query = year ? `?year=${year}` : ''
  return request(`/api/recap${query}`, authorizedRequest(accessToken))
}

export function getPlaylists(accessToken: string): Promise<PlaylistSummary[]> {
  return request('/api/playlists', authorizedRequest(accessToken))
}

export function getPlaylist(accessToken: string, playlistId: string): Promise<PlaylistDetails> {
  return request(`/api/playlists/${encodeURIComponent(playlistId)}`, authorizedRequest(accessToken))
}

export function createPlaylist(accessToken: string, name: string): Promise<PlaylistSummary> {
  return request('/api/playlists', {
    ...jsonRequest('POST', { name }, accessToken),
  })
}

export function setPlaylistVisibility(
  accessToken: string,
  playlistId: string,
  isPublic: boolean,
): Promise<void> {
  return request(`/api/playlists/${encodeURIComponent(playlistId)}/visibility`, {
    ...jsonRequest('PUT', { isPublic }, accessToken),
  })
}

export function leavePlaylist(accessToken: string, playlistId: string): Promise<void> {
  return request(`/api/playlists/${encodeURIComponent(playlistId)}/membership`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function deletePlaylist(accessToken: string, playlistId: string): Promise<void> {
  return request(`/api/playlists/${encodeURIComponent(playlistId)}`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function uploadPlaylistCover(
  accessToken: string,
  playlistId: string,
  file: File,
): Promise<void> {
  const formData = new FormData()
  formData.append('file', file, file.name)
  return request(`/api/playlists/${encodeURIComponent(playlistId)}/cover`, {
    method: 'PUT',
    headers: { Authorization: `Bearer ${accessToken}` },
    body: formData,
  })
}

export type CollectionCoverScope = 'library' | 'liked'

/// Which fixed collection covers exist for this listener, with the time each
/// was last changed so the image cache can be keyed by content.
export interface CollectionCoverState {
  library: boolean
  libraryUpdatedAt: string | null
  liked: boolean
  likedUpdatedAt: string | null
}

export function getCollectionCoverState(
  accessToken: string,
): Promise<CollectionCoverState> {
  return request('/api/collections/covers', authorizedRequest(accessToken))
}

export function uploadCollectionCover(
  accessToken: string,
  scope: CollectionCoverScope,
  file: File,
): Promise<void> {
  const formData = new FormData()
  formData.append('file', file, file.name)
  return request(`/api/collections/${scope}/cover`, {
    method: 'PUT',
    headers: { Authorization: `Bearer ${accessToken}` },
    body: formData,
  })
}

export function deleteCollectionCover(
  accessToken: string,
  scope: CollectionCoverScope,
): Promise<void> {
  return request(`/api/collections/${scope}/cover`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export async function getCollectionCover(
  accessToken: string,
  scope: CollectionCoverScope,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(apiUrl(`/api/collections/${scope}/cover`), {
    ...authorizedRequest(accessToken),
    signal,
  })
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(`Could not load the collection cover (${response.status}).`, response.status)
  }
  return response.blob()
}

export function deletePlaylistCover(accessToken: string, playlistId: string): Promise<void> {
  return request(`/api/playlists/${encodeURIComponent(playlistId)}/cover`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export async function getPlaylistCover(
  accessToken: string,
  playlistId: string,
  signal?: AbortSignal,
): Promise<Blob | null> {
  const response = await fetch(apiUrl(`/api/playlists/${encodeURIComponent(playlistId)}/cover`), {
    ...authorizedRequest(accessToken),
    signal,
  })
  if (response.status === 404) return null
  if (!response.ok) {
    throw new ApiError(`Could not load the playlist cover (${response.status}).`, response.status)
  }
  return response.blob()
}

export function addSongToPlaylist(
  accessToken: string,
  playlistId: string,
  songId: string,
  allowDuplicate = false,
): Promise<void> {
  const query = allowDuplicate ? '?allowDuplicate=true' : ''
  return request(
    `/api/playlists/${encodeURIComponent(playlistId)}/songs/${encodeURIComponent(songId)}${query}`,
    { ...authorizedRequest(accessToken), method: 'PUT' },
  )
}

export function getPlaylistMembers(
  accessToken: string,
  playlistId: string,
): Promise<PlaylistMemberInfo[]> {
  return request(
    `/api/playlists/${encodeURIComponent(playlistId)}/members`,
    authorizedRequest(accessToken),
  )
}

export function addPlaylistMember(
  accessToken: string,
  playlistId: string,
  username: string,
): Promise<void> {
  return request(
    `/api/playlists/${encodeURIComponent(playlistId)}/members`,
    jsonRequest('POST', { username }, accessToken),
  )
}

export function removePlaylistMember(
  accessToken: string,
  playlistId: string,
  memberUserId: string,
): Promise<void> {
  return request(
    `/api/playlists/${encodeURIComponent(playlistId)}/members/${encodeURIComponent(memberUserId)}`,
    { ...authorizedRequest(accessToken), method: 'DELETE' },
  )
}

export function copyUserPlaylist(
  accessToken: string,
  ownerUserId: string,
  playlistId: string,
  name?: string,
): Promise<PlaylistSummary> {
  return request(
    `/api/users/${encodeURIComponent(ownerUserId)}/playlists/${encodeURIComponent(playlistId)}/copy`,
    jsonRequest('POST', { name: name ?? null }, accessToken),
  )
}

export function removeSongFromPlaylist(
  accessToken: string,
  playlistId: string,
  songId: string,
): Promise<void> {
  return request(
    `/api/playlists/${encodeURIComponent(playlistId)}/songs/${encodeURIComponent(songId)}`,
    { ...authorizedRequest(accessToken), method: 'DELETE' },
  )
}

export function likeSong(accessToken: string, songId: string): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}/like`, {
    ...authorizedRequest(accessToken),
    method: 'PUT',
  })
}

export function unlikeSong(accessToken: string, songId: string): Promise<void> {
  return request(`/api/songs/${encodeURIComponent(songId)}/like`, {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function getPlaybackTicket(accessToken: string, songId: string): Promise<PlaybackTicket> {
  return request(`/api/songs/${encodeURIComponent(songId)}/playback`, {
    ...authorizedRequest(accessToken),
    method: 'POST',
  })
}

export interface RadioDjStatus {
  enabled: boolean
  ttsConfigured: boolean
  llmConfigured: boolean
  /** Live probe result; older servers omit it. */
  ready?: boolean
  ttsReachable?: boolean
  llmReachable?: boolean
  stationName: string
}

export interface RadioDjIntroResponse {
  script: string
  voice: string
  voiceLabel: string
  usedLlm: boolean
  hasAudio: boolean
  clipId: string | null
  audioUrl: string | null
}

export function getRadioDjStatus(accessToken: string): Promise<RadioDjStatus> {
  return request('/api/radio-dj/status', authorizedRequest(accessToken))
}

export interface RadioDjUserVoiceStatus {
  hasCustomVoice: boolean
  useCustomVoice: boolean
  refText: string | null
  durationSeconds: number | null
  updatedAt: string | null
}

export function getRadioDjVoice(accessToken: string): Promise<RadioDjUserVoiceStatus> {
  return request('/api/radio-dj/voice', authorizedRequest(accessToken))
}

export function uploadRadioDjVoice(
  accessToken: string,
  file: File,
  refText: string,
): Promise<RadioDjUserVoiceStatus> {
  const formData = new FormData()
  formData.append('audio', file, file.name)
  formData.append('refText', refText)
  return request('/api/radio-dj/voice', {
    method: 'POST',
    headers: { Authorization: `Bearer ${accessToken}` },
    body: formData,
  })
}

export function setRadioDjVoicePreference(
  accessToken: string,
  useCustom: boolean,
): Promise<RadioDjUserVoiceStatus> {
  return request(
    '/api/radio-dj/voice',
    jsonRequest('PUT', { useCustom }, accessToken),
  )
}

export function deleteRadioDjVoice(accessToken: string): Promise<RadioDjUserVoiceStatus> {
  return request('/api/radio-dj/voice', {
    ...authorizedRequest(accessToken),
    method: 'DELETE',
  })
}

export function generateRadioDjIntro(
  accessToken: string,
  input: {
    nextSongId: string
    previousSongId?: string | null
    voice?: string | null
    localHour?: number
  },
): Promise<RadioDjIntroResponse> {
  return request(
    '/api/radio-dj/intro',
    jsonRequest('POST', input, accessToken),
  )
}

export function previewRadioDjVoice(
  accessToken: string,
  input: { voice?: string; localHour?: number } = {},
): Promise<RadioDjIntroResponse> {
  return request(
    '/api/radio-dj/preview',
    jsonRequest('POST', input, accessToken),
  )
}

export async function fetchRadioDjClipUrl(
  accessToken: string,
  audioPath: string,
  signal?: AbortSignal,
): Promise<string | null> {
  const response = await fetch(apiUrl(audioPath), {
    ...authorizedRequest(accessToken),
    signal,
  })
  if (!response.ok) return null
  const blob = await response.blob()
  if (blob.size === 0) return null
  return URL.createObjectURL(blob)
}

function authorizedRequest(accessToken: string): RequestInit {
  return { headers: { Authorization: `Bearer ${accessToken}` } }
}
