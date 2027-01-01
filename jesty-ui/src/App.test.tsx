import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  ApiError,
  addSongToPlaylist,
  changeAccountPassword,
  copyUserPlaylist,
  createParty,
  createPlaylist,
  createSmartPlaylist,
  deleteAccount,
  deletePlaylist,
  deletePlaylistCover,
  deleteSmartPlaylist,
  deleteSong,
  getAccountProfile,
  getActivity,
  getAudioAnalysis,
  getArtist,
  getAvatar,
  getCollectionCoverState,
  getDevices,
  getGenreLookup,
  getHome,
  getLibraryMeta,
  getLikedSongs,
  getRatings,
  getSmartPlaylist,
  getSmartPlaylists,
  getTasteProfile,
  getMessageThreads,
  getConversation,
  sendChatMessage,
  getParty,
  getPlaylistCover,
  getPlaybackTicket,
  getUserPlaylistCover,
  copyMessagePlaylist,
  getPlaylist,
  getPlaylists,
  getRadioCountries,
  getRadioRecommendations,
  getReleaseNotifications,
  getReleaseSeen,
  getSimilarSongs,
  getSongsPage,
  getRegistrationStatus,
  getServerSettings,
  getServerUpdate,
  getServerUpdateState,
  getSharedPlaylist,
  getSharedPlaylists,
  getSong,
  getSongCover,
  getSongLyrics,
  getSongs,
  getUserPlaylist,
  getUserProfile,
  importSharedPlaylist,
  importSongs,
  joinParty,
  likeSong,
  login,
  markReleaseSeen,
  refreshTokens,
  registerAccount,
  searchLibrary,
  searchRadioStations,
  searchUsers,
  recordPlay,
  removeSongFromPlaylist,
  requestPartyCommand,
  startGenreLookup,
  startServerUpdate,
  transferPlayback,
  updateAccountEmail,
  updateSmartPlaylist,
  updateTasteProfile,
  updatePartyPlayback,
  updateSong,
  uploadPlaylistCover,
  uploadCollectionCover,
  deleteCollectionCover,
  scanSongsIfNeeded,
  sendPresence,
  sendRecommendationFeedback,
  type AuthTokens,
  type AccountProfile,
  type PartyState,
  type PlaylistDetails,
  type PlaylistSummary,
  type Song,
} from './api'
import { forgetServer, getSavedServers, getServerUrl, rememberServer, setServerUrl } from './serverUrl'
import { currentServerKey, getOfflinePlaylist, saveOfflinePlaylist } from './offline'
import { pendingPlays } from './pendingPlays'
import { getClientId, getPartyClientId } from './clientId'
import { clearCovers } from './coverCache'
import { clearAudioCache, storeCachedAudio } from './audioCache'
import { emptySearchResponse } from './searchCache'
import App from './App'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    acknowledgePartyRequest: vi.fn(),
    addSongToPlaylist: vi.fn(),
    changeAccountPassword: vi.fn(),
    copyUserPlaylist: vi.fn(),
    createParty: vi.fn(),
    createPlaylist: vi.fn(),
    deleteAccount: vi.fn(),
    deleteAvatar: vi.fn(),
    deletePlaylist: vi.fn(),
    deletePlaylistCover: vi.fn(),
    deleteSong: vi.fn(),
    getAccountProfile: vi.fn(),
    getActivity: vi.fn(),
    getAudioAnalysis: vi.fn().mockResolvedValue(null),
    getArtist: vi.fn().mockResolvedValue({
      name: 'City Lights',
      pictureUrl: null,
      deezerUrl: null,
      fans: null,
      albums: [],
    }),
    getAvatar: vi.fn(),
    getBlockedArtists: vi.fn().mockResolvedValue([]),
    blockArtist: vi.fn(),
    unblockArtist: vi.fn(),
    getCollectionCoverState: vi.fn().mockResolvedValue({
      library: false,
      libraryUpdatedAt: null,
      liked: false,
      likedUpdatedAt: null,
    }),
    getCurrentParty: vi.fn().mockResolvedValue(null),
    getDevices: vi.fn().mockResolvedValue({
      devices: [],
      activeClientId: null,
      shouldPause: false,
      command: null,
    }),
    getGenreLookup: vi.fn().mockResolvedValue(null),
    getHome: vi.fn(),
    getLibraryMeta: vi.fn(),
    getSongsPage: vi.fn(),
    getLibraryRoot: vi.fn().mockResolvedValue({ path: '/music' }),
    getSharedPlaylists: vi.fn().mockResolvedValue([]),
    getSharedPlaylist: vi.fn(),
    dismissSharedPlaylist: vi.fn(),
    restoreSharedPlaylist: vi.fn(),
    getSyncConfig: vi.fn().mockResolvedValue({ syncKey: 'test-key', peers: [], status: null }),
    getSyncStatus: vi.fn().mockResolvedValue(null),
    getSyncPairing: vi.fn().mockResolvedValue({
      code: 'JST1.test',
      url: 'http://127.0.0.1:5080',
      key: 'test-key',
    }),
    pairServer: vi.fn(),
    rotateSyncKey: vi.fn().mockResolvedValue({ syncKey: 'new-test-key' }),
    addServerPeer: vi.fn(),
    removeServerPeer: vi.fn(),
    runServerSync: vi.fn(),
    cancelServerSync: vi.fn(),
    getServerConnectInfo: vi.fn().mockResolvedValue({
      url: 'http://127.0.0.1:5080',
      inviteCode: null,
      requireInvite: false,
    }),
    getServerConnectQr: vi.fn().mockResolvedValue(null),
    importSharedPlaylist: vi.fn(),
    getLikedSongs: vi.fn(),
    getRatings: vi.fn().mockResolvedValue([]),
    getSmartPlaylists: vi.fn().mockResolvedValue([]),
    getSmartPlaylist: vi.fn(),
    createSmartPlaylist: vi.fn(),
    updateSmartPlaylist: vi.fn(),
    deleteSmartPlaylist: vi.fn(),
    getTasteProfile: vi.fn().mockResolvedValue({
      configured: true,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [],
      availableOrigins: [],
      availableArtists: [],
    }),
    updateTasteProfile: vi.fn(),
    rateSong: vi.fn(),
    clearRating: vi.fn(),
    getPlaybackTicket: vi.fn(),
    getParty: vi.fn(),
    getPlaylist: vi.fn(),
    getPlaylistCover: vi.fn(),
    getPlaylists: vi.fn(),
    getRadioCountries: vi.fn(),
    getRadioRecommendations: vi.fn(),
    getReleaseNotifications: vi.fn(),
    getReleaseSeen: vi.fn().mockResolvedValue({ seenDate: null }),
    markReleaseSeen: vi.fn().mockResolvedValue({ seenDate: null }),
    getRegistrationStatus: vi.fn(),
    getServerSettings: vi.fn(),
    getServerUpdate: vi.fn().mockResolvedValue({
      supported: false,
      available: false,
      currentRevision: null,
      latestRevision: null,
      branch: null,
      reason: 'Updates are not configured in this test',
      checkedAt: '2026-12-04T12:00:00Z',
      updateRunning: false,
      partyRunning: false,
    }),
    getSimilarSongs: vi.fn().mockResolvedValue([]),
    getServerUpdateState: vi.fn().mockResolvedValue({
      supported: false,
      available: false,
      currentRevision: null,
      latestRevision: null,
      updateRunning: false,
      partyRunning: false,
    }),
    getSong: vi.fn(),
    getSongCover: vi.fn(),
    getSongLyrics: vi.fn(),
    getSongs: vi.fn(),
    getUnreadMessageCount: vi.fn().mockResolvedValue({ count: 0 }),
    getMessageThreads: vi.fn().mockResolvedValue([]),
    getConversation: vi.fn().mockResolvedValue([]),
    sendChatMessage: vi.fn(),
    markMessagesRead: vi.fn().mockResolvedValue(undefined),
    getMessagePlaylist: vi.fn(),
    getMessagePlaylistCover: vi.fn().mockResolvedValue(null),
    copyMessagePlaylist: vi.fn(),
    getUserPlaylist: vi.fn(),
    getUserPlaylistCover: vi.fn(),
    getUserProfile: vi.fn(),
    importSongs: vi.fn(),
    joinParty: vi.fn(),
    leaveParty: vi.fn(),
    likeSong: vi.fn(),
    login: vi.fn(),
    logout: vi.fn(),
    recordPlay: vi.fn(),
    recordListened: vi.fn(),
    removeSongFromPlaylist: vi.fn(),
    requestPartyCommand: vi.fn(),
    requestPartySong: vi.fn(),
    refreshTokens: vi.fn(),
    registerAccount: vi.fn(),
    scanLibrary: vi.fn().mockResolvedValue({
      discoveredCount: 0,
      addedCount: 0,
      updatedCount: 0,
      skippedCount: 0,
      removedCount: 0,
    }),
    scanSongsIfNeeded: vi.fn(),
    startAudioAnalysis: vi.fn().mockResolvedValue(null),
    startGenreLookup: vi.fn(),
    searchArtists: vi.fn().mockResolvedValue([]),
    searchLibrary: vi.fn(),
    searchRadioStations: vi.fn(),
    searchUsers: vi.fn(),
    sendPresence: vi.fn(),
    sendRecommendationFeedback: vi.fn(),
    startServerUpdate: vi.fn(),
    transferPlayback: vi.fn(),
    updateAccountEmail: vi.fn(),
    updatePartyPlayback: vi.fn(),
    updateServerSettings: vi.fn(),
    updateSong: vi.fn(),
    uploadAvatar: vi.fn(),
    uploadPlaylistCover: vi.fn(),
    uploadCollectionCover: vi.fn(),
    deleteCollectionCover: vi.fn(),
  }
})

const authTokens: AuthTokens = {
  userId: 'user-id',
  username: 'david',
  accessToken: 'access-token',
  accessTokenExpiresAt: '2026-12-02T15:00:00Z',
  refreshToken: 'refresh-token',
  refreshTokenExpiresAt: '2027-01-01T00:00:00Z',
  role: 'admin',
}

const refreshedTokens = { ...authTokens, accessToken: 'new-access-token', refreshToken: 'new-refresh-token' }
let restoreUrlMethods: (() => void) | null = null

const songs: Song[] = [
  {
    id: 'song-1',
    title: 'First Train',
    artist: 'City Lights',
    album: 'Weekend Synth',
    filePath: '/music/Artist/Weekend Synth/first-train.wav',
    format: 'wav',
    durationSeconds: 75,
    sizeBytes: 1200,
    modifiedAt: '2026-12-01T12:00:00Z',
    indexedAt: '2026-12-02T12:00:00Z',
  },
  {
    id: 'song-2',
    title: 'Quiet Orbit',
    artist: 'Soft Circuits',
    album: null,
    filePath: '/music/quiet-orbit.wav',
    format: 'wav',
    durationSeconds: 60,
    sizeBytes: 1300,
    modifiedAt: '2026-12-01T12:00:00Z',
    indexedAt: '2026-12-02T12:00:00Z',
  },
]

const thirdSong: Song = {
  id: 'song-3',
  title: 'Third Rail',
  artist: 'Neon Drift',
  album: null,
  filePath: '/music/third-rail.wav',
  format: 'wav',
  durationSeconds: 90,
  sizeBytes: 1400,
  modifiedAt: '2026-12-01T12:00:00Z',
  indexedAt: '2026-12-02T12:00:00Z',
}

afterEach(() => {
  cleanup()
  vi.useRealTimers()
  restoreUrlMethods?.()
  restoreUrlMethods = null
  setServerUrl('')
  clearCovers()
  clearAudioCache()
  vi.unstubAllGlobals()
  sessionStorage.clear()
  localStorage.clear()
  delete document.documentElement.dataset.theme
  vi.clearAllMocks()
  vi.restoreAllMocks()
})

beforeEach(() => {
  vi.mocked(getAccountProfile).mockResolvedValue({
    userId: 'user-id',
    username: 'david',
    email: null,
    role: 'admin',
    hasAvatar: false,
  } satisfies AccountProfile)
  vi.mocked(getAvatar).mockResolvedValue(null)
  vi.mocked(getHome).mockResolvedValue({ recommended: [], recentlyPlayed: [] })
  vi.mocked(getLibraryMeta).mockResolvedValue({
    songCount: 0,
    libraryVersion: 'test',
    searchMode: 'full',
    threshold: 20000,
  })
  vi.mocked(getSongsPage).mockResolvedValue({
    songs: [],
    total: 0,
    page: 1,
    pageSize: 60,
    hasMore: false,
  })
  vi.mocked(getRegistrationStatus).mockResolvedValue({
    registrationOpen: true,
    requiresInvite: false,
  })
  vi.mocked(getServerSettings).mockResolvedValue({ requireInvite: false })
  vi.mocked(getActivity).mockResolvedValue([])
  vi.mocked(sendPresence).mockResolvedValue({ shouldPause: false })
  vi.mocked(sendRecommendationFeedback).mockResolvedValue()
  vi.mocked(recordPlay).mockResolvedValue()
  vi.mocked(getRadioRecommendations).mockResolvedValue([])
  vi.mocked(getReleaseNotifications).mockResolvedValue([])
  vi.mocked(getReleaseSeen).mockResolvedValue({ seenDate: null })
  vi.mocked(markReleaseSeen).mockResolvedValue({ seenDate: null })
  vi.mocked(getSharedPlaylists).mockResolvedValue([])
  vi.mocked(getRadioCountries).mockResolvedValue([])
  vi.mocked(searchRadioStations).mockResolvedValue([])
  vi.mocked(searchLibrary).mockResolvedValue(emptySearchResponse())
  vi.mocked(changeAccountPassword).mockResolvedValue(refreshedTokens)
  vi.mocked(getLikedSongs).mockResolvedValue([])
  vi.mocked(getRatings).mockResolvedValue([])
  vi.mocked(getSmartPlaylists).mockResolvedValue([])
  vi.mocked(getTasteProfile).mockResolvedValue({
    configured: true,
    genres: [],
    origins: [],
    artists: [],
    availableGenres: [],
    availableOrigins: [],
    availableArtists: [],
  })
  vi.mocked(getSongCover).mockResolvedValue(null)
  vi.mocked(getSongLyrics).mockResolvedValue(null)
  vi.mocked(getPlaylists).mockResolvedValue([])
  vi.mocked(getPlaylist).mockResolvedValue({
    id: 'playlist-1',
    name: 'Evening mix',
    createdAt: '2026-12-01T12:00:00Z',
    updatedAt: '2026-12-01T12:00:00Z',
    songCount: 0,
    songs: [],
  })
  vi.mocked(createPlaylist).mockResolvedValue({
    id: 'playlist-1',
    name: 'Evening mix',
    createdAt: '2026-12-01T12:00:00Z',
    updatedAt: '2026-12-01T12:00:00Z',
    songCount: 0,
  })
  vi.mocked(getPlaybackTicket).mockResolvedValue({
    streamUrl: '/api/songs/song-1/stream',
    expiresAt: '2099-12-02T15:00:00Z',
  })
})

function openLibrary() {
  fireEvent.click(screen.getByRole('button', { name: /^Library/ }))
}

function mockPlaylist(playlistSongs: Song[], name = 'Evening mix'): PlaylistSummary {
  const playlist: PlaylistSummary = {
    id: 'playlist-1',
    name,
    createdAt: '2026-12-01T12:00:00Z',
    updatedAt: '2026-12-01T12:00:00Z',
    songCount: playlistSongs.length,
  }
  vi.mocked(getPlaylists).mockResolvedValue([playlist])
  vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: playlistSongs })
  return playlist
}

async function openPlaylist(name: string, firstSong: Song) {
  openLibrary()
  fireEvent.click(await screen.findByRole('button', { name: new RegExp(name) }))
  await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1'))
  await screen.findByRole('button', { name: `Play ${firstSong.title}` })
}

describe('Jesty UI', () => {
  it('signs in and shows searchable songs from the server', async () => {
    vi.mocked(login).mockResolvedValue(authTokens)
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)

    fireEvent.change(screen.getByLabelText(/Username/), { target: { value: 'david' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'a-secure-password' } })
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))

    fireEvent.click(await screen.findByRole('button', { name: /^Library/ }))
    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.getByText('Quiet Orbit')).toBeTruthy()
    expect(screen.getByTitle('Duration 1:15')).toBeTruthy()
    expect(screen.getByTitle('File size 1.2 KB')).toBeTruthy()
    expect(screen.getByTitle('Duration 1:00')).toBeTruthy()
    expect(screen.getByTitle('File size 1.3 KB')).toBeTruthy()
    expect(screen.getByText('No playlists yet')).toBeTruthy()
    expect(screen.queryByText('Original audio stays on your device.')).toBeNull()
    expect(screen.queryByRole('combobox')).toBeNull()
    expect(login).toHaveBeenCalledWith('david', 'a-secure-password')
    expect(getSongs).toHaveBeenCalledWith(authTokens.accessToken)
    expect(localStorage.getItem('jesty-session')).toContain('refresh-token')

    fireEvent.change(screen.getByRole('searchbox', { name: 'Search your library and accounts' }), {
      target: { value: 'Soft Circuits' },
    })

    expect(screen.getByText('Quiet Orbit')).toBeTruthy()
    expect(screen.queryByText('First Train')).toBeNull()
  })

  it('searches by artist and title together across the library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([
      {
        ...songs[0]!,
        id: 'x-balvin',
        title: 'X',
        artist: 'J Balvin',
        album: 'Vibras',
        filePath: '/music/J Balvin/Vibras/x.wav',
      },
      {
        ...songs[0]!,
        id: 'x-other',
        title: 'X',
        artist: 'Other Artist',
        album: 'Other',
        filePath: '/music/Other Artist/Other/x.wav',
      },
      {
        ...songs[0]!,
        id: 'acasa-smiley',
        title: 'Acasă',
        artist: 'Smiley',
        album: 'Acasă',
        filePath: '/music/Smiley/Acasa/acasa.wav',
      },
    ])
    render(<App />)
    openLibrary()

    const search = await screen.findByRole('searchbox', { name: 'Search your library and accounts' })
    fireEvent.change(search, { target: { value: 'j balvin x' } })
    expect(await screen.findByText('J Balvin')).toBeTruthy()
    expect(screen.getAllByRole('article')).toHaveLength(1)
    expect(screen.queryByText('Other Artist')).toBeNull()

    fireEvent.change(search, { target: { value: 'smiley acasa' } })
    await waitFor(() => expect(screen.getAllByRole('article')).toHaveLength(1))
    expect(screen.getByText('Smiley')).toBeTruthy()
    expect(screen.queryByText('J Balvin')).toBeNull()
  })

  it('keeps the session in localStorage so it survives a restart', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(localStorage.getItem('jesty-session')).toContain('refresh-token')
    await waitFor(() => expect(sessionStorage.getItem('jesty-session')).toBeNull())
  })

  it('uses embedded track artwork for song covers and the player', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getSongCover).mockResolvedValue(new Blob(['cover'], { type: 'image/jpeg' }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const originalCreateObjectUrl = URL.createObjectURL
    const originalRevokeObjectUrl = URL.revokeObjectURL
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      value: vi.fn(() => 'blob:cover-art'),
    })
    Object.defineProperty(URL, 'revokeObjectURL', {
      configurable: true,
      value: vi.fn(),
    })
    restoreUrlMethods = () => {
      if (originalCreateObjectUrl) {
        Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreateObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'createObjectURL')
      }
      if (originalRevokeObjectUrl) {
        Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevokeObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'revokeObjectURL')
      }
    }

    render(<App />)
    openLibrary()
    const coverImage = await screen.findByRole('img', { name: 'First Train cover art' })
    expect(coverImage.parentElement?.className).toContain('cover-art--loaded')
    fireEvent.click(screen.getByRole('button', { name: 'Play First Train' }))
    await waitFor(() => {
      expect(screen.getAllByRole('img', { name: 'First Train cover art' }).length).toBeGreaterThanOrEqual(2)
    })
    expect(getSongCover).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-1',
      expect.any(AbortSignal),
    )
  })

  it('reveals the password only when the eye button is pressed', async () => {
    render(<App />)

    const password = screen.getByLabelText('Password') as HTMLInputElement
    expect(password.type).toBe('password')

    fireEvent.click(screen.getByRole('button', { name: 'Show password' }))
    expect(password.type).toBe('text')

    fireEvent.click(screen.getByRole('button', { name: 'Hide password' }))
    expect(password.type).toBe('password')
  })

  it('registers a local account and loads the library', async () => {
    vi.mocked(registerAccount).mockResolvedValue(authTokens)
    vi.mocked(getSongs).mockResolvedValue([])
    render(<App />)

    fireEvent.click(screen.getByRole('tab', { name: 'Create account' }))
    fireEvent.change(screen.getByLabelText('Username'), { target: { value: 'new-user' } })
    fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'new@example.com' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'a-secure-password' } })
    fireEvent.click(screen.getByRole('button', { name: 'Create account' }))

    fireEvent.click(await screen.findByRole('button', { name: /^Library/ }))
    expect(await screen.findByText('Your library is empty')).toBeTruthy()
    expect(registerAccount).toHaveBeenCalledWith('new-user', 'new@example.com', 'a-secure-password', '')
  })

  it('lists saved servers and switches between them', async () => {
    rememberServer('http://studio.local:5080')
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Servers' }))
    fireEvent.click(await screen.findByRole('button', { name: 'http://studio.local:5080' }))
    await waitFor(() => expect(getServerUrl()).toBe('http://studio.local:5080'))

    fireEvent.click(await screen.findByRole('button', { name: 'Servers' }))
    await waitFor(() => {
      const active = screen.getByRole('button', { name: 'http://studio.local:5080' })
      expect(active.closest('li')?.className).toContain('server-picker__item--active')
    })
  })

  it('asks for a server first when none are saved', async () => {
    setServerUrl('http://studio.local:5080')
    forgetServer('http://studio.local:5080')
    vi.stubGlobal('fetch', vi.fn(async () => new Response(
      JSON.stringify({ status: 'ok', database: 'ok' }),
      { status: 200, headers: { 'Content-Type': 'application/json' } },
    )))
    render(<App />)

    expect(screen.queryByRole('tab', { name: 'Sign in' })).toBeNull()
    fireEvent.change(screen.getByLabelText('Server address'), {
      target: { value: 'http://studio.local:5080' },
    })
    fireEvent.change(screen.getByLabelText('Server name (optional)'), {
      target: { value: 'Home server' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Use server' }))

    expect(await screen.findByRole('tab', { name: 'Sign in' })).toBeTruthy()
    expect(getSavedServers()).toContain('http://studio.local:5080')
    fireEvent.click(screen.getByRole('button', { name: 'Servers' }))
    expect(await screen.findByText('Home server')).toBeTruthy()
  })

  it('rejects a server address that does not answer as Jesty', async () => {
    setServerUrl('http://studio.local:5080')
    forgetServer('http://studio.local:5080')
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Failed to fetch') }))
    render(<App />)

    fireEvent.change(screen.getByLabelText('Server address'), {
      target: { value: 'http://aaa' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Use server' }))

    expect(await screen.findByText(/Could not reach a Jesty server/)).toBeTruthy()
    expect(getSavedServers()).not.toContain('http://aaa')
    expect(screen.queryByRole('tab', { name: 'Sign in' })).toBeNull()
  })

  it('renames a saved server from the menu', async () => {
    rememberServer('http://studio.local:5080')
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Servers' }))
    fireEvent.click(screen.getByRole('button', { name: 'Rename http://studio.local:5080' }))
    fireEvent.change(screen.getByLabelText('Name for http://studio.local:5080'), {
      target: { value: 'Studio x y' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Studio x y')).toBeTruthy()
  })

  it('deletes the account after confirmation from the profile page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    vi.mocked(deleteAccount).mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Delete account' }))
    expect(deleteAccount).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Confirm delete account' }))

    await waitFor(() => expect(deleteAccount).toHaveBeenCalledWith('access-token'))
    expect(await screen.findByRole('tab', { name: 'Sign in' })).toBeTruthy()
  })

  it('publishes the track to the Media Session API for the OS now playing widget', async () => {
    const mediaSession = {
      metadata: null as unknown,
      playbackState: 'none',
      setActionHandler: vi.fn(),
      setPositionState: vi.fn(),
    }
    const metadata: Array<{ title?: string; artist?: string; album?: string; artwork?: Array<{ src: string }> }> = []
    class FakeMediaMetadata {
      title?: string
      artist?: string
      album?: string
      artwork?: Array<{ src: string }>

      constructor(init: { title?: string; artist?: string; album?: string; artwork?: Array<{ src: string }> }) {
        Object.assign(this, init)
        metadata.push(init)
      }
    }
    Object.defineProperty(navigator, 'mediaSession', { configurable: true, value: mediaSession })
    vi.stubGlobal('MediaMetadata', FakeMediaMetadata)

    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaybackTicket).mockResolvedValue({
      streamUrl: '/api/songs/song-1/stream',
      expiresAt: '2099-12-02T15:00:00Z',
      ticket: 'ticket-123',
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()

    try {
      render(<App />)
      openLibrary()
      fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))

      await waitFor(() => {
        expect(metadata[metadata.length - 1]?.title).toBe('First Train')
      })
      expect(metadata[metadata.length - 1]?.artist).toBe('City Lights')
      expect(metadata[metadata.length - 1]?.artwork?.[0]?.src)
        .toContain('/api/songs/song-1/artwork?ticket=ticket-123')
      expect(mediaSession.setActionHandler).toHaveBeenCalledWith('nexttrack', expect.any(Function))
      expect(mediaSession.setActionHandler).toHaveBeenCalledWith('previoustrack', expect.any(Function))
    } finally {
      Reflect.deleteProperty(navigator, 'mediaSession')
      vi.unstubAllGlobals()
    }
  })

  it('shows who is listening on the server', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getActivity).mockResolvedValue([
      {
        userId: 'user-2',
        username: 'ana',
        role: 'user',
        songId: 'song-1',
        songTitle: 'First Train',
        songArtist: 'Someone',
        hasAvatar: false,
        isOnline: true,
      },
    ])
    render(<App />)
    openLibrary()

    expect(await screen.findByText('ana')).toBeTruthy()
    expect(screen.getByText('First Train · Someone')).toBeTruthy()
  })

  it('opens a chat with a friend from the friends bar and shows offline accounts', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getActivity).mockResolvedValue([
      {
        userId: 'user-2',
        username: 'ana',
        role: 'user',
        songId: 'song-1',
        songTitle: 'First Train',
        songArtist: 'Someone',
        hasAvatar: false,
        isOnline: true,
      },
      {
        userId: 'user-3',
        username: 'ion',
        role: 'user',
        songId: null,
        songTitle: null,
        songArtist: null,
        hasAvatar: false,
        isOnline: false,
      },
    ])
    vi.mocked(getMessageThreads).mockResolvedValue([{
      person: { userId: 'user-2', username: 'ana', hasAvatar: false, isOnline: true },
      lastMessage: null,
      unreadCount: 2,
      updatedAt: '2026-12-12T10:00:00Z',
    }])
    render(<App />)
    openLibrary()

    expect(await screen.findByText('Offline')).toBeTruthy()
    // Ana has unread messages, so her row carries a red dot.
    expect(await screen.findByLabelText('Unread messages')).toBeTruthy()
    fireEvent.click(await screen.findByRole('button', { name: 'Message ana' }))

    // A quick-chat sheet opens over the current view, focused on that friend.
    const dialog = await screen.findByRole('dialog', { name: 'Chat with ana' })
    expect(within(dialog).getByLabelText('Write a message')).toBeTruthy()
  })

  it('opens another listener profile with their playlists and history', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getActivity).mockResolvedValue([
      {
        userId: 'user-2',
        username: 'ana',
        role: 'user',
        songId: 'song-2',
        songTitle: 'Quiet Orbit',
        songArtist: 'Soft Circuits',
        hasAvatar: false,
        isOnline: true,
      },
    ])
    vi.mocked(getUserProfile).mockResolvedValue({
      userId: 'user-2',
      username: 'ana',
      role: 'user',
      createdAt: '2026-01-05T12:00:00Z',
      lastSeenAt: '2026-12-02T12:00:00Z',
      isOnline: true,
      hasAvatar: false,
      currentSong: songs[1],
      playlistCount: 1,
      likedSongCount: 4,
      playCount: 12,
      playlists: [
        {
          id: 'playlist-2',
          name: 'Ana mix',
          createdAt: '2026-01-05T12:00:00Z',
          updatedAt: '2026-02-01T12:00:00Z',
          songCount: 2,
          hasCover: false,
        },
      ],
      recentPlays: [
        { song: songs[0], playedAt: '2026-12-02T11:55:00Z' },
        { song: songs[1], playedAt: '2026-12-02T11:50:00Z' },
      ],
      favoriteArtists: [{ name: 'City Lights', playCount: 3 }],
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: "View ana's profile" }))
    const dialog = await screen.findByRole('dialog', { name: 'ana' })

    expect(await within(dialog).findByText(/Joined/)).toBeTruthy()
    expect(within(dialog).getByText('Listening to Quiet Orbit · Soft Circuits')).toBeTruthy()
    expect(within(dialog).getByText('Ana mix')).toBeTruthy()
    expect(within(dialog).getByText('City Lights')).toBeTruthy()
    expect(within(dialog).getByText('Liked songs')).toBeTruthy()
    expect(within(dialog).getByText('Recently played')).toBeTruthy()
    await waitFor(() => {
      expect(getUserProfile).toHaveBeenCalledWith(authTokens.accessToken, 'user-2')
    })

    // Tapping a favourite artist opens their page and closes the profile.
    vi.mocked(getArtist).mockResolvedValue({
      name: 'City Lights',
      pictureUrl: null,
      deezerUrl: null,
      fans: null,
      albums: [],
    })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Open City Lights' }))
    await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
  })

  it('saves another listener playlist into the library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getActivity).mockResolvedValue([
      {
        userId: 'user-2',
        username: 'ana',
        role: 'user',
        songId: null,
        songTitle: null,
        songArtist: null,
        hasAvatar: false,
        isOnline: true,
      },
    ])
    vi.mocked(getUserProfile).mockResolvedValue({
      userId: 'user-2',
      username: 'ana',
      role: 'user',
      createdAt: '2026-01-05T12:00:00Z',
      lastSeenAt: '2026-12-02T12:00:00Z',
      isOnline: true,
      hasAvatar: false,
      currentSong: null,
      playlistCount: 1,
      likedSongCount: 0,
      playCount: 0,
      playlists: [
        {
          id: 'playlist-2',
          name: 'Ana mix',
          createdAt: '2026-01-05T12:00:00Z',
          updatedAt: '2026-02-01T12:00:00Z',
          songCount: 2,
          hasCover: false,
        },
      ],
      recentPlays: [],
      favoriteArtists: [],
    })
    vi.mocked(getUserPlaylist).mockResolvedValue({
      id: 'playlist-2',
      name: 'Ana mix',
      createdAt: '2026-01-05T12:00:00Z',
      updatedAt: '2026-02-01T12:00:00Z',
      songCount: 2,
      hasCover: false,
      songs,
    })
    vi.mocked(copyUserPlaylist).mockResolvedValue({
      id: 'playlist-3',
      name: 'Ana mix',
      createdAt: '2026-12-03T12:00:00Z',
      updatedAt: '2026-12-03T12:00:00Z',
      songCount: 2,
      hasCover: false,
      ownerUserId: authTokens.userId,
      ownerUsername: authTokens.username,
      isOwner: true,
      isShared: false,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: "View ana's profile" }))
    const dialog = await screen.findByRole('dialog', { name: 'ana' })
    fireEvent.click(within(dialog).getByText('Ana mix'))

    fireEvent.click(await screen.findByRole('button', { name: /Save to my library/i }))

    await waitFor(() => expect(copyUserPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'user-2',
      'playlist-2',
    ))
    expect(await screen.findByText(/Saved .*Ana mix.* to your library/)).toBeTruthy()
  })

  it('hides the listening panel when toggled off', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getActivity).mockResolvedValue([
      {
        userId: 'user-2',
        username: 'ana',
        role: 'user',
        songId: null,
        songTitle: null,
        songArtist: null,
        hasAvatar: false,
        isOnline: true,
      },
    ])
    render(<App />)
    openLibrary()

    expect(await screen.findByText('ana')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Hide friends' }))

    expect(document.querySelector('.app-layout--no-activity')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Show friends' })).toBeTruthy()
  })

  it('asks for an invite code when the server requires one', async () => {
    vi.mocked(getRegistrationStatus).mockResolvedValue({
      registrationOpen: true,
      requiresInvite: true,
    })
    vi.mocked(registerAccount).mockResolvedValue(authTokens)
    vi.mocked(getSongs).mockResolvedValue([])
    render(<App />)

    fireEvent.click(screen.getByRole('tab', { name: 'Create account' }))
    fireEvent.change(screen.getByLabelText('Username'), { target: { value: 'new-user' } })
    fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'new@example.com' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'a-secure-password' } })
    fireEvent.change(await screen.findByLabelText('Invite code'), {
      target: { value: 'ABCD2345WXYZ' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Create account' }))

    await waitFor(() => {
      expect(registerAccount).toHaveBeenCalledWith(
        'new-user',
        'new@example.com',
        'a-secure-password',
        'ABCD2345WXYZ',
      )
    })
  })

  it('checks for new local songs before reloading the library from Refresh', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(scanSongsIfNeeded).mockResolvedValue({
      discoveredCount: 2,
      addedCount: 0,
      updatedCount: 0,
      removedCount: 0,
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))

    await waitFor(() => {
      expect(scanSongsIfNeeded).toHaveBeenCalledTimes(2)
      expect(getSongs).toHaveBeenCalledTimes(2)
    })
    const scanCallOrder = vi.mocked(scanSongsIfNeeded).mock.invocationCallOrder
    const getSongsCallOrder = vi.mocked(getSongs).mock.invocationCallOrder
    expect(scanCallOrder[0]).toBeLessThan(getSongsCallOrder[0] ?? Infinity)
    expect(scanCallOrder[1]).toBeLessThan(getSongsCallOrder[1] ?? Infinity)
  })

  it('reloads the library on resume only when libraryVersion changed', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v1',
      searchMode: 'full',
      threshold: 20000,
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    await waitFor(() => expect(getSongs).toHaveBeenCalledTimes(1))

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' })
    document.dispatchEvent(new Event('visibilitychange'))
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' })
    document.dispatchEvent(new Event('visibilitychange'))
    await waitFor(() => expect(getLibraryMeta).toHaveBeenCalledTimes(2))
    expect(getSongs).toHaveBeenCalledTimes(1)

    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v2',
      searchMode: 'full',
      threshold: 20000,
    })
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' })
    document.dispatchEvent(new Event('visibilitychange'))
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' })
    document.dispatchEvent(new Event('visibilitychange'))
    await waitFor(() => expect(getSongs).toHaveBeenCalledTimes(2))
  })

  it('imports local audio files dropped into the library dialog', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    const importedSong = {
    ...songs[0],
    id: 'song-imported',
    title: 'Local test track',
    filePath: '/music/Local test track.mp3',
    format: 'mp3',
    }
    vi.mocked(getSongs)
    .mockResolvedValueOnce(songs)
    .mockResolvedValueOnce([...songs, importedSong])
    vi.mocked(importSongs).mockResolvedValue({
    discoveredCount: 3,
    addedCount: 1,
    updatedCount: 2,
    removedCount: 0,
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Add new songs' }))
    const dialog = screen.getByRole('dialog', { name: 'Add new songs' })
    const audioFile = new File(['audio bytes'], 'Local test track.mp3', { type: 'audio/mpeg' })
    fireEvent.drop(screen.getByRole('region', { name: 'Drop audio files here' }), {
    dataTransfer: { files: [audioFile] },
    })

    expect(within(dialog).getByText('Local test track.mp3')).toBeTruthy()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Add song' }))

    await waitFor(() => {
    expect(importSongs).toHaveBeenCalledWith(authTokens.accessToken, [audioFile])
    expect(screen.getByText('Local test track')).toBeTruthy()
    })
    expect(screen.queryByRole('dialog', { name: 'Add new songs' })).toBeNull()
  })

  it('accepts several audio files dropped at once and imports them together', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(importSongs).mockResolvedValue({
      discoveredCount: 2,
      addedCount: 2,
      updatedCount: 0,
      removedCount: 0,
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Add new songs' }))
    const dialog = screen.getByRole('dialog', { name: 'Add new songs' })
    const dropzone = within(dialog).getByRole('region', { name: 'Drop audio files here' })
    const firstFile = new File(['first'], 'first.mp3', { type: 'audio/mpeg' })
    const secondFile = new File(['second'], 'second.mp3', { type: 'audio/mpeg' })

    fireEvent.drop(dropzone, { dataTransfer: { files: [firstFile, secondFile] } })
    expect(within(dialog).getByRole('list', { name: 'Selected audio files' })).toBeTruthy()
    expect(within(dialog).getByText('first.mp3')).toBeTruthy()
    expect(within(dialog).getByText('second.mp3')).toBeTruthy()

    // Dropping the same file again must not add a duplicate row.
    fireEvent.drop(dropzone, { dataTransfer: { files: [firstFile] } })
    expect(within(dialog).getAllByText('first.mp3')).toHaveLength(1)

    fireEvent.click(within(dialog).getByRole('button', { name: 'Add 2 songs' }))
    await waitFor(() => {
      expect(importSongs).toHaveBeenCalledWith(authTokens.accessToken, [firstFile, secondFile])
    })
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Add new songs' })).toBeNull())
  })

  it('lets a selected file be removed before importing', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Add new songs' }))
    const dialog = screen.getByRole('dialog', { name: 'Add new songs' })
    const dropzone = within(dialog).getByRole('region', { name: 'Drop audio files here' })
    const firstFile = new File(['first'], 'first.mp3', { type: 'audio/mpeg' })
    const secondFile = new File(['second'], 'second.mp3', { type: 'audio/mpeg' })

    fireEvent.drop(dropzone, { dataTransfer: { files: [firstFile, secondFile] } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Remove second.mp3' }))
    expect(within(dialog).queryByText('second.mp3')).toBeNull()
    expect(within(dialog).getByRole('button', { name: 'Add song' })).toBeTruthy()
  })

  it('disables the add action when no local file is selected and closes from the header', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Add new songs' }))
    const dialog = screen.getByRole('dialog', { name: 'Add new songs' })
    expect(within(dialog).getByRole('button', { name: 'Add songs' }).hasAttribute('disabled')).toBe(true)

    expect(within(dialog).queryByRole('button', { name: 'Cancel' })).toBeNull()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Close import dialog' }))
    expect(screen.queryByRole('dialog', { name: 'Add new songs' })).toBeNull()
  })

  it('sorts library songs by title, album, and added date in both directions', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([
      { ...songs[0], indexedAt: '2026-12-01T12:00:00Z' },
      { ...songs[1], indexedAt: '2026-12-03T12:00:00Z' },
    ])
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    const titles = () => Array.from(document.querySelectorAll('.song-row .song-info__text > strong'))
      .map((title) => title.textContent)
    expect(titles()).toEqual(['First Train', 'Quiet Orbit'])

    fireEvent.click(screen.getByRole('button', { name: 'Sort by song title (ascending)' }))
    expect(titles()).toEqual(['Quiet Orbit', 'First Train'])

    fireEvent.click(screen.getByRole('button', { name: 'Sort by album' }))
    expect(titles()).toEqual(['Quiet Orbit', 'First Train'])
    fireEvent.click(screen.getByRole('button', { name: 'Sort by album (ascending)' }))
    expect(titles()).toEqual(['First Train', 'Quiet Orbit'])

    fireEvent.click(screen.getByRole('button', { name: 'Sort by added date' }))
    expect(titles()).toEqual(['First Train', 'Quiet Orbit'])
    fireEvent.click(screen.getByRole('button', { name: 'Sort by added date (ascending)' }))
    expect(titles()).toEqual(['Quiet Orbit', 'First Train'])
  })

  it('requires confirmation before permanently deleting a song', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(deleteSong).mockResolvedValue()
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Delete First Train from library' }))
    const confirmation = screen.getByRole('dialog', { name: 'Delete this song?' })
    expect(within(confirmation).getByText(/This cannot be undone/)).toBeTruthy()
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Cancel' }))
    expect(deleteSong).not.toHaveBeenCalled()
    expect(screen.getByText('First Train')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Delete First Train from library' }))
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Delete this song?' }))
      .getByRole('button', { name: 'Delete song' }))

    await waitFor(() => {
      expect(deleteSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
      expect(screen.queryByText('First Train')).toBeNull()
    })
  })

  it('offers the server update card to admins on the profile page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('tab', { name: 'Server' }))

    expect(await screen.findByRole('heading', { name: 'Server update' })).toBeTruthy()
    expect(await screen.findByText('Updates are not configured in this test')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Check for updates' }).hasAttribute('disabled')).toBe(true)
  })

  it('disables the server update while a listening party has listeners and re-enables it when it ends', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    let partyRunning = true
    vi.mocked(getServerUpdateState).mockImplementation(async () => ({
      supported: true,
      available: true,
      currentRevision: 'aaa111',
      latestRevision: 'bbb222',
      updateRunning: false,
      partyRunning,
    }))
    vi.mocked(getServerUpdate).mockResolvedValue({
      supported: true,
      available: true,
      currentRevision: 'aaa111',
      latestRevision: 'bbb222',
      branch: 'main',
      reason: null,
      checkedAt: '2026-12-06T12:00:00Z',
      updateRunning: false,
      partyRunning: true,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('tab', { name: 'Server' }))

    expect(await screen.findByText('A listening party is running. Wait for it to end.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Update to bbb222' }).hasAttribute('disabled')).toBe(true)

    partyRunning = false
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Update to bbb222' }).hasAttribute('disabled')).toBe(false)
    }, { timeout: 5_000 })
  })

  it('lets the admin retry after a failed server update check', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    vi.mocked(getServerUpdate)
      .mockRejectedValueOnce(new Error('Network down'))
      .mockResolvedValueOnce({
        supported: true,
        available: true,
        currentRevision: 'aaa111',
        latestRevision: 'bbb222',
        branch: 'main',
        reason: null,
        checkedAt: '2026-12-06T12:00:00Z',
        updateRunning: false,
        partyRunning: false,
      })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('tab', { name: 'Server' }))

    expect(await screen.findByText('Network down')).toBeTruthy()
    const retry = screen.getByRole('button', { name: 'Check for updates' })
    expect(retry.hasAttribute('disabled')).toBe(false)
    fireEvent.click(retry)
    expect(await screen.findByRole('button', { name: 'Update to bbb222' })).toBeTruthy()
  })

  it('watches the server until it comes back after an update', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    const available = {
      supported: true,
      available: true,
      currentRevision: 'aaa111',
      latestRevision: 'bbb222',
      branch: 'main',
      reason: null,
      checkedAt: '2026-12-06T12:00:00Z',
      updateRunning: false,
      partyRunning: false,
    }
    vi.mocked(getServerUpdate).mockResolvedValue(available)
    vi.mocked(getServerUpdateState).mockResolvedValue({
      supported: true,
      available: false,
      currentRevision: 'bbb222',
      latestRevision: 'bbb222',
      updateRunning: false,
      partyRunning: false,
    })
    vi.mocked(startServerUpdate).mockResolvedValue({ message: 'Jesty is updating and will restart.' })

    render(<App />)
    openLibrary()
    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('tab', { name: 'Server' }))

    const updateButton = await screen.findByRole('button', { name: 'Update to bbb222' })
    fireEvent.click(updateButton)
    expect(await screen.findByRole('button', { name: 'Updating…' })).toBeTruthy()

    expect(await screen.findByText('Server updated to bbb222.', undefined, { timeout: 6_000 })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Check for updates' })).toBeTruthy()
  })

  it('lists the account devices and moves playback to one', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const thisClientId = getClientId()
    vi.mocked(getDevices).mockResolvedValue({
      devices: [
        {
          clientId: thisClientId,
          name: 'Jesty for Windows',
          songId: null,
          songTitle: null,
          songArtist: null,
          radioName: null,
          isPlaying: false,
          lastSeenAt: '2026-12-06T12:00:00Z',
          canTransfer: true,
        },
        {
          clientId: 'phone-1',
          name: 'iPhone',
          songId: null,
          songTitle: null,
          songArtist: null,
          radioName: null,
          isPlaying: true,
          lastSeenAt: '2026-12-06T12:00:00Z',
          canTransfer: false,
        },
        {
          clientId: 'mac-1',
          name: 'Jesty for macOS',
          songId: null,
          songTitle: null,
          songArtist: null,
          radioName: null,
          isPlaying: false,
          lastSeenAt: '2026-12-06T12:00:00Z',
          canTransfer: true,
        },
      ],
      activeClientId: 'phone-1',
      shouldPause: false,
      command: null,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Playback devices' }))
    const menu = await screen.findByRole('menu', { name: 'Playback devices' })
    expect(within(menu).getByText('Jesty for Windows · This device')).toBeTruthy()
    expect(within(menu).getByText('Jesty for macOS')).toBeTruthy()
    // A device from an older app version cannot receive playback yet.
    expect((within(menu).getByRole('menuitem', { name: /iPhone/ }) as HTMLButtonElement).disabled).toBe(true)

    fireEvent.click(within(menu).getByRole('menuitem', { name: /Jesty for macOS/ }))
    await waitFor(() => expect(transferPlayback).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ targetClientId: 'mac-1' }),
    ))
    expect(screen.queryByRole('menu', { name: 'Playback devices' })).toBeNull()
  })

  it('greets the listener by name on Home', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)

    const greeting = await screen.findByText(/Good (morning|afternoon|evening)/)
    const block = greeting.closest('.home-greeting')
    expect(block?.textContent).toContain(authTokens.username)
  })

  it('starts the genre lookup from the library tools card', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    const runningGenres = {
      running: true,
      processed: 0,
      total: 3,
      tagged: 0,
      message: null,
      startedAt: '2026-12-06T12:00:00Z',
      finishedAt: null,
    }
    const doneGenres = {
      ...runningGenres,
      running: false,
      processed: 3,
      tagged: 2,
      message: 'Fixed 2 album names. Added 2 album covers.',
      finishedAt: '2026-12-06T12:05:00Z',
      matches: [{
        songId: 'song-1',
        title: 'First Train',
        artist: 'City Lights',
        album: 'Weekend Synth',
        genre: 'Rock',
        cover: true,
        moved: true,
        previousTitle: 'City Lights - "First Train"',
      }],
    }
    let genresStatus: typeof runningGenres | typeof doneGenres | null = null
    vi.mocked(getGenreLookup).mockImplementation(async () => genresStatus)
    vi.mocked(startGenreLookup).mockImplementation(async () => {
      genresStatus = runningGenres
      return runningGenres
    })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    fireEvent.click(await screen.findByRole('tab', { name: 'Library' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Update library' }))

    await waitFor(() => expect(startGenreLookup).toHaveBeenCalledWith('access-token'))
    expect(await screen.findByText('Looking up genres 0 / 3…')).toBeTruthy()

    // The shell follows the job so the end is visible from any page.
    fireEvent.click(await screen.findByRole('button', { name: /^Background activity/ }))
    expect(await screen.findByText('Updating library metadata')).toBeTruthy()
    genresStatus = doneGenres
    expect(await screen.findByText('Library metadata updated', undefined, { timeout: 4000 })).toBeTruthy()
    const detail = document.querySelector('.job-banner--done .job-banner__detail')
    expect(detail?.textContent).toBe('Fixed 2 album names. Added 2 album covers.')

    fireEvent.click(screen.getByRole('button', { name: 'See what was found' }))
    const dialog = await screen.findByRole('dialog', { name: 'What the lookup found' })
    expect(dialog.textContent).toContain('First Train')
    expect(dialog.textContent).toContain('Weekend Synth')
    expect(dialog.textContent).toContain('Rock')
    expect(dialog.textContent).toContain('Cover')
    expect(dialog.textContent).toContain('Moved')
    expect(dialog.textContent).toContain('City Lights - "First Train"')
  })

  it('rebuilds the Home shelf after a library refresh runs a scan', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({ recommended: [], recentlyPlayed: [] })
    render(<App />)
    openLibrary()

    const before = vi.mocked(getHome).mock.calls.length
    // The toolbar refresh rescans the folder when the file count changed; the
    // recommendation shelf must be rebuilt from the new library afterwards.
    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    await waitFor(() => expect(scanSongsIfNeeded).toHaveBeenCalledWith('access-token'))

    fireEvent.click(screen.getByRole('button', { name: /^Home/ }))
    await waitFor(() => expect(vi.mocked(getHome).mock.calls.length).toBeGreaterThan(before))
  })

  it('keeps a running analysis in the activity bar when the metadata status fails', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'david@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    vi.mocked(getGenreLookup).mockRejectedValue(new ApiError('The metadata status is unavailable.', 500))
    vi.mocked(getAudioAnalysis).mockResolvedValue({
      running: true,
      processed: 54,
      total: 3722,
      analyzed: 0,
      message: null,
      startedAt: '2026-12-06T12:00:00Z',
      finishedAt: null,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))

    // One status endpoint failing must not hide the other job.
    expect(await screen.findByText('Analyzing 1%')).toBeTruthy()
  })

  it('updates account email and password from the profile page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getAccountProfile).mockResolvedValue({
      userId: 'user-id',
      username: 'david',
      email: 'old@example.com',
      role: 'admin',
      hasAvatar: false,
    })
    vi.mocked(updateAccountEmail).mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    expect(await screen.findByRole('heading', { name: 'Profile' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: /Library/ }))
    fireEvent.click(screen.getByRole('button', { name: "Open david's profile" }))
    const emailInput = await screen.findByLabelText('Email')
    expect((emailInput as HTMLInputElement).value).toBe('old@example.com')
    fireEvent.change(emailInput, { target: { value: 'new@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save email' }))

    expect(await screen.findByText('Email address updated.')).toBeTruthy()
    expect(updateAccountEmail).toHaveBeenCalledWith('access-token', 'new@example.com')

    fireEvent.change(screen.getByLabelText('Current password'), {
      target: { value: 'a-secure-password' },
    })
    fireEvent.change(screen.getByLabelText('New password'), {
      target: { value: 'another-secure-password' },
    })
    fireEvent.change(screen.getByLabelText('Confirm new password'), {
      target: { value: 'does-not-match' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Update password' }))

    expect(await screen.findByText('The new passwords do not match.')).toBeTruthy()
    expect(changeAccountPassword).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText('Confirm new password'), {
      target: { value: 'another-secure-password' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Update password' }))

    expect(await screen.findByText('Password updated. Your other sessions have been signed out.')).toBeTruthy()
    expect(changeAccountPassword).toHaveBeenCalledWith(
      'access-token',
      'a-secure-password',
      'another-secure-password',
    )
    expect(localStorage.getItem('jesty-session')).toContain('new-refresh-token')
  })

  it('refreshes an expired access token before loading songs', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs)
      .mockRejectedValueOnce(new ApiError('Unauthorized', 401))
      .mockResolvedValueOnce(songs)
    vi.mocked(refreshTokens).mockResolvedValue(refreshedTokens)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(refreshTokens).toHaveBeenCalledWith(authTokens.refreshToken)
    expect(localStorage.getItem('jesty-session')).toContain('new-refresh-token')
  })

  it('accepts a rotated token when two requests refresh at the same time', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    let releaseRefresh: (tokens: AuthTokens) => void = () => undefined
    vi.mocked(refreshTokens).mockReturnValue(
      new Promise<AuthTokens>((resolve) => { releaseRefresh = resolve }),
    )
    vi.mocked(likeSong)
      .mockRejectedValueOnce(new ApiError('Unauthorized', 401))
      .mockRejectedValueOnce(new ApiError('Unauthorized', 401))
      .mockResolvedValue(undefined)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Like First Train' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Like Quiet Orbit' }))

    // Both requests saw the expired token and share one refresh. Once it resolves,
    // the second caller must reuse the rotated pair instead of calling it a sign-out.
    await waitFor(() => expect(refreshTokens).toHaveBeenCalled())
    releaseRefresh(refreshedTokens)

    await waitFor(() => expect(likeSong).toHaveBeenCalledWith('new-access-token', 'song-2'))
    expect(likeSong).toHaveBeenCalledWith('new-access-token', 'song-1')
    expect(screen.queryByText('Signed out.')).toBeNull()
    expect(localStorage.getItem('jesty-session')).toContain('new-refresh-token')
  })

  it('loads more duplicate titles and keeps every row searchable', async () => {
    const duplicates = Array.from({ length: 100 }, (_, index): Song => ({
      ...songs[0],
      id: `duplicate-${index + 1}`,
      title: 'Same Title',
      artist: 'Same Artist',
      album: `Album ${index + 1}`,
      filePath: `/music/Folder ${index + 1}/same-title.wav`,
    }))
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(duplicates)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('Showing 1–30 of 100 songs')).toBeTruthy()
    expect(screen.getAllByText('Same Title')).toHaveLength(30)
    expect(screen.getAllByRole('article')).toHaveLength(30)
    expect(screen.getAllByRole('article')[0].textContent).toContain('Folder 1')

    fireEvent.click(screen.getByRole('button', { name: 'Load more songs' }))
    expect(await screen.findByText('Showing 1–60 of 100 songs')).toBeTruthy()
    expect(screen.getAllByRole('article')).toHaveLength(60)

    fireEvent.change(screen.getByRole('searchbox', { name: 'Search your library and accounts' }), {
      target: { value: 'Folder 100' },
    })
    expect(await screen.findByText('Showing 1–1 of 1 songs')).toBeTruthy()
    expect(screen.getByText('Same Title')).toBeTruthy()
  })

  it('appends the next chunk when the footer sentinel scrolls into view', async () => {
    type ObserverCallback = (entries: { isIntersecting: boolean }[]) => void
    const observers: { callback: ObserverCallback; observed: Element[] }[] = []
    vi.stubGlobal('IntersectionObserver', class {
      callback: ObserverCallback
      observed: Element[] = []
      constructor(callback: ObserverCallback) {
        this.callback = callback
        observers.push(this)
      }
      observe(target: Element) {
        this.observed.push(target)
      }
      unobserve(target: Element) {
        this.observed = this.observed.filter((item) => item !== target)
      }
      disconnect() {
        this.observed = []
      }
    })
    const manySongs = Array.from({ length: 45 }, (_, index): Song => ({
      ...songs[0],
      id: `infinite-${index + 1}`,
      title: `Infinite ${index + 1}`,
      filePath: `/music/Infinite/${index + 1}.wav`,
    }))
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(manySongs)

    try {
      render(<App />)
      openLibrary()

      expect(await screen.findByText('Showing 1–30 of 45 songs')).toBeTruthy()
      expect(screen.getAllByRole('article')).toHaveLength(30)

      const loadMoreButton = screen.getByRole('button', { name: 'Load more songs' })
      let sentinelObserver: { callback: ObserverCallback; observed: Element[] } | undefined
      await waitFor(() => {
        sentinelObserver = observers.find((observer) => observer.observed.includes(loadMoreButton))
        expect(sentinelObserver).toBeDefined()
      })

      act(() => sentinelObserver?.callback([{ isIntersecting: true }]))
      expect(await screen.findByText('Showing 1–45 of 45 songs')).toBeTruthy()
      expect(screen.getAllByRole('article')).toHaveLength(45)
    } finally {
      vi.unstubAllGlobals()
    }
  })

  it('finds accounts from the search bar and opens their profile', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(searchLibrary).mockResolvedValue({
      ...emptySearchResponse('mar'),
      accounts: [
        {
          userId: 'friend-id',
          username: 'mara',
          role: 'user',
          hasAvatar: false,
          isOnline: true,
        },
      ],
    })
    vi.mocked(getUserProfile).mockResolvedValue({
      userId: 'friend-id',
      username: 'mara',
      role: 'user',
      createdAt: '2026-01-01T00:00:00Z',
      lastSeenAt: '2026-12-01T00:00:00Z',
      isOnline: true,
      hasAvatar: false,
      currentSong: null,
      playlistCount: 0,
      likedSongCount: 0,
      playCount: 0,
      playlists: [],
      recentPlays: [],
      favoriteArtists: [],
    })
    render(<App />)
    openLibrary()

    fireEvent.change(screen.getByRole('searchbox', { name: 'Search your library and accounts' }), {
      target: { value: 'mar' },
    })

    const account = await screen.findByRole('option', { name: /mara/ })
    fireEvent.click(account)

    expect(searchLibrary).toHaveBeenCalledWith('access-token', 'mar', {
      limit: 50,
      signal: expect.any(AbortSignal),
    })
    await waitFor(() => {
      expect(getUserProfile).toHaveBeenCalledWith('access-token', 'friend-id')
    })
  })

  it('narrows search results locally and reuses cached responses', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(searchLibrary).mockResolvedValue({
      ...emptySearchResponse('City'),
      accounts: [
        {
          userId: 'user-city',
          username: 'City Lights',
          role: 'user',
          hasAvatar: false,
          isOnline: true,
        },
      ],
      artists: [
        {
          name: 'City Lights',
          songCount: 4,
          coverSongId: songs[0].id,
          pictureUrl: null,
          popularity: 0,
        },
      ],
    })
    render(<App />)
    openLibrary()

    const search = screen.getByRole('searchbox', { name: 'Search your library and accounts' })
    fireEvent.change(search, { target: { value: 'City' } })
    expect(await screen.findAllByRole('option')).toHaveLength(2)
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(1))

    // The longer query shows narrowed matches right away and keeps them while
    // the next request is in flight.
    vi.mocked(searchLibrary).mockReturnValue(new Promise(() => {}))
    fireEvent.change(search, { target: { value: 'City L' } })
    expect(screen.getAllByRole('option')).toHaveLength(2)
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(2))
    expect(screen.getAllByRole('option')).toHaveLength(2)

    // Clearing and retyping the same term is served from the cache.
    fireEvent.click(screen.getByRole('button', { name: 'Clear search' }))
    fireEvent.change(search, { target: { value: 'City' } })
    expect(screen.getAllByRole('option')).toHaveLength(2)
    expect(searchLibrary).toHaveBeenCalledTimes(2)
  })

  it('aborts a search request when a newer query replaces it', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(searchLibrary).mockImplementation(() => new Promise(() => {}))
    render(<App />)
    openLibrary()

    const search = screen.getByRole('searchbox', { name: 'Search your library and accounts' })
    fireEvent.change(search, { target: { value: 'ci' } })
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(1))
    const firstSignal = vi.mocked(searchLibrary).mock.calls[0]?.[2]?.signal
    expect(firstSignal?.aborted).toBe(false)

    fireEvent.change(search, { target: { value: 'cit' } })
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(2))
    expect(firstSignal?.aborted).toBe(true)
  })

  it('hosts a listening party from the topbar', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const party: PartyState = {
      id: 'party-1',
      code: 'ABC123',
      hostUserId: authTokens.userId,
      hostUsername: authTokens.username,
      hostClientId: getPartyClientId(),
      members: [{
        userId: authTokens.userId,
        username: authTokens.username,
        isHost: true,
        hasAvatar: false,
        joinedAt: '2026-12-01T12:00:00Z',
      }],
      songId: null,
      queue: [],
      queueIndex: 0,
      queueName: null,
      positionSeconds: 0,
      isPlaying: false,
      requests: [],
      updatedAt: '2026-12-01T12:00:00Z',
    }
    vi.mocked(createParty).mockResolvedValue(party)
    vi.mocked(getParty).mockResolvedValue(party)
    vi.mocked(updatePartyPlayback).mockResolvedValue(party)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Host or join a listening party' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Start a party' }))

    await waitFor(() => expect(createParty).toHaveBeenCalled())
    expect(await screen.findByText('ABC123')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'End party' })).toBeTruthy()
  })

  it('joins a listening party with a code', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const party: PartyState = {
      id: 'party-2',
      code: 'XYZ789',
      hostUserId: 'friend-id',
      hostUsername: 'ana',
      hostClientId: 'another-tab',
      members: [
        {
          userId: 'friend-id',
          username: 'ana',
          isHost: true,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:00:00Z',
        },
        {
          userId: authTokens.userId,
          username: authTokens.username,
          isHost: false,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:01:00Z',
        },
      ],
      songId: null,
      queue: [],
      queueIndex: 0,
      queueName: null,
      positionSeconds: 0,
      isPlaying: false,
      requests: [],
      updatedAt: '2026-12-01T12:00:00Z',
    }
    vi.mocked(joinParty).mockResolvedValue(party)
    vi.mocked(getParty).mockResolvedValue(party)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Host or join a listening party' }))
    fireEvent.change(screen.getByPlaceholderText('ABC123'), { target: { value: 'xyz789' } })
    fireEvent.click(screen.getByRole('button', { name: 'Join party' }))

    await waitFor(() => expect(joinParty).toHaveBeenCalledWith('access-token', 'XYZ789'))
    expect(await screen.findByText('Following ana.')).toBeTruthy()
  })

  it('pauses party audio when leaving a host-only party', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    const party: PartyState = {
      id: 'party-silent',
      code: 'XYZ789',
      hostUserId: 'friend-id',
      hostUsername: 'ana',
      hostClientId: 'another-tab',
      members: [
        {
          userId: 'friend-id',
          username: 'ana',
          isHost: true,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:00:00Z',
        },
        {
          userId: authTokens.userId,
          username: authTokens.username,
          isHost: false,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:01:00Z',
        },
      ],
      songId: songs[0]!.id,
      queue: [songs[0]!.id],
      queueIndex: 0,
      queueName: 'Party',
      positionSeconds: 0,
      isPlaying: true,
      requests: [],
      updatedAt: '2026-12-01T12:00:00Z',
      hostOnlyAudio: true,
    }
    vi.mocked(joinParty).mockResolvedValue(party)
    vi.mocked(getParty).mockResolvedValue(party)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Host or join a listening party' }))
    fireEvent.change(screen.getByPlaceholderText('ABC123'), { target: { value: 'xyz789' } })
    fireEvent.click(screen.getByRole('button', { name: 'Join party' }))
    await waitFor(() => expect(getPlaybackTicket)
      .toHaveBeenCalledWith(authTokens.accessToken, songs[0]!.id))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    pause.mockClear()

    fireEvent.click(screen.getByRole('button', { name: 'Leave party' }))
    await waitFor(() => expect(pause).toHaveBeenCalled())
  })

  it('follows a party guest track fetched by id in a paged library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 3,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    vi.mocked(getSongsPage).mockResolvedValue({
      songs: [songs[0]!],
      total: 3,
      page: 1,
      pageSize: 60,
      hasMore: true,
    })
    vi.mocked(getSong).mockResolvedValue(thirdSong)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const party: PartyState = {
      id: 'party-paged',
      code: 'XYZ789',
      hostUserId: 'friend-id',
      hostUsername: 'ana',
      hostClientId: 'another-tab',
      members: [
        {
          userId: 'friend-id',
          username: 'ana',
          isHost: true,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:00:00Z',
        },
        {
          userId: authTokens.userId,
          username: authTokens.username,
          isHost: false,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:01:00Z',
        },
      ],
      songId: thirdSong.id,
      queue: [thirdSong.id],
      queueIndex: 0,
      queueName: 'Party',
      positionSeconds: 0,
      isPlaying: true,
      requests: [],
      updatedAt: '2026-12-01T12:00:00Z',
    }
    vi.mocked(joinParty).mockResolvedValue(party)
    vi.mocked(getParty).mockResolvedValue(party)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Host or join a listening party' }))
    fireEvent.change(screen.getByPlaceholderText('ABC123'), { target: { value: 'xyz789' } })
    fireEvent.click(screen.getByRole('button', { name: 'Join party' }))

    await waitFor(() => expect(getSong).toHaveBeenCalledWith(authTokens.accessToken, thirdSong.id))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, thirdSong.id))
    expect(await screen.findByRole('button', { name: 'Open now playing: Third Rail' })).toBeTruthy()
  })

  it('moves a queued track as a party guest through the host', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const party: PartyState = {
      id: 'party-2',
      code: 'XYZ789',
      hostUserId: 'friend-id',
      hostUsername: 'ana',
      hostClientId: 'another-tab',
      members: [
        {
          userId: 'friend-id',
          username: 'ana',
          isHost: true,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:00:00Z',
        },
        {
          userId: authTokens.userId,
          username: authTokens.username,
          isHost: false,
          hasAvatar: false,
          joinedAt: '2026-12-01T12:01:00Z',
        },
      ],
      songId: songs[0].id,
      queue: [songs[0].id, songs[1].id],
      queueIndex: 0,
      queueName: 'Party',
      positionSeconds: 0,
      isPlaying: true,
      requests: [],
      updatedAt: '2026-12-01T12:00:00Z',
    }
    vi.mocked(joinParty).mockResolvedValue(party)
    vi.mocked(getParty).mockResolvedValue(party)
    vi.mocked(requestPartyCommand).mockResolvedValue(party)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    fireEvent.click(await screen.findByRole('button', { name: 'Host or join a listening party' }))
    fireEvent.change(screen.getByPlaceholderText('ABC123'), { target: { value: 'xyz789' } })
    fireEvent.click(screen.getByRole('button', { name: 'Join party' }))
    await waitFor(() => expect(joinParty).toHaveBeenCalledWith('access-token', 'XYZ789'))

    fireEvent.click(await screen.findByRole('button', { name: 'Open now playing: First Train' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Move Quiet Orbit up' }))

    // A guest cannot edit the shared queue directly: the host applies the move.
    await waitFor(() => expect(requestPartyCommand).toHaveBeenCalledWith(
      authTokens.accessToken,
      'party-2',
      { action: 'queueMove', songId: songs[1].id, queueIndex: 0 },
    ))
  })

  it('opens an artist sheet from a row and its local albums', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getArtist).mockResolvedValue({
      name: 'City Lights',
      pictureUrl: 'https://cdn-images.dzcdn.net/artist.jpg',
      deezerUrl: 'https://www.deezer.com/artist/1',
      fans: 1200,
      albums: [
        {
          title: 'Weekend Synth',
          coverUrl: 'https://cdn-images.dzcdn.net/album.jpg',
          releaseDate: '2026-01-01',
          recordType: 'album',
          link: null,
        },
        {
          title: 'Far Away EP',
          coverUrl: null,
          releaseDate: '2024-05-01',
          recordType: 'ep',
          link: null,
        },
      ],
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'City Lights' }))

    const dialog = await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
    // The album the library holds is marked; the rest of the discography is shown too.
    expect(await within(dialog).findByText('Far Away EP')).toBeTruthy()
    expect(within(dialog).getByText(/1 here/)).toBeTruthy()
    // The artist's tracks are listed separately from the album shelf.
    expect(within(dialog).getByRole('button', { name: 'Play First Train' })).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Open Weekend Synth' }))

    expect(await screen.findByRole('dialog', { name: 'Weekend Synth' })).toBeTruthy()
  })

  it('shares an album that is not on the server and sends its Deezer page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getArtist).mockResolvedValue({
      name: 'City Lights',
      pictureUrl: null,
      deezerUrl: null,
      fans: 0,
      albums: [
        {
          title: 'Far Away EP',
          coverUrl: 'https://cdn-images.dzcdn.net/far-away.jpg',
          releaseDate: '2024-05-01',
          recordType: 'ep',
          link: 'https://www.deezer.com/album/9',
        },
      ],
    })
    vi.mocked(searchUsers).mockResolvedValue([
      { userId: 'friend-id', username: 'mara', role: 'user', hasAvatar: false, isOnline: true },
    ])
    vi.mocked(sendChatMessage).mockResolvedValue({
      id: 'message-1',
      sender: {
        userId: authTokens.userId,
        username: authTokens.username,
        hasAvatar: false,
        isOnline: true,
      },
      recipient: { userId: 'friend-id', username: 'mara', hasAvatar: false, isOnline: true },
      kind: 'album',
      song: null,
      artist: null,
      album: 'Far Away EP',
      albumArtist: 'City Lights',
      albumCoverUrl: 'https://cdn-images.dzcdn.net/far-away.jpg',
      albumUrl: 'https://www.deezer.com/album/9',
      playlistId: null,
      playlistName: null,
      playlistSongCount: null,
      text: null,
      createdAt: '2026-12-12T10:01:00Z',
      isRead: false,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'City Lights' }))
    const artistDialog = await screen.findByRole('dialog', { name: 'City Lights' })
    fireEvent.click(within(artistDialog).getByRole('button', { name: 'Share Far Away EP' }))

    const share = await screen.findByRole('dialog', { name: 'Send to a friend' })
    fireEvent.change(within(share).getByLabelText('Search friends'), { target: { value: 'mar' } })
    fireEvent.click(await within(share).findByRole('button', { name: /mara/ }))
    fireEvent.click(within(share).getByRole('button', { name: 'Send' }))

    await waitFor(() => expect(sendChatMessage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({
        kind: 'album',
        album: 'Far Away EP',
        albumArtist: 'City Lights',
        albumCoverUrl: 'https://cdn-images.dzcdn.net/far-away.jpg',
        albumUrl: 'https://www.deezer.com/album/9',
        songId: null,
      }),
    ))
  })

  it('keeps a feature credit on the lead artist page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    const duet = {
      ...songs[1],
      id: 'song-duet',
      title: 'Duet',
      artist: 'City Lights feat. Soft Circuits',
      album: 'Weekend Synth',
    }
    vi.mocked(getSongs).mockResolvedValue([...songs, duet])
    render(<App />)
    openLibrary()

    const row = (await screen.findByText('Duet')).closest('article')
    if (!row) throw new Error('Duet row was not rendered')
    // Only the lead is a link; the guest is shown as plain text, so no page is
    // created that holds this one track.
    expect(within(row).getByRole('button', { name: 'City Lights' })).toBeTruthy()
    expect(within(row).queryByRole('button', { name: 'Soft Circuits' })).toBeNull()
    expect(row.textContent).toContain('feat. Soft Circuits')

    fireEvent.click(within(row).getByRole('button', { name: 'City Lights' }))

    const dialog = await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
    // The featured track is still on the lead artist's page, labelled as a feature.
    expect(within(dialog).getByRole('button', { name: 'Play Duet' })).toBeTruthy()
    expect(within(dialog).getByText(/feat\. Soft Circuits/)).toBeTruthy()
  })

  it('opens only the lead artist for a comma-separated credit', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    const collab = {
      ...songs[1],
      id: 'song-collab',
      title: 'Trio',
      artist: 'City Lights, Soft Circuits, Neon Drift',
      album: 'Weekend Synth',
    }
    vi.mocked(getSongs).mockResolvedValue([...songs, collab])
    render(<App />)
    openLibrary()

    const row = (await screen.findByText('Trio')).closest('article')
    if (!row) throw new Error('Trio row was not rendered')
    fireEvent.click(within(row).getByRole('button', {
      name: 'City Lights, Soft Circuits, Neon Drift',
    }))

    // The page belongs to the first act, not to the whole credit string.
    const dialog = await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
    expect(within(dialog).getByRole('button', { name: 'Play Trio' })).toBeTruthy()
  })

  it('does not repeat an album name in the song byline when its folder matches', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([{
      ...songs[0],
      filePath: '/music/Weekend Synth/first-train.wav',
    }])
    render(<App />)
    openLibrary()

    await screen.findByText('First Train')
    const row = screen.getByRole('article')
    expect(row.textContent).toContain('City Lights')
    expect(row.textContent).not.toContain('City Lights · Weekend Synth')
  })

  it('does not name the library root folder in the song byline', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([{
      ...songs[0],
      title: 'Ohms',
      artist: 'Deftones',
      album: 'Ohms',
      filePath: '/music/Ohms.m4a',
      format: 'm4a',
    }])
    render(<App />)
    openLibrary()

    await waitFor(() => {
      const row = screen.getByRole('article')
      expect(row.querySelector('.song-info__text > span')?.textContent).toBe('Deftones')
    })
  })

  it('hides playlist and Unknown Album folders from the song byline', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([
      { ...songs[0], filePath: '/music/Drive/first-train.mp3' },
      { ...songs[1], album: null, filePath: '/music/Unknown Album/quiet-orbit.mp3' },
    ])
    vi.mocked(getPlaylists).mockResolvedValue([{
      id: 'playlist-drive',
      name: 'Drive',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }])
    render(<App />)
    openLibrary()

    await screen.findByText('First Train')
    const rows = screen.getAllByRole('article')
    // The byline is the second line of the first cell; the row also lists the
    // playlists a song can be added to, so search that line only.
    expect(rows[0]?.querySelector('.song-info__text > span')?.textContent).toBe('City Lights')
    expect(rows[1]?.querySelector('.song-info__text > span')?.textContent).toBe('Soft Circuits')
  })

  it('toggles between persisted light and dark themes', () => {
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Switch to light mode' }))

    expect(document.documentElement.dataset.theme).toBe('light')
    expect(localStorage.getItem('jesty-theme')).toBe('light')

    fireEvent.click(screen.getByRole('button', { name: 'Switch to dark mode' }))
    expect(document.documentElement.dataset.theme).toBe('dark')
    expect(localStorage.getItem('jesty-theme')).toBe('dark')
  })

  it('restores the saved volume and keeps the last audible level when muted', () => {
    localStorage.setItem('jesty-volume', '0.35')
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    render(<App />)

    const slider = screen.getByRole('slider', { name: 'Volume' }) as HTMLInputElement
    expect(slider.value).toBe('0.35')

    fireEvent.change(slider, { target: { value: '0' } })
    expect(localStorage.getItem('jesty-volume')).toBe('0.35')
  })

  it('blocks stray text selections but leaves form fields selectable', () => {
    render(<App />)

    const stray = new Event('selectstart', { bubbles: true, cancelable: true })
    document.body.dispatchEvent(stray)
    expect(stray.defaultPrevented).toBe(true)

    const input = document.createElement('input')
    document.body.appendChild(input)
    const field = new Event('selectstart', { bubbles: true, cancelable: true })
    input.dispatchEvent(field)
    expect(field.defaultPrevented).toBe(false)
    input.remove()
  })

  it('searches internet radio and plays a station without saving it', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getRadioCountries).mockResolvedValue([{ code: 'RO', name: 'Romania', stationCount: 12 }])
    vi.mocked(searchRadioStations).mockResolvedValue([{
      id: 'station-1',
      name: 'Rock Test FM',
      streamUrl: 'https://radio.example/stream.mp3',
      favicon: null,
      tags: 'rock',
      country: 'Romania',
      countryCode: 'RO',
      language: 'romanian',
      bitrate: 128,
      codec: 'MP3',
      hls: false,
    }])
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Radio' }))
    expect(await screen.findByText('Rock Test FM')).toBeTruthy()
    fireEvent.click(screen.getByRole('combobox', { name: 'Filter by country' }))
    expect(screen.getByRole('option', { name: 'Romania (12)' })).toBeTruthy()
    fireEvent.keyDown(window, { key: 'Escape' })

    fireEvent.click(screen.getByRole('button', { name: 'Play Rock Test FM' }))

    await waitFor(() => {
      expect(screen.getByLabelText('Audio player').getAttribute('src'))
        .toBe('https://radio.example/stream.mp3')
    })
    expect(play).toHaveBeenCalled()
    expect(screen.getByText('Live radio')).toBeTruthy()
    // Stations are not library songs, so the listening log stays untouched.
    expect(recordPlay).not.toHaveBeenCalled()
  })

  it('remembers the radio filters when you leave and come back', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getRadioCountries).mockResolvedValue([{ code: 'RO', name: 'Romania', stationCount: 12 }])
    vi.mocked(searchRadioStations).mockResolvedValue([])
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Radio' }))
    const search = await screen.findByRole('searchbox', { name: 'Search radio stations' })
    fireEvent.change(search, { target: { value: 'jazz' } })
    fireEvent.click(screen.getByRole('combobox', { name: 'Filter by country' }))
    fireEvent.click(screen.getByRole('option', { name: 'Romania (12)' }))
    fireEvent.click(screen.getByRole('combobox', { name: 'Filter by genre' }))
    fireEvent.click(screen.getByRole('option', { name: 'jazz' }))

    fireEvent.click(screen.getByRole('button', { name: /^Library/ }))
    fireEvent.click(screen.getByRole('button', { name: 'Radio' }))

    const restored = await screen.findByRole('searchbox', { name: 'Search radio stations' })
    expect((restored as HTMLInputElement).value).toBe('jazz')
    expect(screen.getByRole('combobox', { name: 'Filter by country' }).textContent).toContain('Romania')
    expect(screen.getByRole('combobox', { name: 'Filter by genre' }).textContent).toBe('jazz')
  })

  it('filters radio stations with a genre chip', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getRadioCountries).mockResolvedValue([])
    vi.mocked(searchRadioStations).mockResolvedValue([])
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Radio' }))
    const chip = await screen.findByRole('button', { name: 'rock' })
    fireEvent.click(chip)

    await waitFor(() => {
      expect(searchRadioStations).toHaveBeenCalledWith(
        authTokens.accessToken,
        expect.objectContaining({ tag: 'rock' }),
      )
    })
    expect(chip.getAttribute('aria-pressed')).toBe('true')
  })

  it('shows a back-to-top button after scrolling', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const scrollTo = vi.spyOn(window, 'scrollTo').mockImplementation(() => {})
    const scrollY = vi.spyOn(window, 'scrollY', 'get').mockReturnValue(0)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Scroll to top' })).toBeNull()

    scrollY.mockReturnValue(900)
    fireEvent.scroll(window)

    const button = await screen.findByRole('button', { name: 'Scroll to top' })
    fireEvent.click(button)
    expect(scrollTo).toHaveBeenCalledWith({ top: 0, behavior: 'smooth' })
  })

  it('keeps playing with recommendations when the queue runs out', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [{ song: songs[1], reason: 'Because you like Daft Punk' }],
      recentlyPlayed: [],
    })
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: thirdSong, reason: 'Because you like Neon Drift' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Recommended for you' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'Play Quiet Orbit' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))

    // A recommendation starts a one-track queue, so the radio fills what follows it.
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalled())
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))

    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-3'))
    // The player no longer keeps the original shelf name once the radio takes over.
    expect(await screen.findByText('Playing from Recommendations')).toBeTruthy()
    expect(recordPlay).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-3',
      expect.objectContaining({
        source: 'recommendation',
        recommendationReason: 'Because you like Neon Drift',
      }),
    )
  })

  it('continues Recently played with recommendations, not the rest of the shelf', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [songs[0], songs[1]],
    })
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: thirdSong, reason: 'Because you like City Lights' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Recently played' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    // The tap queues only that track, so Next leaves the shelf for the radio
    // instead of replaying the other Recently played songs.
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalled())
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))

    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-3'))
  })

  it('creates a personal playlist', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists)
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([{
        id: 'playlist-1',
        name: 'Evening mix',
        createdAt: '2026-12-01T12:00:00Z',
        updatedAt: '2026-12-01T12:00:00Z',
        songCount: 0,
      } satisfies PlaylistSummary])
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /New playlist/ }))
    fireEvent.change(screen.getByLabelText('Playlist name'), { target: { value: 'Evening mix' } })
    fireEvent.click(screen.getByRole('button', { name: 'Create playlist' }))

    const playlistGroup = screen.getByRole('group', { name: 'Playlists' })
    const playlistButton = await within(playlistGroup).findByRole('button', { name: /Evening mix/ })
    expect(within(playlistButton).getByText('0')).toBeTruthy()
    expect(createPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'Evening mix')
    expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1')
  })

  it('shows total play time only while viewing a playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('Songs on this server.')).toBeTruthy()
    expect(screen.queryByText(/total play time/)).toBeNull()
    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))

    expect(await screen.findByText('2 songs · 2 min 15 sec total play time')).toBeTruthy()
  })

  it('opens a downloaded playlist when the server cannot answer', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockRejectedValue(new ApiError('The server could not be reached.', 0))
    saveOfflinePlaylist({ ...playlist, songs }, songs)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))

    // The downloaded copy is the playlist: it opens without waiting for the
    // request, and the failed refresh does not replace it with an error.
    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.getByText('Quiet Orbit')).toBeTruthy()
    expect(screen.queryByText(/Could not load this playlist/)).toBeNull()
  })

  it('shows the downloaded copy first and then the server release', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    let answer: (playlist: PlaylistDetails) => void = () => undefined
    vi.mocked(getPlaylist).mockReturnValue(
      new Promise<PlaylistDetails>((resolve) => { answer = resolve }),
    )
    saveOfflinePlaylist({ ...playlist, songs: [songs[0]] }, [songs[0]])
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))

    // The local list is on screen before the server has answered.
    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.queryByText('Quiet Orbit')).toBeNull()

    answer({ ...playlist, songs: [songs[1]], songCount: 1 })

    // The server's copy replaces it once it arrives.
    expect(await screen.findByText('Quiet Orbit')).toBeTruthy()
    await waitFor(() => expect(screen.queryByText('First Train')).toBeNull())
  })

  it('adds multiple selected library songs to the active playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist)
      .mockResolvedValueOnce({ ...playlist, songs: [] })
      .mockResolvedValueOnce({ ...playlist, songCount: 2, songs })
    vi.mocked(addSongToPlaylist).mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    expect(await screen.findByRole('button', { name: 'Add song' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'New playlist' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Add song' }))

    expect(screen.getByRole('dialog', { name: 'Add songs to Evening mix' })).toBeTruthy()
    fireEvent.click(screen.getByRole('checkbox', { name: 'Select First Train' }))
    fireEvent.click(screen.getByRole('checkbox', { name: 'Select Quiet Orbit' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add 2 songs' }))

    await waitFor(() => {
      expect(addSongToPlaylist).toHaveBeenNthCalledWith(1, authTokens.accessToken, 'playlist-1', 'song-1')
      expect(addSongToPlaylist).toHaveBeenNthCalledWith(2, authTokens.accessToken, 'playlist-1', 'song-2')
    })
    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.queryByRole('dialog', { name: 'Add songs to Evening mix' })).toBeNull()
  })

  it('downloads a song the moment it is added to a playlist kept offline', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    let serverSongs = [songs[0]!]
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockImplementation(async () => ({
      ...playlist,
      songCount: serverSongs.length,
      songs: serverSongs,
    }))
    vi.mocked(addSongToPlaylist).mockImplementation(async (_token, _playlistId, songId) => {
      const added = songs.find((song) => song.id === songId)
      if (added) serverSongs = [...serverSongs, added]
    })

    const cachePut = vi.fn(async () => undefined)
    vi.stubGlobal('caches', {
      open: vi.fn(async () => ({
        put: cachePut,
        match: vi.fn(async () => null),
        delete: vi.fn(async () => true),
      })),
      delete: vi.fn(async () => true),
    })
    vi.stubGlobal('fetch', vi.fn(async () => ({
      ok: true,
      blob: async () => new Blob(['audio'], { type: 'audio/mpeg' }),
    })))

    try {
      render(<App />)
      // Seed after mount so the launch sync does not race this download.
      saveOfflinePlaylist({ ...playlist, songs: [songs[0]!] }, [songs[0]!])
      openLibrary()

      fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
      fireEvent.click(await screen.findByRole('button', { name: 'Add song' }))
      fireEvent.click(screen.getByRole('checkbox', { name: 'Select Quiet Orbit' }))
      fireEvent.click(screen.getByRole('button', { name: 'Add 1 song' }))

      await waitFor(() => expect(getPlaybackTicket)
        .toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))
      await waitFor(() => expect(getOfflinePlaylist(playlist.id)?.songs.map((song) => song.id))
        .toEqual(['song-1', 'song-2']))
      expect(cachePut).toHaveBeenCalled()
    } finally {
      vi.unstubAllGlobals()
    }
  })

  it('marks songs already in the active playlist and prevents selecting them again', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: [songs[0]] })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Add song' }))

    const alreadyAdded = screen.getByRole('checkbox', {
      name: 'First Train is already in Evening mix',
    })
    expect(alreadyAdded.hasAttribute('disabled')).toBe(true)
    expect(screen.getByText('Already in playlist')).toBeTruthy()
    expect(screen.getByText(/1 already in playlist/)).toBeTruthy()
    expect(screen.getByRole('checkbox', { name: 'Select Quiet Orbit' }).hasAttribute('disabled')).toBe(false)
  })

  it('selects every candidate at once, skipping songs already in the playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: [songs[0]] })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Add song' }))
    const dialog = screen.getByRole('dialog', { name: 'Add songs to Evening mix' })

    const quietOrbit = within(dialog).getByRole('checkbox', { name: 'Select Quiet Orbit' }) as HTMLInputElement
    expect(quietOrbit.checked).toBe(false)
    fireEvent.click(within(dialog).getByRole('button', { name: 'Select all' }))

    expect(quietOrbit.checked).toBe(true)
    expect(within(dialog).getByRole('button', { name: 'Add 1 song' })).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Deselect all' }))

    expect(quietOrbit.checked).toBe(false)
    expect(within(dialog).getByRole('button', { name: 'Add selected' })).toBeTruthy()
  })

  it('requests a playback ticket when a song is selected', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))

    await waitFor(() => {
      expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream')
    })
  })

  it('keeps a play heard offline and sends it when the connection returns', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.mocked(recordPlay).mockRejectedValueOnce(
      new ApiError('The server could not be reached.', 0),
    )
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))

    // The play is kept on this device instead of being dropped.
    await waitFor(() => {
      const queued = pendingPlays(currentServerKey(), authTokens.userId)
      expect(queued).toHaveLength(1)
      expect(queued[0]).toMatchObject({ kind: 'play', songId: 'song-1' })
    })

    // Back online: the queued play is replayed and then removed.
    vi.mocked(recordPlay).mockResolvedValue()
    fireEvent(window, new Event('online'))

    await waitFor(() => expect(recordPlay).toHaveBeenCalledTimes(2))
    await waitFor(() =>
      expect(pendingPlays(currentServerKey(), authTokens.userId)).toHaveLength(0))
  })

  it('shuffles a liked collection by starting a single track', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(Math, 'random').mockReturnValue(0)
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))

    await screen.findByText('First Train')
    vi.mocked(getPlaybackTicket).mockClear()
    vi.mocked(recordPlay).mockClear()
    fireEvent.click(screen.getByRole('button', { name: 'Shuffle all' }))

    // One ticket and one logged play: shuffling must not walk the collection.
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledTimes(1))
    expect(recordPlay).toHaveBeenCalledTimes(1)
    // The shuffled liked order feeds the radio tail lazily; the recommendation
    // backend only fills the slots the collection cannot cover.
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-2', 'song-1'],
      9,
      expect.objectContaining({ seedSongId: 'song-1' }),
    ))
  })

  it('uses the playlist as the next-song queue and shows its name in the player', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    // Previous stays available: on the first track it rewinds to the start.
    expect(screen.getByRole('button', { name: 'Previous song' }).hasAttribute('disabled')).toBe(false)
    expect(screen.getByText('Playing from Evening mix')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' })).toBeTruthy())
    // The playlist is exhausted, but next stays available: the radio continues.
    expect(screen.getByRole('button', { name: 'Next song' }).hasAttribute('disabled')).toBe(false)
    expect(screen.getByRole('button', { name: 'Previous song' }).hasAttribute('disabled')).toBe(false)

    fireEvent.click(screen.getByRole('button', { name: 'Previous song' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Open now playing: First Train' })).toBeTruthy())
  })

  it('opens the now playing panel from the player and reorders the queue', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getSimilarSongs).mockResolvedValue([{ song: thirdSong, reason: 'Similar sound' }])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    expect(within(dialog).getByText('Queue')).toBeTruthy()
    expect(within(dialog).getByRole('group', { name: 'Tune up next' })).toBeTruthy()

    const before = within(dialog).getAllByRole('listitem')
    expect(within(before[0]).getByText('First Train')).toBeTruthy()
    expect(within(before[1]).getByText('Quiet Orbit')).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Move Quiet Orbit up' }))

    const after = within(dialog).getAllByRole('listitem')
    expect(within(after[0]).getByText('Quiet Orbit')).toBeTruthy()
    expect(within(after[1]).getByText('First Train')).toBeTruthy()
    // The currently playing track is unchanged even though its position moved.
    expect(screen.getByRole('button', { name: 'Open now playing: First Train' })).toBeTruthy()

    // The Similar tuner reshapes the queue with sound-alike tracks, like the
    // other presets, instead of opening a separate list.
    fireEvent.click(within(dialog).getByRole('button', { name: 'Similar' }))
    await waitFor(() => expect(getSimilarSongs).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-1',
      expect.any(Number),
    ))
    expect(await within(dialog).findByText('Third Rail')).toBeTruthy()
  })

  it('removes or replaces a queued track from its context menu', async () => {
    const fresh: Song = { ...thirdSong, id: 'song-4', title: 'Fresh Pick', artist: 'Night Call' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: fresh, reason: 'Because you like synths' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalled())

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    expect(within(dialog).getAllByRole('listitem')).toHaveLength(3)

    // Right-click removes the track without touching the one playing.
    fireEvent.contextMenu(within(dialog).getAllByRole('listitem')[1]!)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Remove from queue' }))
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(2))
    expect(within(dialog).queryByText('Quiet Orbit')).toBeNull()

    // Replacing asks the radio for a fresh track and keeps the slot's position.
    fireEvent.contextMenu(within(dialog).getAllByRole('listitem')[1]!)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Replace with another' }))
    expect(await within(dialog).findByText('Fresh Pick')).toBeTruthy()
    expect(within(dialog).queryByText('Third Rail')).toBeNull()
    expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-1', 'song-3'],
      5,
      expect.objectContaining({ seedSongId: 'song-1' }),
    )

    // A long press on the phone opens the same menu.
    vi.useFakeTimers()
    fireEvent.touchStart(within(dialog).getAllByRole('listitem')[1]!, {
      touches: [{ clientX: 32, clientY: 180 }],
    })
    act(() => {
      vi.advanceTimersByTime(500)
    })
    vi.useRealTimers()
    const menu = (await screen.findAllByRole('menu')).find((candidate) =>
      within(candidate).queryByRole('menuitem', { name: 'Remove from queue' }))
    if (!menu) throw new Error('The song context menu was not opened')
    expect(within(menu).getByRole('menuitem', { name: 'Remove from queue' })).toBeTruthy()
    // Labels are element children: otherwise the leading icon is the last
    // element and the auto-margin on trailing chevrons pushes the row right.
    expect(
      within(menu).getByRole('menuitem', { name: 'Remove from queue' })
        .lastElementChild?.classList.contains('song-context-menu__label'),
    ).toBe(true)
  })

  it('does not alternate between the same two replacements', async () => {
    const first: Song = { ...thirdSong, id: 'song-4', title: 'Fresh One' }
    const second: Song = { ...thirdSong, id: 'song-5', title: 'Fresh Two' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalled())

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })

    // The initial radio tail answer is irrelevant here; only the two replaces
    // answer from now on.
    vi.mocked(getRadioRecommendations).mockReset()
    vi.mocked(getRadioRecommendations)
      .mockResolvedValueOnce([{ song: first, reason: 'First replacement' }])
      .mockResolvedValueOnce([{ song: second, reason: 'Second replacement' }])

    fireEvent.contextMenu(within(dialog).getAllByRole('listitem')[1]!)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Replace with another' }))
    expect(await within(dialog).findByText('Fresh One')).toBeTruthy()

    // Replacing the same slot again must not bounce back to the track that was
    // just taken out of the queue.
    fireEvent.contextMenu(within(dialog).getAllByRole('listitem')[1]!)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Replace with another' }))
    expect(await within(dialog).findByText('Fresh Two')).toBeTruthy()

    const exclude = vi.mocked(getRadioRecommendations).mock.calls.at(-1)?.[1]
    expect(exclude).toEqual(expect.arrayContaining(['song-1', 'song-2', 'song-3', 'song-4']))
  })

  it('plays a track queued next before the radio recommendations', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: thirdSong, reason: 'Because you like synths' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalled())

    fireEvent.contextMenu(screen.getByText('Quiet Orbit').closest('article') as HTMLElement)
    fireEvent.click(await screen.findByRole('menuitem', { name: /Play next/ }))
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))

    // The inserted track comes before the radio's first recommendation.
    await waitFor(() => expect(getPlaybackTicket)
      .toHaveBeenLastCalledWith(authTokens.accessToken, 'song-2'))
  })

  it('appends to the end without dropping the radio tail', async () => {
    const late: Song = { ...songs[0]!, id: 'song-9', title: 'Late Addition' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong, late])
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: thirdSong, reason: 'Because you like synths' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalled())
    fireEvent.click(await screen.findByRole('button', { name: 'Open now playing: First Train' }))
    const firstDialog = await screen.findByRole('dialog', { name: 'Your library' })
    await waitFor(() => expect(within(firstDialog).getAllByRole('listitem')).toHaveLength(2))
    fireEvent.click(within(firstDialog).getByRole('button', { name: 'Close now playing' }))

    fireEvent.contextMenu(screen.getByText('Quiet Orbit').closest('article') as HTMLElement)
    fireEvent.click(await screen.findByRole('menuitem', { name: /Play next/ }))
    fireEvent.contextMenu(screen.getByText('Late Addition').closest('article') as HTMLElement)
    fireEvent.click(await screen.findByRole('menuitem', { name: /Add to queue/ }))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Your library' })
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(4))
    const titles = within(dialog)
      .getAllByRole('listitem')
      .map((item) => item.querySelector('strong')?.textContent)
    expect(titles).toEqual(['First Train', 'Quiet Orbit', 'Third Rail', 'Late Addition'])
  })

  it('moves songs from the right-click queue menu without duplicating them', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    const thirdRailRow = () => screen.getByText('Third Rail').closest('article') as HTMLElement

    fireEvent.contextMenu(thirdRailRow())
    fireEvent.click(await screen.findByRole('menuitem', { name: /Play next/ }))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    let dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    let items = within(dialog).getAllByRole('listitem')
    expect(within(items[0]).getByText('First Train')).toBeTruthy()
    expect(within(items[1]).getByText('Third Rail')).toBeTruthy()
    expect(within(items[2]).getByText('Quiet Orbit')).toBeTruthy()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Close now playing' }))

    // Adding an existing queue entry moves it to the end instead of duplicating it.
    fireEvent.contextMenu(thirdRailRow())
    fireEvent.click(await screen.findByRole('menuitem', { name: /Add to queue/ }))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    items = within(dialog).getAllByRole('listitem')
    expect(items).toHaveLength(3)
    expect(within(items[1]).getByText('Quiet Orbit')).toBeTruthy()
    expect(within(items[2]).getByText('Third Rail')).toBeTruthy()
  })

  it('queues play-next picks in the order they were picked, ahead of the queue', async () => {
    const fourthSong: Song = { ...songs[0]!, id: 'song-4', title: 'Late Addition' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong, fourthSong])
    mockPlaylist([...songs, thirdSong, fourthSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    const playNext = async (title: string) => {
      fireEvent.contextMenu(screen.getByText(title).closest('article') as HTMLElement)
      fireEvent.click(await screen.findByRole('menuitem', { name: /Play next/ }))
    }
    await playNext('Third Rail')
    await playNext('Late Addition')

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    const titles = within(dialog)
      .getAllByRole('listitem')
      .map((item) => item.querySelector('strong')?.textContent)
    // Picks made one after the other keep their order and stay ahead of Quiet Orbit.
    expect(titles).toEqual(['First Train', 'Third Rail', 'Late Addition', 'Quiet Orbit'])
  })

  it('plays a specific song from the now playing queue', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getPlaybackTicket)
      .mockResolvedValueOnce({ streamUrl: '/api/songs/song-1/stream', expiresAt: '2099-12-02T15:00:00Z' })
      .mockResolvedValueOnce({ streamUrl: '/api/songs/song-2/stream', expiresAt: '2099-12-02T15:00:00Z' })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenNthCalledWith(1, authTokens.accessToken, 'song-1'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Play Quiet Orbit' }))

    await waitFor(() => expect(getPlaybackTicket).toHaveBeenNthCalledWith(2, authTokens.accessToken, 'song-2'))
    expect(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' })).toBeTruthy()
  })

  it('opens the artist and album from the now playing panel', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getPlaybackTicket).mockResolvedValue({
      streamUrl: '/api/songs/song-1/stream',
      expiresAt: '2099-12-02T15:00:00Z',
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalled())

    // The album line opens the album sheet.
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const panel = await screen.findByRole('dialog', { name: 'Evening mix' })
    fireEvent.click(within(panel).getByRole('button', { name: 'Weekend Synth' }))
    const albumDialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })
    expect(within(albumDialog).getByText('First Train')).toBeTruthy()
    fireEvent.click(within(albumDialog).getByRole('button', { name: 'Close album' }))

    // The artist line opens the artist page.
    vi.mocked(getArtist).mockResolvedValue({
      name: 'City Lights',
      pictureUrl: null,
      deezerUrl: null,
      fans: null,
      albums: [],
    })
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const reopened = await screen.findByRole('dialog', { name: 'Evening mix' })
    fireEvent.click(within(reopened).getByRole('button', { name: 'City Lights' }))
    await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
  })

  it('adds a queued track to a playlist from the queue menu', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getPlaybackTicket).mockResolvedValue({
      streamUrl: '/api/songs/song-1/stream',
      expiresAt: '2099-12-02T15:00:00Z',
    })
    vi.mocked(addSongToPlaylist).mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalled())

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })
    // Right-clicking the playing row now opens our menu (not the browser's).
    fireEvent.contextMenu(within(dialog).getAllByRole('listitem')[0]!)
    const menu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Add to playlist' }))
    fireEvent.click(within(menu).getByRole('menuitem', { name: /Evening mix/ }))
    await waitFor(() => expect(addSongToPlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1', 'song-1', false))
  })

  it('adds the playing track to a playlist from the player bar menu', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaybackTicket).mockResolvedValue({
      streamUrl: '/api/songs/song-1/stream',
      expiresAt: '2099-12-02T15:00:00Z',
    })
    vi.mocked(addSongToPlaylist).mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalled())

    fireEvent.contextMenu(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const menu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Add to playlist' }))
    fireEvent.click(within(menu).getByRole('menuitem', { name: /Evening mix/ }))
    await waitFor(() => expect(addSongToPlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1', 'song-1', false))
  })

  it('shows synced lyrics in the now playing panel', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getSongLyrics).mockResolvedValue({
      syncedLyrics: '[00:05.00] First line\n[00:10.00] Second line',
      plainLyrics: 'First line\nSecond line',
      instrumental: false,
      source: 'LRCLIB',
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    // Wait for the ticket to reach the active deck: reading the audio element
    // before the load effect swapped decks fires timeupdate on the idle one.
    await waitFor(() => {
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream')
    })

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))

    expect(await screen.findByText('First line')).toBeTruthy()
    expect(screen.getByText('Second line')).toBeTruthy()
    expect(screen.getByText('Lyrics via LRCLIB')).toBeTruthy()
    expect(getSongLyrics).toHaveBeenCalledWith('access-token', 'song-1', expect.anything())

    // The active lyric follows playback time.
    const audioElement = screen.getByLabelText('Audio player')
    if (!(audioElement instanceof HTMLAudioElement)) throw new Error('Audio player was not rendered')
    Object.defineProperty(audioElement, 'duration', { configurable: true, value: 128 })
    audioElement.currentTime = 12
    fireEvent.timeUpdate(audioElement)

    await waitFor(() => {
      expect(screen.getByText('Second line').className).toContain('lyrics__line--active')
    })
  })

  it('tells the user when lyrics are not available yet', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getSongLyrics).mockResolvedValue(null)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))

    expect(await screen.findByText('No lyrics available for this song yet.')).toBeTruthy()
  })

  it('shows the shuffled order in the now playing queue', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })

    let items = within(dialog).getAllByRole('listitem')
    expect(within(items[0]).getByText('First Train')).toBeTruthy()
    expect(within(items[1]).getByText('Quiet Orbit')).toBeTruthy()
    expect(within(items[2]).getByText('Third Rail')).toBeTruthy()

    vi.spyOn(Math, 'random').mockReturnValue(0)
    fireEvent.click(screen.getByRole('button', { name: 'Random playback' }))

    items = within(dialog).getAllByRole('listitem')
    // The current track stays put; the upcoming tracks are shuffled.
    expect(within(items[0]).getByText('First Train')).toBeTruthy()
    expect(within(items[1]).getByText('Third Rail')).toBeTruthy()
    expect(within(items[2]).getByText('Quiet Orbit')).toBeTruthy()
  })

  it('shuffles the whole collection when shuffle is turned on mid-collection', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    // Start from the second track so there is a song before the current one.
    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })

    vi.spyOn(Math, 'random').mockReturnValue(0)
    fireEvent.click(screen.getByRole('button', { name: 'Random playback' }))

    const items = within(dialog).getAllByRole('listitem')
    // The current track moves to the top and the earlier track joins the random
    // order instead of being left fixed above it.
    expect(within(items[0]).getByText('Quiet Orbit')).toBeTruthy()
    expect(items).toHaveLength(3)
    expect(within(items[1]).getByText('Third Rail')).toBeTruthy()
    expect(within(items[2]).getByText('First Train')).toBeTruthy()
  })

  it('keeps the next button working after moving the last queue item up', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    mockPlaylist([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenNthCalledWith(1, authTokens.accessToken, 'song-1'))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Evening mix' })

    fireEvent.click(within(dialog).getByRole('button', { name: 'Move Third Rail up' }))

    const nextButton = screen.getByRole('button', { name: 'Next song' })
    expect(nextButton.hasAttribute('disabled')).toBe(false)

    fireEvent.click(nextButton)
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Open now playing: Third Rail' })).toBeTruthy())
  })

  it('plays liked songs in order and fills the rest of the tail with recommendations', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getLikedSongs).mockResolvedValue([...songs, thirdSong])
    // Deliberately more than the tail size: the client caps what it queues.
    const recommendations = Array.from({ length: 12 }, (_, index): Song => ({
      ...songs[0]!,
      id: `rec-${index + 1}`,
      title: `Recommendation ${index + 1}`,
      filePath: `/music/rec-${index + 1}.wav`,
    }))
    vi.mocked(getRadioRecommendations).mockResolvedValue(
      recommendations.map((song) => ({ song, reason: 'Because you like synths' })),
    )
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))

    await screen.findByRole('button', { name: 'Play First Train' })
    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    expect(screen.getByText('Playing from Liked songs')).toBeTruthy()
    // The liked collection itself still lists every liked song.
    expect(screen.getByText('Third Rail')).toBeTruthy()
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-1', 'song-2', 'song-3'],
      8,
      expect.objectContaining({ seedSongId: 'song-3' }),
    ))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Liked songs' })
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(11))
    // The remaining liked songs come first, then the radio covers the rest of
    // the tail; anything beyond the ten slots is capped.
    expect(within(dialog).getByText('Quiet Orbit')).toBeTruthy()
    expect(within(dialog).getByText('Third Rail')).toBeTruthy()
    expect(within(dialog).getByText('Recommendation 8')).toBeTruthy()
    expect(within(dialog).queryByText('Recommendation 9')).toBeNull()
  })

  it('keeps only the radio tail queued when Liked songs has many tracks', async () => {
    const manyLiked = Array.from({ length: 20 }, (_, index): Song => ({
      ...songs[0]!,
      id: `liked-${index + 1}`,
      title: `Liked Track ${String(index + 1).padStart(2, '0')}`,
      filePath: `/music/liked-${index + 1}.wav`,
    }))
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(manyLiked)
    vi.mocked(getLikedSongs).mockResolvedValue(manyLiked)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))

    await screen.findByRole('button', { name: 'Play Liked Track 01' })
    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'liked-1'))
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: Liked Track 01' }))
    const dialog = await screen.findByRole('dialog', { name: 'Liked songs' })
    // Only the current track and ten tracks ahead are queued; the other ten
    // liked songs wait in the collection and are pulled in as the queue moves.
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(11))
    expect(within(dialog).getByText('Liked Track 11')).toBeTruthy()
    expect(within(dialog).queryByText('Liked Track 12')).toBeNull()
    expect(getRadioRecommendations).not.toHaveBeenCalled()
  })

  it('starts the radio from a liked row instead of queueing the whole library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getLikedSongs).mockResolvedValue([...songs, thirdSong])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))

    fireEvent.click(await screen.findByRole('button', { name: 'Play Quiet Orbit' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-2', 'song-3'],
      9,
      expect.objectContaining({ seedSongId: 'song-3' }),
    ))
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' }))
    const dialog = await screen.findByRole('dialog', { name: 'Liked songs' })
    // The clicked track continues through the later liked songs, not the ones
    // before it and not the rest of the library.
    expect(within(dialog).getByText('Third Rail')).toBeTruthy()
    expect(within(dialog).queryByText('First Train')).toBeNull()
  })

  it('keeps only the radio tail queued when a smart playlist matches many songs', async () => {
    const extraSongs = Array.from({ length: 12 }, (_, index): Song => ({
      ...songs[0]!,
      id: `smart-${index + 1}`,
      title: `Smart Track ${String(index + 1).padStart(2, '0')}`,
      filePath: `/music/smart-${index + 1}.wav`,
    }))
    const smartSongs = [...songs, thirdSong, ...extraSongs]
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(smartSongs)
    vi.mocked(getSmartPlaylists).mockResolvedValue([{
      id: 'never-played',
      name: 'Never played',
      description: 'Songs you have not played yet.',
      songCount: smartSongs.length,
    }])
    vi.mocked(getSmartPlaylist).mockResolvedValue({
      id: 'never-played',
      name: 'Never played',
      description: 'Songs you have not played yet.',
      songCount: smartSongs.length,
      songs: smartSongs,
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()
    fireEvent.click(await screen.findByRole('button', { name: /^Never played/ }))
    await waitFor(() => expect(getSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'never-played',
    ))
    await screen.findByRole('button', { name: 'Play First Train' })
    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Never played' })
    // The computed playlist is walked lazily: only the current track and ten
    // tracks ahead are queued, not all matches at once.
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(11))
    expect(within(dialog).getByText('Smart Track 08')).toBeTruthy()
    expect(within(dialog).queryByText('Smart Track 09')).toBeNull()
    expect(getRadioRecommendations).not.toHaveBeenCalled()
  })

  it('offers shuffle only for a playlist or album queue', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    // A single library song hands the queue to the radio, which orders it.
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    let shuffle = screen.getByRole('button', { name: 'Random playback' })
    expect(shuffle.hasAttribute('disabled')).toBe(true)
    expect(shuffle.getAttribute('aria-pressed')).toBe('false')

    // Liked songs also hand the queue to the radio instead of queueing everything.
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenLastCalledWith(authTokens.accessToken, 'song-1'))
    shuffle = screen.getByRole('button', { name: 'Random playback' })
    expect(shuffle.hasAttribute('disabled')).toBe(true)

    // Playing a playlist keeps the order the listener chose, so shuffle works.
    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1'))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Random playback' }).hasAttribute('disabled')).toBe(false))
    fireEvent.click(screen.getByRole('button', { name: 'Random playback' }))
    expect(screen.getByRole('button', { name: 'Random playback' }).getAttribute('aria-pressed')).toBe('true')
  })

  it('restarts the track on previous unless it is in its first five seconds', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    // Wait for the transport to settle, or the disabled Next button swallows the click.
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Next song' }).hasAttribute('disabled')).toBe(false))
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' })).toBeTruthy())
    // Every track loads a fresh audio element, so wait for the new source first.
    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-2/stream'))
    const audioElement = screen.getByLabelText('Audio player')
    if (!(audioElement instanceof HTMLAudioElement)) throw new Error('Audio player was not rendered')
    Object.defineProperty(audioElement, 'duration', { configurable: true, value: 128 })
    fireEvent.loadedMetadata(audioElement)
    const seek = screen.getByRole('slider', { name: 'Playback position' })

    // Past five seconds, Previous only rewinds the track playing.
    fireEvent.change(seek, { target: { value: '42' } })
    expect(audioElement.currentTime).toBe(42)
    fireEvent.click(screen.getByRole('button', { name: 'Previous song' }))
    expect(audioElement.currentTime).toBe(0)
    // The track playing has not changed, only its position.
    expect(screen.getByRole('button', { name: 'Open now playing: Quiet Orbit' })).toBeTruthy()

    // Within the first five seconds it steps to the previous track.
    fireEvent.change(seek, { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: 'Previous song' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Open now playing: First Train' })).toBeTruthy())
  })

  it('seeds the recommendation radio from a single library song', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getRadioRecommendations).mockResolvedValue([
      { song: thirdSong, reason: 'Because you like synths' },
    ])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations)
      .toHaveBeenCalledWith(
        authTokens.accessToken,
        ['song-1'],
        10,
        expect.objectContaining({ seedSongId: 'song-1' }),
      ))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Your library' })
    await waitFor(() => expect(within(dialog).getAllByRole('listitem')).toHaveLength(2))
    const items = within(dialog).getAllByRole('listitem')
    expect(within(items[0]).getByText('First Train')).toBeTruthy()
    expect(within(items[1]).getByText('Third Rail')).toBeTruthy()
  })

  it('sends the station start with the first radio request', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))

    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-1'],
      10,
      expect.objectContaining({
        seedSongId: 'song-1',
        stationStartedAt: expect.any(String),
      }),
    ))
  })

  it('reshapes the radio tail from the playing track with the Up Next tuner', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getRadioRecommendations)
      .mockResolvedValueOnce([{ song: thirdSong, reason: 'Because you like synths' }])
      .mockResolvedValueOnce([{ song: songs[1]!, reason: 'Because it is calm' }])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledTimes(1))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Your library' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Discover' }))

    await waitFor(() => expect(getRadioRecommendations).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      ['song-1'],
      10,
      expect.objectContaining({
        seedSongId: 'song-1',
        stationStartedAt: expect.any(String),
        filters: expect.objectContaining({ familiarity: 0 }),
      }),
    ))
    expect(within(dialog).getByRole('button', { name: 'Discover' }).getAttribute('aria-pressed')).toBe('true')
    // The playing track is untouched; only the tail was replaced.
    expect(screen.getByRole('button', { name: 'Open now playing: First Train' })).toBeTruthy()
  })

  it('keeps the tail on the same type with the Same type tuner', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([...songs, thirdSong])
    vi.mocked(getRadioRecommendations)
      .mockResolvedValueOnce([{ song: thirdSong, reason: 'Because you like synths' }])
      .mockResolvedValue([{ song: songs[1]!, reason: 'Same type' }])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledTimes(1))

    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Your library' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Same type' }))

    await waitFor(() => expect(getRadioRecommendations).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      ['song-1'],
      10,
      expect.objectContaining({
        seedSongId: 'song-1',
        filters: expect.objectContaining({ sameType: true }),
      }),
    ))
    expect(within(dialog).getByRole('button', { name: 'Same type' }).getAttribute('aria-pressed')).toBe('true')
  })

  it('tops up the recommendation tail one song at a time', async () => {
    const recommended = Array.from({ length: 10 }, (_, index) => ({
      ...thirdSong,
      id: `rec-${index}`,
      title: `Rec ${index}`,
    }))
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getRadioRecommendations).mockResolvedValue(
      recommended.map((song) => ({ song, reason: 'Because you like synths' })),
    )
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    // The first fill asks for the whole tail at once.
    await waitFor(() => expect(getRadioRecommendations)
      .toHaveBeenCalledWith(
        authTokens.accessToken,
        ['song-1'],
        10,
        expect.objectContaining({ seedSongId: 'song-1' }),
      ))

    fireEvent.click(await screen.findByRole('button', { name: 'Next song' }))
    // Advancing one step leaves nine ahead, so exactly one more is requested.
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.arrayContaining(['song-1', 'rec-0']),
      1,
      expect.objectContaining({ seedSongId: 'song-1' }),
    ))
  })

  it('starts a new radio from the song that was just played', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-1'],
      10,
      expect.objectContaining({ seedSongId: 'song-1' }),
    ))

    // A second start must not keep the first track's recommendations.
    fireEvent.click(screen.getByRole('button', { name: 'Play Quiet Orbit' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      ['song-2'],
      10,
      expect.objectContaining({ seedSongId: 'song-2' }),
    ))
  })

  it('applies the Home filters to the recommendation radio', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      genres: ['Rock'],
      yearMin: 2000,
      yearMax: 2024,
      analyzedSongs: 0,
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Filters' }))
    fireEvent.click(await screen.findByRole('combobox', { name: 'Genre' }))
    fireEvent.click(await screen.findByRole('option', { name: 'Rock' }))
    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ genre: 'Rock' }),
    ))
    fireEvent.keyDown(window, { key: 'Escape' })

    openLibrary()
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getRadioRecommendations).toHaveBeenCalledWith(
      authTokens.accessToken,
      ['song-1'],
      10,
      expect.objectContaining({
        seedSongId: 'song-1',
        filters: expect.objectContaining({ genre: 'Rock' }),
      }),
    ))
  })

  it('keeps seek and volume controls available in the custom player', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const audioElement = screen.getByLabelText('Audio player')
    if (!(audioElement instanceof HTMLAudioElement)) throw new Error('Audio player was not rendered')
    const audio = audioElement
    Object.defineProperty(audio, 'duration', { configurable: true, value: 128 })
    fireEvent.loadedMetadata(audio)

    const seek = screen.getByRole('slider', { name: 'Playback position' })
    fireEvent.change(seek, { target: { value: '32' } })
    expect(audio.currentTime).toBe(32)
    expect(screen.getByText('0:32')).toBeTruthy()
    expect(seek.style.getPropertyValue('--fill')).toBe('25%')

    // The timeline follows timeupdate events without re-rendering the library.
    audio.currentTime = 64
    fireEvent.timeUpdate(audio)
    expect(screen.getByText('1:04')).toBeTruthy()
    expect(seek.style.getPropertyValue('--fill')).toBe('50%')

    const volumeToggle = screen.getByLabelText('Volume controls')
    const shuffleToggle = screen.getByRole('button', { name: 'Random playback' })
    expect(Boolean(shuffleToggle.compareDocumentPosition(volumeToggle) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true)
    fireEvent.click(volumeToggle)
    const volumeSlider = screen.getByRole('slider', { name: 'Volume' })
    fireEvent.change(volumeSlider, { target: { value: '0.35' } })
    expect(audio.volume).toBeCloseTo(0.35)
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.keyDown(volumeSlider, { code: 'Space', key: ' ' })
    expect(pause).toHaveBeenCalledTimes(1)
  })

  it('toggles playback with Space without stealing keys from text fields', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)

    // A playlist queue, not a single song: only then is shuffle available.
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    fireEvent.play(audio)
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    const shuffle = screen.getByRole('button', { name: 'Random playback' })
    fireEvent.click(shuffle)
    shuffle.focus()
    fireEvent.keyDown(shuffle, { code: 'Space', key: ' ' })
    expect(pause).toHaveBeenCalledTimes(1)
    expect(shuffle.getAttribute('aria-pressed')).toBe('true')

    const autoPlayCount = play.mock.calls.length
    fireEvent.keyDown(screen.getByRole('searchbox', { name: 'Search your library and accounts' }), { code: 'Space', key: ' ' })
    expect(play).toHaveBeenCalledTimes(autoPlayCount)
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    expect(play).toHaveBeenCalledTimes(autoPlayCount + 1)
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    expect(pause).toHaveBeenCalledTimes(2)
  })

  it('pauses for a system sleep and stays paused after the wake', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    pause.mockClear()

    // The desktop shell forwards the OS suspend/wake pair (closed lid, locked
    // display). Sleep pauses; wake must not let WebKit resume the element.
    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('sleep')
    expect(pause).toHaveBeenCalledTimes(1)
    // Removing src makes it physically impossible for WebKit/CoreAudio to
    // resume the stream by itself while the machine is asleep.
    expect(audio.getAttribute('src')).toBeNull()

    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    bridge.__jestySystemEvent?.('wake')
    expect(pause).toHaveBeenCalledTimes(2)

    // WebKit can resume seconds later, once the audio route is back; the guard
    // must still keep the element paused.
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    expect(pause).toHaveBeenCalledTimes(3)

    // The OS can bring the element back long after the short guard window; it
    // must still stay paused until the listener asks for playback.
    const later = vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 60_000)
    fireEvent.play(audio)
    expect(pause).toHaveBeenCalledTimes(4)
    later.mockRestore()

    // An explicit Play clears the guard and reloads the stream, so the listener
    // still gets playback after sleep.
    play.mockClear()
    vi.mocked(getPlaybackTicket).mockClear()
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    await waitFor(() => expect(play).toHaveBeenCalledTimes(1))
    expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
    expect(audio.getAttribute('src')).toBe('/api/songs/song-1/stream')
  })

  it('does not stop playback when a delayed wake event follows an explicit play', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)

    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('sleep')
    // The listener presses Play before the wake event is delivered.
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    await waitFor(() => expect(play).toHaveBeenCalled())
    pause.mockClear()

    bridge.__jestySystemEvent?.('wake')
    expect(pause).not.toHaveBeenCalled()
  })

  it('does not stop a song started just before a delayed wake without a sleep event', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    expect(play).toHaveBeenCalled()
    pause.mockClear()

    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('wake')
    expect(pause).not.toHaveBeenCalled()
  })

  it('keeps playback started while the tab was hidden when the tab returns', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' })
    document.dispatchEvent(new Event('visibilitychange'))
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    await waitFor(() => expect(play).toHaveBeenCalled())
    pause.mockClear()

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' })
    document.dispatchEvent(new Event('visibilitychange'))
    expect(pause).not.toHaveBeenCalled()
  })

  it('reloads the deck with a fresh ticket when play resumes after sleep', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    const load = vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)

    vi.mocked(getPlaybackTicket).mockClear()
    load.mockClear()
    play.mockClear()
    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('sleep')
    bridge.__jestySystemEvent?.('wake')

    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    fireEvent.click(screen.getByRole('button', { name: 'Play' }))
    await waitFor(() => expect(load).toHaveBeenCalledTimes(1))
    expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
    expect(play).toHaveBeenCalledTimes(1)
  })

  it('pauses on a wake that carries the system sleep timestamp', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    pause.mockClear()

    const bridge = window as Window & {
      __jestySystemEvent?: (action: string, sleepAt?: number) => void
    }
    const sleepAt = Date.now() + 1
    bridge.__jestySystemEvent?.('wake', sleepAt)
    const pausesAfterWake = pause.mock.calls.length
    expect(pausesAfterWake).toBeGreaterThan(0)

    // A play the OS tries after wake stays blocked until the listener asks.
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    expect(pause.mock.calls.length).toBeGreaterThan(pausesAfterWake)
  })

  it('pauses a late resume when the display had slept while paused', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('screenSleep')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    pause.mockClear()
    bridge.__jestySystemEvent?.('screenWake')
    expect(pause).toHaveBeenCalled()
  })

  it('arms the wake guard for a display-only wake when paused', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    pause.mockClear()

    // Music that kept playing with the display off must not be interrupted.
    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('screenSleep')
    bridge.__jestySystemEvent?.('screenWake')
    expect(pause).not.toHaveBeenCalled()

    // If the player was paused when the display slept, wake arms the guard.
    Object.defineProperty(audio, 'paused', { configurable: true, value: true })
    bridge.__jestySystemEvent?.('screenSleep')
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    bridge.__jestySystemEvent?.('screenWake')
    expect(pause).toHaveBeenCalled()
    pause.mockClear()
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    fireEvent.play(audio)
    expect(pause).toHaveBeenCalledTimes(1)
  })

  it('detaches the audio source and blocks playback when screenSleep was missed', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
    await waitFor(() => expect(
      screen.getByLabelText('Audio player').getAttribute('src'),
    ).toBe('/api/songs/song-1/stream'))
    const audio = screen.getByLabelText('Audio player') as HTMLAudioElement
    Object.defineProperty(audio, 'paused', { configurable: true, value: false })
    audio.currentTime = 42
    fireEvent.play(audio)
    pause.mockClear()
    play.mockClear()
    vi.mocked(getPlaybackTicket).mockClear()

    // The lid froze the WebView before screenSleep arrived; screenWake must not
    // assume playback was wanted just because WebKit resumed the element.
    const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
    bridge.__jestySystemEvent?.('screenWake')
    expect(pause).toHaveBeenCalled()
    expect(audio.getAttribute('src')).toBeNull()

    // An explicit Play restores the stream with a fresh ticket and position.
    fireEvent.keyDown(document, { code: 'Space', key: ' ' })
    await waitFor(() => expect(play).toHaveBeenCalledTimes(1))
    expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
    expect(audio.getAttribute('src')).toBe('/api/songs/song-1/stream')
    fireEvent.loadedMetadata(audio)
    expect(audio.currentTime).toBeGreaterThanOrEqual(42)
    expect(audio.currentTime).toBeLessThan(43)
  })

  it('ignores a media session play command while the wake guard is armed', async () => {
    const handlers: Record<string, () => void> = {}
    const mediaSession = {
      metadata: null as unknown,
      playbackState: 'none',
      setActionHandler: vi.fn((action: string, handler: (() => void) | null) => {
        if (handler) handlers[action] = handler
        else delete handlers[action]
      }),
      setPositionState: vi.fn(),
    }
    class FakeMediaMetadata {
      constructor(_init: Record<string, unknown>) { /* metadata is not asserted here */ }
    }
    Object.defineProperty(navigator, 'mediaSession', { configurable: true, value: mediaSession })
    vi.stubGlobal('MediaMetadata', FakeMediaMetadata)

    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    try {
      render(<App />)
      fireEvent.click(await screen.findByRole('button', { name: 'Liked songs' }))
      fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))
      await waitFor(() => expect(
        screen.getByLabelText('Audio player').getAttribute('src'),
      ).toBe('/api/songs/song-1/stream'))
      const audio = screen.getByLabelText('Audio player')
      Object.defineProperty(audio, 'paused', { configurable: true, value: false })
      fireEvent.play(audio)
      play.mockClear()
      vi.mocked(getPlaybackTicket).mockClear()

      const bridge = window as Window & { __jestySystemEvent?: (action: string) => void }
      bridge.__jestySystemEvent?.('sleep')
      bridge.__jestySystemEvent?.('wake')
      const playHandler = handlers.play
      expect(playHandler).toBeTruthy()
      playHandler?.()
      expect(play).not.toHaveBeenCalled()
      expect(getPlaybackTicket).not.toHaveBeenCalled()
      expect(audio.getAttribute('src')).toBeNull()

      // The listener's own Space press still starts playback after wake.
      Object.defineProperty(audio, 'paused', { configurable: true, value: true })
      fireEvent.keyDown(document, { code: 'Space', key: ' ' })
      await waitFor(() => expect(play).toHaveBeenCalledTimes(1))
      expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
    } finally {
      Reflect.deleteProperty(navigator, 'mediaSession')
      vi.unstubAllGlobals()
    }
  })

  it('opens a conversation and sends a message', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const friend = { userId: 'friend-id', username: 'mara', hasAvatar: false, isOnline: true }
    vi.mocked(getMessageThreads).mockResolvedValue([{
      person: friend,
      lastMessage: null,
      unreadCount: 0,
      updatedAt: '2026-12-12T10:00:00Z',
    }])
    vi.mocked(getConversation).mockResolvedValue([])
    vi.mocked(sendChatMessage).mockImplementation(async (_token, input) => ({
      id: 'message-1',
      sender: {
        userId: authTokens.userId,
        username: authTokens.username,
        hasAvatar: false,
        isOnline: true,
      },
      recipient: friend,
      kind: input.kind,
      song: null,
      artist: null,
      album: null,
      albumArtist: null,
      albumCoverUrl: null,
      albumUrl: null,
      playlistId: null,
      playlistName: null,
      playlistSongCount: null,
      text: input.text ?? null,
      createdAt: '2026-12-12T10:01:00Z',
      isRead: false,
    }))
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Messages' }))
    fireEvent.click(await screen.findByRole('button', { name: /mara/ }))

    const composer = await screen.findByLabelText('Write a message')
    fireEvent.change(composer, { target: { value: 'Salut!' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))

    await waitFor(() => expect(sendChatMessage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ recipientUserId: 'friend-id', kind: 'text', text: 'Salut!' }),
    ))
    expect((await screen.findAllByText('Salut!')).length).toBeGreaterThan(0)
  })

  it('opens the chat partner profile from the conversation header', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const friend = { userId: 'friend-id', username: 'mara', hasAvatar: false, isOnline: true }
    vi.mocked(getMessageThreads).mockResolvedValue([{
      person: friend,
      lastMessage: null,
      unreadCount: 0,
      updatedAt: '2026-12-12T10:00:00Z',
    }])
    vi.mocked(getConversation).mockResolvedValue([])
    vi.mocked(getUserProfile).mockResolvedValue({
      userId: 'friend-id',
      username: 'mara',
      role: 'user',
      createdAt: '2026-01-05T12:00:00Z',
      lastSeenAt: '2026-12-12T10:00:00Z',
      isOnline: true,
      hasAvatar: false,
      currentSong: null,
      playlistCount: 0,
      likedSongCount: 0,
      playCount: 0,
      playlists: [],
      recentPlays: [],
      favoriteArtists: [],
    })
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Messages' }))
    fireEvent.click(await screen.findByRole('button', { name: /mara/ }))
    fireEvent.click(await screen.findByRole('button', { name: "Open mara's profile" }))

    const dialog = await screen.findByRole('dialog', { name: 'mara' })
    expect(within(dialog).getByText(/Joined/)).toBeTruthy()
    await waitFor(() => {
      expect(getUserProfile).toHaveBeenCalledWith(authTokens.accessToken, 'friend-id')
    })
  })

  it('shares a song with a friend from its context menu', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    const friend = {
      userId: 'friend-id',
      username: 'mara',
      role: 'user' as const,
      hasAvatar: false,
      isOnline: true,
    }
    vi.mocked(searchUsers).mockResolvedValue([friend])
    vi.mocked(sendChatMessage).mockResolvedValue({
      id: 'message-1',
      sender: {
        userId: authTokens.userId,
        username: authTokens.username,
        hasAvatar: false,
        isOnline: true,
      },
      recipient: { userId: friend.userId, username: friend.username, hasAvatar: false, isOnline: true },
      kind: 'song',
      song: songs[0]!,
      artist: null,
      album: null,
      albumArtist: null,
      albumCoverUrl: null,
      albumUrl: null,
      playlistId: null,
      playlistName: null,
      playlistSongCount: null,
      text: 'listen',
      createdAt: '2026-12-12T10:01:00Z',
      isRead: false,
    })
    render(<App />)
    openLibrary()

    fireEvent.contextMenu((await screen.findByText('First Train')).closest('article') as HTMLElement)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Send to a friend' }))

    const dialog = await screen.findByRole('dialog', { name: 'Send to a friend' })
    fireEvent.change(within(dialog).getByLabelText('Search friends'), {
      target: { value: 'mar' },
    })
    fireEvent.click(await within(dialog).findByRole('button', { name: /mara/ }))
    fireEvent.change(within(dialog).getByLabelText('Add a note'), {
      target: { value: 'listen' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Send' }))

    await waitFor(() => expect(sendChatMessage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({
        recipientUserId: 'friend-id',
        kind: 'song',
        songId: 'song-1',
        text: 'listen',
      }),
    ))
  })

  it('sends the same card to several friends at once', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.mocked(searchUsers).mockResolvedValue([
      { userId: 'friend-1', username: 'mara', role: 'user', hasAvatar: false, isOnline: true },
      { userId: 'friend-2', username: 'ana', role: 'user', hasAvatar: false, isOnline: false },
    ])
    vi.mocked(sendChatMessage).mockResolvedValue({
      id: 'message-1',
      sender: {
        userId: authTokens.userId,
        username: authTokens.username,
        hasAvatar: false,
        isOnline: true,
      },
      recipient: { userId: 'friend-1', username: 'mara', hasAvatar: false, isOnline: true },
      kind: 'song',
      song: songs[0]!,
      artist: null,
      album: null,
      albumArtist: null,
      albumCoverUrl: null,
      albumUrl: null,
      playlistId: null,
      playlistName: null,
      playlistSongCount: null,
      text: null,
      createdAt: '2026-12-12T10:01:00Z',
      isRead: false,
    })
    render(<App />)
    openLibrary()

    fireEvent.contextMenu((await screen.findByText('First Train')).closest('article') as HTMLElement)
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Send to a friend' }))

    const dialog = await screen.findByRole('dialog', { name: 'Send to a friend' })
    fireEvent.change(within(dialog).getByLabelText('Search friends'), {
      target: { value: 'mar' },
    })
    fireEvent.click(await within(dialog).findByRole('button', { name: /mara/ }))
    fireEvent.click(await within(dialog).findByRole('button', { name: /ana/ }))

    // Both friends are now chips on the card.
    expect(within(dialog).getByText('mara')).toBeTruthy()
    expect(within(dialog).getByText('ana')).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Send to 2' }))

    await waitFor(() => {
      expect(sendChatMessage).toHaveBeenCalledWith(
        authTokens.accessToken,
        expect.objectContaining({ recipientUserId: 'friend-1', kind: 'song', songId: 'song-1' }),
      )
      expect(sendChatMessage).toHaveBeenCalledWith(
        authTokens.accessToken,
        expect.objectContaining({ recipientUserId: 'friend-2', kind: 'song', songId: 'song-1' }),
      )
    })
  })

  it('saves a shared playlist and adds it to the sidebar at once', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const friend = { userId: 'friend-id', username: 'mara', hasAvatar: false, isOnline: true }
    vi.mocked(getMessageThreads).mockResolvedValue([{
      person: friend,
      lastMessage: null,
      unreadCount: 0,
      updatedAt: '2026-12-12T10:00:00Z',
    }])
    vi.mocked(getConversation).mockResolvedValue([{
      id: 'message-playlist',
      sender: friend,
      recipient: {
        userId: authTokens.userId,
        username: authTokens.username,
        hasAvatar: false,
        isOnline: true,
      },
      kind: 'playlist',
      song: songs[0]!,
      artist: null,
      album: null,
      albumArtist: null,
      albumCoverUrl: null,
      albumUrl: null,
      playlistId: 'playlist-src',
      playlistName: 'Shared mix',
      playlistSongCount: 3,
      text: null,
      createdAt: '2026-12-12T10:00:00Z',
      isRead: true,
    }])
    vi.mocked(copyMessagePlaylist).mockResolvedValue({
      id: 'playlist-copy',
      name: 'Shared mix',
      createdAt: '2026-12-12T10:05:00Z',
      updatedAt: '2026-12-12T10:05:00Z',
      songCount: 3,
      hasCover: false,
    })
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Messages' }))
    fireEvent.click(await screen.findByRole('button', { name: /mara/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Save' }))

    await waitFor(() => expect(copyMessagePlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'message-playlist',
    ))
    expect(await screen.findByText(/Saved .*Shared mix.* to your library/)).toBeTruthy()
    // The sidebar picked up the copy immediately, without a refresh.
    const sidebar = screen.getByRole('group', { name: 'Playlists' })
    expect(within(sidebar).getByText('Shared mix')).toBeTruthy()
  })

  it('likes a song for the signed-in user', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    const likeButton = await screen.findByRole('button', { name: 'Like First Train' })
    fireEvent.click(likeButton)
    expect(likeButton.classList.contains('row-action--like-pop')).toBe(true)

    await waitFor(() => expect(likeSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
  })

  it('keeps the liked state visibly active', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue([songs[0]])
    render(<App />)
    openLibrary()

    const likedButton = await screen.findByRole('button', { name: 'Unlike First Train' })
    expect(likedButton.getAttribute('aria-pressed')).toBe('true')
    expect(likedButton.classList.contains('row-action--liked')).toBe(true)
  })

  it('likes the playing song from the player bar', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    const likeButton = await screen.findByRole('button', { name: 'Like the current song' })
    fireEvent.click(likeButton)
    expect(likeButton.classList.contains('player-control--like-pop')).toBe(true)

    await waitFor(() => expect(likeSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
  })

  it('keeps the player heart in place but disabled until something plays', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    const idleHeart = await screen.findByRole('button', { name: 'Like the current song' })
    expect((idleHeart as HTMLButtonElement).disabled).toBe(true)

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => {
      const heart = screen.getByRole('button', { name: 'Like the current song' }) as HTMLButtonElement
      expect(heart.disabled).toBe(false)
    })
  })

  it('starts a cached song straight from the audio cache', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const originalCreateObjectUrl = URL.createObjectURL
    const originalRevokeObjectUrl = URL.revokeObjectURL
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      value: vi.fn(() => 'blob:cached-song'),
    })
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() })
    restoreUrlMethods = () => {
      if (originalCreateObjectUrl) {
        Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreateObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'createObjectURL')
      }
      if (originalRevokeObjectUrl) {
        Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevokeObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'revokeObjectURL')
      }
    }

    await storeCachedAudio('song-1', new Blob(['audio'], { type: 'audio/mpeg' }))
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => {
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('blob:cached-song')
    })
    // The cached copy starts without a ticket round trip.
    expect(getPlaybackTicket).not.toHaveBeenCalled()
  })

  it('downloads the next songs ahead of the player without a banner', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    const signals: AbortSignal[] = []
    vi.stubGlobal('fetch', vi.fn((_url: RequestInfo | URL, init?: RequestInit) => {
      if (init?.signal) signals.push(init.signal)
      return new Promise<Response>((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () =>
          reject(new DOMException('Aborted', 'AbortError')))
      })
    }))
    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))

    await screen.findByRole('button', { name: 'Play First Train' })
    fireEvent.click(screen.getByRole('button', { name: 'Play all' }))

    await waitFor(() => expect(signals.length).toBeGreaterThan(0))
    // The window is downloaded silently: the player never shows a badge for it.
    expect(screen.queryByText('Preparing next songs')).toBeNull()
  })

  it('scrolls a home shelf sideways when ctrl is held', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: songs.map((song) => ({ song, reason: 'Because you like synths' })),
      recentlyPlayed: [],
    })
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Recommended for you' })
    const row = shelf.querySelector('.shelf__row') as HTMLElement | null
    expect(row).not.toBeNull()
    if (!row) return

    let scrollLeft = 0
    Object.defineProperty(row, 'scrollLeft', {
      configurable: true,
      get: () => scrollLeft,
      set: (value: number) => { scrollLeft = value },
    })

    fireEvent.wheel(row, { deltaY: 120, ctrlKey: true })
    expect(scrollLeft).toBe(120)

    // A plain wheel still belongs to the page.
    fireEvent.wheel(row, { deltaY: 120 })
    expect(scrollLeft).toBe(120)
  })

  it('adds and removes a song from a personal playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: [songs[0]] })
    render(<App />)
    openLibrary()

    const addButton = await screen.findByLabelText('Add First Train to playlist')
    const firstRow = addButton.closest('article')
    if (!firstRow) throw new Error('First Train row was not rendered')
    fireEvent.click(addButton)
    fireEvent.click(within(firstRow).getByRole('menuitem', { name: 'Evening mix' }))
    expect(addSongToPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id, 'song-1', false)

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Remove First Train from Evening mix' }))
    expect(removeSongFromPlaylist).toHaveBeenCalledWith(authTokens.accessToken, playlist.id, 'song-1')
  })

  it('deletes a song from the album sheet context menu', async () => {
    const albumMate: Song = { ...songs[1], album: 'Weekend Synth', artist: 'City Lights' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([songs[0], albumMate])
    vi.mocked(deleteSong).mockResolvedValue()
    render(<App />)
    openLibrary()

    const albumButtons = await screen.findAllByRole('button', { name: 'Open album Weekend Synth' })
    fireEvent.click(albumButtons[0])
    const dialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })

    fireEvent.contextMenu(within(dialog).getByRole('button', { name: 'Play First Train' }))
    const menu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Delete song' }))

    const confirmation = await screen.findByRole('dialog', { name: 'Delete this song?' })
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Delete song' }))

    await waitFor(() => {
      expect(deleteSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1')
      expect(within(dialog).queryByText('First Train')).toBeNull()
    })
  })

  it('hides the delete-from-server action inside a playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: [songs[0]] })
    render(<App />)
    openLibrary()

    expect(await screen.findByLabelText('Delete First Train from library')).toBeTruthy()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))

    expect(await screen.findByRole('button', { name: 'Remove First Train from Evening mix' })).toBeTruthy()
    expect(screen.queryByLabelText('Delete First Train from library')).toBeNull()
  })

  it('uploads and removes a custom playlist cover', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
      hasCover: false,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs: [songs[0]] })
    vi.mocked(uploadPlaylistCover).mockResolvedValue()
    vi.mocked(deletePlaylistCover).mockResolvedValue()
    vi.mocked(getPlaylistCover).mockResolvedValue(null)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))

    expect(await screen.findByRole('button', { name: 'Change playlist cover' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Remove playlist cover' })).toBeNull()

    const file = new File(['cover'], 'cover.png', { type: 'image/png' })
    fireEvent.change(screen.getByLabelText('Playlist cover image'), { target: { files: [file] } })
    await waitFor(() => {
      expect(uploadPlaylistCover).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1', file)
    })

    fireEvent.click(await screen.findByRole('button', { name: 'Remove playlist cover' }))
    await waitFor(() => {
      expect(deletePlaylistCover).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1')
    })
  })

  it('uploads a private liked cover and a shared library cover', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue(songs)
    vi.mocked(getCollectionCoverState).mockResolvedValue({
      library: false,
      libraryUpdatedAt: null,
      liked: false,
      likedUpdatedAt: null,
    })
    vi.mocked(uploadCollectionCover).mockResolvedValue()
    vi.mocked(deleteCollectionCover).mockResolvedValue()
    render(<App />)
    openLibrary()

    // The liked collection is personal: every listener can replace its cover.
    fireEvent.click(screen.getByRole('button', { name: 'Liked songs' }))
    expect(await screen.findByRole('button', { name: 'Change liked songs cover' })).toBeTruthy()
    const likedFile = new File(['liked'], 'liked.png', { type: 'image/png' })
    fireEvent.change(screen.getByLabelText('Liked songs cover image'), {
      target: { files: [likedFile] },
    })
    await waitFor(() => {
      expect(uploadCollectionCover).toHaveBeenCalledWith(
        authTokens.accessToken,
        'liked',
        likedFile,
      )
    })
    fireEvent.click(await screen.findByRole('button', { name: 'Remove liked songs cover' }))
    await waitFor(() => {
      expect(deleteCollectionCover).toHaveBeenCalledWith(authTokens.accessToken, 'liked')
    })

    // The library is shared, so the admin can set a cover everyone sees.
    openLibrary()
    expect(await screen.findByRole('button', { name: 'Change library cover' })).toBeTruthy()
    const libraryFile = new File(['library'], 'library.jpg', { type: 'image/jpeg' })
    fireEvent.change(screen.getByLabelText('Library cover image'), {
      target: { files: [libraryFile] },
    })
    await waitFor(() => {
      expect(uploadCollectionCover).toHaveBeenCalledWith(
        authTokens.accessToken,
        'library',
        libraryFile,
      )
    })
  })

  it('removes the downloaded copy when a playlist is deleted', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    const details = { ...playlist, songs: [songs[0]!] }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue(details)
    vi.mocked(deletePlaylist).mockResolvedValue()
    saveOfflinePlaylist(details, [songs[0]!])
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalled())
    expect(getOfflinePlaylist(playlist.id)).not.toBeNull()

    // jsdom does not toggle <details> from a summary click; open it directly.
    const more = screen.getByLabelText('More playlist actions').closest('details')
    expect(more).toBeTruthy()
    if (more) more.open = true
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Delete playlist' }))

    await waitFor(() => expect(deletePlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, playlist.id))
    await waitFor(() => expect(getOfflinePlaylist(playlist.id)).toBeNull())
  })

  it('closes the row playlist picker on an outside click or a scroll', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    const picker = document.querySelector<HTMLDetailsElement>('.playlist-picker')
    expect(picker).toBeTruthy()
    if (!picker) return

    picker.open = true
    fireEvent.pointerDown(document.body)
    expect(picker.open).toBe(false)

    picker.open = true
    fireEvent.scroll(window)
    expect(picker.open).toBe(false)

    picker.open = true
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(picker.open).toBe(false)
  })

  it('asks before adding a second copy of a song to a playlist', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(addSongToPlaylist)
      .mockRejectedValueOnce(new ApiError('Already in playlist.', 409))
      .mockResolvedValueOnce(undefined)
    render(<App />)
    openLibrary()

    const addButton = await screen.findByLabelText('Add First Train to playlist')
    const firstRow = addButton.closest('article')
    if (!firstRow) throw new Error('First Train row was not rendered')
    fireEvent.click(addButton)
    fireEvent.click(within(firstRow).getByRole('menuitem', { name: 'Evening mix' }))
    expect(await screen.findByRole('dialog')).toBeTruthy()
    expect(screen.getByText(/Add another copy\?/)).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Add another copy' }))

    await waitFor(() => {
      expect(addSongToPlaylist).toHaveBeenNthCalledWith(2, authTokens.accessToken, playlist.id, 'song-1', true)
      expect(screen.queryByRole('dialog')).toBeNull()
    })
  })

  it('cancels the prompt without adding a duplicate copy', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 1,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(addSongToPlaylist).mockRejectedValueOnce(new ApiError('Already in playlist.', 409))
    render(<App />)
    openLibrary()

    const addButton = await screen.findByLabelText('Add First Train to playlist')
    const firstRow = addButton.closest('article')
    if (!firstRow) throw new Error('First Train row was not rendered')
    fireEvent.click(addButton)
    fireEvent.click(within(firstRow).getByRole('menuitem', { name: 'Evening mix' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(addSongToPlaylist).toHaveBeenCalledTimes(1)
  })

  it('edits a song and updates the row', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(updateSong).mockResolvedValue({ ...songs[0], title: 'Last Train', artist: null, metadataEdited: true })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Edit First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Edit song' })
    const save = within(dialog).getByRole('button', { name: 'Save' })
    expect(save.hasAttribute('disabled')).toBe(true)
    fireEvent.change(within(dialog).getByLabelText('Title'), { target: { value: 'Last Train' } })
    fireEvent.change(within(dialog).getByLabelText('Artist'), { target: { value: '' } })
    fireEvent.click(save)

    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Edit song' })).toBeNull())
    expect(updateSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1', {
      title: 'Last Train',
      artist: null,
      album: 'Weekend Synth',
      genre: null,
      year: null,
      country: null,
    })
    expect(screen.getByText('Last Train')).toBeTruthy()
    expect(screen.queryByText('First Train')).toBeNull()
  })

  it('offers the existing album names when editing a song', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Edit First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Edit song' })
    const albumInput = within(dialog).getByLabelText('Album')
    const listId = albumInput.getAttribute('list')
    expect(listId).toBeTruthy()
    const options = Array.from(
      document.getElementById(listId ?? '')?.querySelectorAll('option') ?? [],
    ).map((option) => option.getAttribute('value'))
    expect(options).toEqual(['Weekend Synth'])
  })

  it('shows the server error inside the edit dialog', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(updateSong).mockRejectedValue(new ApiError('Title is too long.', 400))
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Edit First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Edit song' })
    fireEvent.change(within(dialog).getByLabelText('Album'), { target: { value: 'Other' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    expect(await within(dialog).findByText('Title is too long.')).toBeTruthy()
  })

  it('hides admin actions and skips the scan for regular users', async () => {
    localStorage.setItem('jesty-session', JSON.stringify({ ...authTokens, role: 'user' }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.getByRole('button', { name: /Add new songs/ })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Edit First Train' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Delete First Train from library' })).toBeNull()
    expect(scanSongsIfNeeded).not.toHaveBeenCalled()
  })

  it('treats a stored session without a role as a regular user', async () => {
    const { role: _role, ...legacy } = authTokens
    localStorage.setItem('jesty-session', JSON.stringify(legacy))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(refreshTokens).mockResolvedValue({ ...refreshedTokens, role: 'user' })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Edit First Train' })).toBeNull()
    expect(screen.getByRole('button', { name: 'Add new songs' })).toBeTruthy()
  })

  it('upgrades a stored session without a role from the server on load', async () => {
    const { role: _role, ...legacy } = authTokens
    localStorage.setItem('jesty-session', JSON.stringify(legacy))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(refreshTokens).mockResolvedValue({ ...refreshedTokens, role: 'admin' })
    render(<App />)
    openLibrary()

    expect(await screen.findByRole('button', { name: 'Edit First Train' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Add new songs' })).toBeTruthy()
  })

  it('keeps loading the library when the scan is forbidden', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(scanSongsIfNeeded).mockRejectedValue(new ApiError('Forbidden', 403))
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
  })

  it('loads the library without waiting forever for a stuck opening scan', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(scanSongsIfNeeded).mockReturnValue(new Promise(() => {}))
    vi.useFakeTimers()
    render(<App />)
    openLibrary()

    expect(getSongs).not.toHaveBeenCalled()
    await act(async () => {
      vi.advanceTimersByTime(3_000)
    })
    vi.useRealTimers()
    // The pending scan promise must not leak into the tests that follow.
    vi.mocked(scanSongsIfNeeded).mockReset()

    expect(await screen.findByText('First Train')).toBeTruthy()
  })

  it('shows recommendations with their reason on Home and plays them', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [{ song: songs[1], reason: 'Because you like Daft Punk' }],
      recentlyPlayed: [],
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    expect(await screen.findByText('Recommended for you')).toBeTruthy()
    expect(await screen.findByText('Because you like Daft Punk')).toBeTruthy()
    expect(screen.getByText('Recently added')).toBeTruthy()

    const shelf = screen.getByRole('region', { name: 'Recommended for you' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'Play Quiet Orbit' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))
    await waitFor(() => expect(recordPlay).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-2',
      expect.objectContaining({
        source: 'recommendation',
        recommendationReason: 'Because you like Daft Punk',
        recommendationRank: 0,
        device: 'web',
        sessionId: expect.any(String),
      }),
    ))
    expect(screen.getByText('Playing from Recommended for you')).toBeTruthy()
  })

  it('shows what listeners like you play on Home and plays it', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      community: [
        { song: thirdSong, reason: 'Played by listeners with similar taste' },
      ],
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Listeners like you' })
    expect(within(shelf).getByText('Played by listeners with similar taste')).toBeTruthy()

    fireEvent.click(within(shelf).getByRole('button', { name: 'Play Third Rail' }))
    await waitFor(() => expect(getPlaybackTicket)
      .toHaveBeenCalledWith(authTokens.accessToken, 'song-3'))
    expect(screen.getByText('Playing from Listeners like you')).toBeTruthy()
  })

  it('shows a bell for new albums by artists you play', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getReleaseNotifications).mockResolvedValue([
      {
        artist: 'Radiohead',
        album: 'A Moon Shaped Pool',
        releaseDate: '2026-12-01',
        recordType: 'album',
        coverUrl: null,
        url: 'https://deezer.com/album/1',
      },
      {
        artist: 'Cigarettes After Sex',
        album: 'Apocalypse',
        releaseDate: '2026-06-01',
        recordType: 'ep',
        coverUrl: null,
        url: null,
      },
    ])
    render(<App />)

    const bell = await screen.findByRole('button', { name: 'New releases: 2 unread' })
    fireEvent.click(bell)

    const dialog = await screen.findByRole('dialog', { name: 'New releases' })
    expect(within(dialog).getByText('A Moon Shaped Pool')).toBeTruthy()
    expect(within(dialog).getByText(/Radiohead · Album · 1 Dec 2026/)).toBeTruthy()
    expect(within(dialog).getByText(/Cigarettes After Sex · EP · 1 Jun 2026/)).toBeTruthy()
    expect(within(dialog).getByRole('link', { name: 'Open' })).toBeTruthy()

    // Opening the bell is what marks them read, so the badge clears and the
    // shared marker is posted so the other devices clear it too.
    await waitFor(() => expect(screen.queryByRole('button', { name: 'New releases: 2 unread' }))
      .toBeNull())
    expect(markReleaseSeen).toHaveBeenCalledWith(
      authTokens.accessToken,
      new Date().toISOString().slice(0, 10),
    )
  })

  it('lets a listener review and add a playlist from a synced server', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getSharedPlaylists).mockResolvedValue([
      {
        id: 'shared-1',
        name: 'Road trip',
        peerName: 'Studio',
        songCount: 1,
        availableSongCount: 1,
        imported: false,
        localPlaylistId: null,
        dismissed: false,
      },
    ])
    vi.mocked(getSharedPlaylist).mockResolvedValue({
      id: 'shared-1',
      name: 'Road trip',
      peerName: 'Studio',
      songCount: 1,
      availableSongCount: 1,
      imported: false,
      localPlaylistId: null,
      dismissed: false,
      songs: [
        {
          songId: 'song-1',
          title: 'First Train',
          artist: 'City Lights',
          album: 'Weekend Synth',
          durationSeconds: 75,
          available: true,
        },
      ],
    })
    vi.mocked(importSharedPlaylist).mockResolvedValue({
      playlistId: 'playlist-copy',
      name: 'Road trip',
      songCount: 1,
    })
    vi.mocked(getPlaylist).mockResolvedValue({
      id: 'playlist-copy',
      name: 'Road trip',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
      hasCover: false,
      ownerUserId: authTokens.userId,
      ownerUsername: authTokens.username,
      isOwner: true,
      isShared: false,
      isPublic: true,
      songs: [],
    })
    render(<App />)
    openLibrary()

    const bell = await screen.findByRole('button', { name: 'Notifications: 1 new' })
    fireEvent.click(bell)
    fireEvent.click(await screen.findByRole('button', { name: 'Review playlists' }))

    const dialog = await screen.findByRole(
      'dialog',
      { name: 'Playlists from your synced server' },
    )
    // The tracks are visible before the listener decides.
    fireEvent.click(await within(dialog).findByRole('button', { name: /Road trip/ }))
    expect(await within(dialog).findByText('First Train')).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Add to my library' }))

    await waitFor(() => expect(importSharedPlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, 'shared-1'))
    // The copy opens straight away instead of dropping the listener in the library.
    await waitFor(() => expect(getPlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, 'playlist-copy'))
  })

  it('does not badge albums it has already shown', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    // The marker comes from the server, so opening the bell on the phone clears
    // the badge here too.
    vi.mocked(getReleaseSeen).mockResolvedValue({ seenDate: '2026-12-05' })
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getReleaseNotifications).mockResolvedValue([
      { artist: 'A', album: 'Old', releaseDate: '2026-12-01', recordType: 'album', coverUrl: null, url: null },
      { artist: 'B', album: 'New', releaseDate: '2026-12-08', recordType: 'album', coverUrl: null, url: null },
    ])
    render(<App />)

    expect(await screen.findByRole('button', { name: 'New releases: 1 unread' })).toBeTruthy()
  })

  it('asks for one blended Home shelf instead of preset chips', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({ recommended: [], recentlyPlayed: [] })
    render(<App />)

    await waitFor(() => expect(getHome).toHaveBeenCalled())
    // The presets are gone: no chip the listener has to pick before the shelf fills.
    expect(screen.queryByRole('button', { name: 'Rediscover' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Right now' })).toBeNull()
    expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ preset: 'for-you' }),
    )
  })

  it('re-rolls the Home shelf when Refresh picks is pressed', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({ recommended: [], recentlyPlayed: [] })
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Refresh picks' }))

    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ preset: 'for-you' }),
      expect.stringMatching(/\S/),
    ))
  })

  it('adds a swiped row to the queue without playing it', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    vi.mocked(getPlaybackTicket).mockClear()

    const row = screen.getByText('Quiet Orbit').closest('.song-row')
    expect(row).toBeTruthy()
    fireEvent.pointerDown(row as Element, {
      pointerId: 1, pointerType: 'mouse', button: 0, clientX: 100, clientY: 100,
    })
    fireEvent.pointerMove(row as Element, {
      pointerId: 1, pointerType: 'mouse', clientX: 190, clientY: 100,
    })
    fireEvent.pointerUp(row as Element, {
      pointerId: 1, pointerType: 'mouse', clientX: 190, clientY: 100,
    })

    // The swipe queued the track; it did not start it.
    expect(getPlaybackTicket).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Open now playing: First Train' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText('Quiet Orbit')).toBeTruthy()
  })

  it('records More like this and Not for me for a recommendation', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [{ song: songs[1], reason: 'Because you like Daft Punk' }],
      recentlyPlayed: [],
    })
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'More like Quiet Orbit' }))
    await waitFor(() => expect(sendRecommendationFeedback).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-2',
      'more',
    ))

    fireEvent.click(screen.getByRole('button', { name: 'Not for me: Quiet Orbit' }))
    await waitFor(() => expect(sendRecommendationFeedback).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      'song-2',
      'less',
    ))
    // The rejected track leaves the shelf immediately.
    const shelf = screen.getByRole('region', { name: 'Recommended for you' })
    await waitFor(() => expect(within(shelf).queryByRole('button', { name: 'Play Quiet Orbit' })).toBeNull())
    expect(screen.getByText('Got it — less like this.')).toBeTruthy()
  })

  it('queues a Home card from its more menu', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [{ song: songs[1], reason: 'Because you like Daft Punk' }],
      recentlyPlayed: [],
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    // Home cards used to only play; the more menu adds the same queue actions the
    // library rows already have.
    const shelf = await screen.findByRole('region', { name: 'Recommended for you' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'More actions for Quiet Orbit' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: /Add to queue/ }))

    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(
      authTokens.accessToken,
      'song-2',
    ))
    expect(screen.getByText('Playing from Queue')).toBeTruthy()
  })

  it('opens an album from Home and plays the whole album from the dialog', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      recommendedAlbums: [{
        album: 'Weekend Synth',
        artist: 'City Lights',
        coverSongId: 'song-1',
        reason: 'Because you like synths',
        songs,
      }],
    })
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Albums for you' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'Open album Weekend Synth' }))

    // The card opens the album instead of starting playback right away.
    const dialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })
    expect(within(dialog).getByText('Because you like synths')).toBeTruthy()
    expect(getPlaybackTicket).not.toHaveBeenCalled()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Play Quiet Orbit' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-2'))
    // The queue is the whole album, but the source names the shelf it came from.
    expect(await screen.findByText('Playing from Albums for you')).toBeTruthy()

    // Like the queue panel, the album stays open and marks the playing track.
    expect(screen.getByRole('dialog', { name: 'Weekend Synth' })).toBeTruthy()
    expect(
      within(dialog).getByRole('button', { name: 'Play Quiet Orbit' }).getAttribute('aria-current'),
    ).toBe('true')

    fireEvent.click(within(dialog).getByRole('button', { name: 'Close album' }))
    expect(screen.queryByRole('dialog', { name: 'Weekend Synth' })).toBeNull()
  })

  it('shares an album from its Home shelf context menu', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      recommendedAlbums: [{
        album: 'Weekend Synth',
        artist: 'City Lights',
        coverSongId: 'song-1',
        reason: 'Because you like synths',
        songs,
      }],
    })
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Albums for you' })
    fireEvent.contextMenu(within(shelf).getByRole('button', { name: 'Open album Weekend Synth' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Send to a friend' }))

    const dialog = await screen.findByRole('dialog', { name: 'Send to a friend' })
    expect(within(dialog).getByText('Weekend Synth')).toBeTruthy()
    expect(within(dialog).getByText('City Lights')).toBeTruthy()
  })

  it('opens the artist from an album card on Home', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      recommendedAlbums: [{
        album: 'Weekend Synth',
        artist: 'City Lights',
        coverSongId: 'song-1',
        reason: 'Because you like synths',
        songs,
      }],
    })
    vi.mocked(getArtist).mockResolvedValue({
      name: 'City Lights',
      pictureUrl: null,
      deezerUrl: null,
      fans: null,
      albums: [],
    })
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Albums for you' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'City Lights' }))
    await screen.findByRole('dialog', { name: 'City Lights' })
    expect(getArtist).toHaveBeenCalledWith(authTokens.accessToken, 'City Lights')
  })

  it('lists every version on the album even when the artist or punctuation differs', async () => {
    const singleVersion: Song = {
      ...songs[1],
      album: 'Weekend-Synth',
      artist: 'Some Upload Channel',
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([songs[0], singleVersion])
    render(<App />)
    openLibrary()

    const albumButtons = await screen.findAllByRole('button', { name: 'Open album Weekend Synth' })
    fireEvent.click(albumButtons[0])

    const dialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })
    expect(within(dialog).getByText('First Train')).toBeTruthy()
    expect(within(dialog).getByText('Quiet Orbit')).toBeTruthy()
  })

  it('opens the album from a library album column', async () => {
    const albumMate: Song = { ...thirdSong, album: 'Weekend Synth', artist: 'City Lights' }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([songs[0], albumMate])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)
    openLibrary()

    const albumButtons = await screen.findAllByRole('button', { name: 'Open album Weekend Synth' })
    fireEvent.click(albumButtons[0])

    const dialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })
    expect(within(dialog).getByText('First Train')).toBeTruthy()
    expect(within(dialog).getByText('Third Rail')).toBeTruthy()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Play Third Rail' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-3'))
    expect(await screen.findByText('Playing from Your library')).toBeTruthy()
    // Like the queue panel, the album stays open and marks the playing track.
    expect(screen.getByRole('dialog', { name: 'Weekend Synth' })).toBeTruthy()
    expect(
      within(dialog).getByRole('button', { name: 'Play Third Rail' }).getAttribute('aria-current'),
    ).toBe('true')
  })

  it('names the Liked collection as the playback source', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLikedSongs).mockResolvedValue([songs[0]])
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: /^Liked songs/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Play First Train' }))
    await waitFor(() => expect(getPlaybackTicket).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))
    expect(screen.getByText('Playing from Liked songs')).toBeTruthy()
  })

  it('opens the song menu with a long press and can open the album', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    const title = await screen.findByText('First Train')
    const row = title.closest('article')
    expect(row).toBeTruthy()

    vi.useFakeTimers()
    fireEvent.touchStart(row as HTMLElement, { touches: [{ clientX: 32, clientY: 180 }] })
    act(() => {
      vi.advanceTimersByTime(500)
    })
    vi.useRealTimers()

    const menu = await screen.findByRole('menu')
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Open album' }))
    const dialog = await screen.findByRole('dialog', { name: 'Weekend Synth' })
    expect(within(dialog).getByText('First Train')).toBeTruthy()
  })

  it('opens the song menu with a long press on a Home card', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [{ song: songs[0]!, reason: 'Because you like synths' }],
      recentlyPlayed: [],
    })
    vi.mocked(getPlaylists).mockResolvedValue([{
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
    }])
    render(<App />)

    const card = await screen.findByRole('button', { name: 'Play First Train' })
    vi.useFakeTimers()
    fireEvent.touchStart(card, { touches: [{ clientX: 32, clientY: 180 }] })
    act(() => {
      vi.advanceTimersByTime(500)
    })
    vi.useRealTimers()

    const menu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    expect(within(menu).getByRole('menuitem', { name: 'Like' })).toBeTruthy()
    expect(within(menu).getByRole('menuitem', { name: 'Add to playlist' })).toBeTruthy()
  })

  it('opens the song menu from the row menu button', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'More actions for First Train' }))
    const menu = await screen.findByRole('menu')
    expect(within(menu).getByRole('menuitem', { name: 'Play next' })).toBeTruthy()
    expect(within(menu).getByRole('menuitem', { name: 'Open album' })).toBeTruthy()
  })

  it('opens a similar-songs list from the song menu', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getSimilarSongs).mockResolvedValue([
      { song: songs[1], reason: 'Similar sound' },
    ])
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'More actions for First Train' }))
    const menu = await screen.findByRole('menu')
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Similar songs' }))

    const dialog = await screen.findByRole('dialog', { name: 'Similar to First Train' })
    expect(await within(dialog).findByText('Quiet Orbit')).toBeTruthy()
    expect(within(dialog).getByText('Similar sound')).toBeTruthy()
    expect(getSimilarSongs).toHaveBeenCalledWith(authTokens.accessToken, 'song-1', 20)
  })

  it('likes and adds a song to a playlist from its context menu', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 0,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(addSongToPlaylist).mockResolvedValue()
    vi.mocked(likeSong).mockResolvedValue()
    vi.mocked(getLikedSongs).mockResolvedValue([])
    render(<App />)
    openLibrary()

    await screen.findByText('First Train')
    const row = () => {
      const title = screen.getAllByText('First Train').find((node) => node.closest('article'))
      return title?.closest('article') as HTMLElement
    }
    fireEvent.contextMenu(row())
    const menu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    fireEvent.click(within(menu).getByRole('menuitem', { name: 'Like' }))
    await waitFor(() => expect(likeSong).toHaveBeenCalledWith(authTokens.accessToken, 'song-1'))

    fireEvent.contextMenu(row())
    const secondMenu = await screen.findByRole('menu', { name: 'Actions for First Train' })
    fireEvent.click(within(secondMenu).getByRole('menuitem', { name: 'Add to playlist' }))
    fireEvent.click(within(secondMenu).getByRole('menuitem', { name: /Evening mix/ }))
    await waitFor(() => expect(addSongToPlaylist)
      .toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1', 'song-1', false))
  })

  it('sends the year and mood filters to Home', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      genres: ['Romanian trap', 'Rock'],
      yearMin: 2000,
      yearMax: 2024,
      analyzedSongs: 4,
    })
    render(<App />)

    fireEvent.click(await screen.findByRole('button', { name: 'Filters' }))
    const from = await screen.findByLabelText('From')
    fireEvent.change(from, { target: { value: '2020' } })
    fireEvent.blur(from)
    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ yearFrom: 2020 }),
    ))

    fireEvent.click(screen.getByRole('checkbox', { name: 'Mood' }))
    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ energy: 0.5, valence: 0.5 }),
    ))

    fireEvent.click(screen.getByRole('combobox', { name: 'Genre' }))
    fireEvent.click(screen.getByRole('option', { name: 'Rock' }))
    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ genre: 'Rock' }),
    ))
    // Picking an option must not close the whole filter panel.
    expect(screen.getByRole('button', { name: 'Reset all' })).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Reset all' }))
    await waitFor(() => expect(getHome).toHaveBeenLastCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ preset: 'for-you', yearFrom: null, energy: null, valence: null, genre: null }),
    ))

    fireEvent.keyDown(window, { key: 'Escape' })
    expect(screen.queryByLabelText('From')).toBeNull()
  })

  it('keeps the fine filters hidden behind the Filters button', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    render(<App />)

    expect(await screen.findByRole('button', { name: 'Filters' })).toBeTruthy()
    expect(screen.queryByLabelText('From')).toBeNull()
    expect(screen.queryByRole('checkbox', { name: 'Hide recent' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Filters' }))
    expect(await screen.findByLabelText('From')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Reset all' })).toHaveProperty('disabled', true)
  })

  it('crossfades the next track in a second deck over the end of the current one', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    localStorage.setItem('jesty-playback-settings', JSON.stringify({
      normalizeLoudness: false,
      crossfadeSeconds: 6,
    }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))

    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const decks = Array.from(document.querySelectorAll('audio'))
    const first = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-1/stream')
    if (!first) throw new Error('Current deck was not rendered')
    // The upcoming track is prefetched into the idle deck before the boundary.
    await waitFor(() => expect(decks.some((deck) =>
      deck.getAttribute('src') === '/api/songs/song-2/stream')).toBe(true))
    const second = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-2/stream')
    if (!second) throw new Error('Next deck was not preloaded')

    Object.defineProperty(first, 'duration', { configurable: true, value: 100 })
    Object.defineProperty(first, 'paused', { configurable: true, value: false })
    const initialVolume = first.volume
    fireEvent.loadedMetadata(first)
    first.currentTime = 95
    fireEvent.timeUpdate(first)

    // The incoming deck only fades in once it is actually playing.
    fireEvent.playing(second)
    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-2/stream'))
    await waitFor(() => {
      expect(second!.volume).toBeGreaterThan(0)
      expect(first.volume).toBeLessThan(initialVolume)
    })
    // Both decks overlap: the old track is still loaded while the next plays.
    expect(first.getAttribute('src')).toBe('/api/songs/song-1/stream')

    // Pausing during the overlap stops the fade and keeps the active track audible.
    fireEvent.pause(second)
    expect(second.volume).toBeGreaterThan(0)
    expect(first.getAttribute('src')).toBeNull()
  })

  it('defers the crossfade while the seek bar is scrubbed near the end', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    localStorage.setItem('jesty-playback-settings', JSON.stringify({
      normalizeLoudness: false,
      crossfadeSeconds: 6,
    }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))

    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const decks = Array.from(document.querySelectorAll('audio'))
    await waitFor(() => expect(decks.some((deck) =>
      deck.getAttribute('src') === '/api/songs/song-2/stream')).toBe(true))
    const first = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-1/stream')
    const second = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-2/stream')
    if (!first || !second) throw new Error('Decks were not prepared')
    Object.defineProperty(first, 'duration', { configurable: true, value: 100 })
    Object.defineProperty(first, 'paused', { configurable: true, value: false })
    fireEvent.loadedMetadata(first)

    const seek = screen.getByRole('slider', { name: 'Playback position' })
    fireEvent.change(seek, { target: { value: '95' } })
    expect(first.currentTime).toBe(95)
    fireEvent.seeked(first)
    fireEvent.timeUpdate(first)
    await new Promise((resolve) => setTimeout(resolve, 80))
    // The next track must not burst in while the listener is still scrubbing.
    expect(play.mock.contexts).not.toContain(second)

    await waitFor(() => expect(play.mock.contexts).toContain(second), { timeout: 1_500 })
  })

  it('seeking during a crossfade stops the old deck and restores the active volume', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    localStorage.setItem('jesty-playback-settings', JSON.stringify({
      normalizeLoudness: false,
      crossfadeSeconds: 6,
    }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))

    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const decks = Array.from(document.querySelectorAll('audio'))
    await waitFor(() => expect(decks.some((deck) =>
      deck.getAttribute('src') === '/api/songs/song-2/stream')).toBe(true))
    const first = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-1/stream')
    const second = decks.find((deck) => deck.getAttribute('src') === '/api/songs/song-2/stream')
    if (!first || !second) throw new Error('Decks were not prepared')
    Object.defineProperty(first, 'duration', { configurable: true, value: 100 })
    Object.defineProperty(first, 'paused', { configurable: true, value: false })
    fireEvent.loadedMetadata(first)
    first.currentTime = 97
    fireEvent.timeUpdate(first)
    await waitFor(() => expect(play.mock.contexts).toContain(second))
    fireEvent.playing(second)
    await waitFor(() => expect(screen.getByLabelText('Audio player')).toBe(second))
    await waitFor(() => expect(second.volume).toBeGreaterThan(0))

    Object.defineProperty(second, 'duration', { configurable: true, value: 100 })
    Object.defineProperty(second, 'paused', { configurable: true, value: false })
    fireEvent.loadedMetadata(second)
    const seek = screen.getByRole('slider', { name: 'Playback position' })
    fireEvent.change(seek, { target: { value: '12' } })
    expect(second.currentTime).toBe(12)
    expect(first.getAttribute('src')).toBeNull()
    await waitFor(() => expect(second.volume).toBeCloseTo(1, 1))
  })

  it('reuses the prepared next track and its ticket when skipping', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    localStorage.setItem('jesty-playback-settings', JSON.stringify({
      normalizeLoudness: false,
      crossfadeSeconds: 6,
    }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new DOMException('Aborted', 'AbortError'))))
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))

    await waitFor(() =>
      expect(screen.getByLabelText('Audio player').getAttribute('src')).toBe('/api/songs/song-1/stream'))
    const decks = Array.from(document.querySelectorAll('audio'))
    await waitFor(() => expect(decks.some((deck) =>
      deck.getAttribute('src') === '/api/songs/song-2/stream')).toBe(true))
    const preparedDeck = decks.find((deck) =>
      deck.getAttribute('src') === '/api/songs/song-2/stream')
    if (!preparedDeck) throw new Error('Next deck was not prepared')
    const ticketsBefore = vi.mocked(getPlaybackTicket).mock.calls
      .filter(([, songId]) => songId === 'song-2').length

    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))

    await waitFor(() => expect(screen.getByLabelText('Audio player')).toBe(preparedDeck))
    expect(preparedDeck.getAttribute('src')).toBe('/api/songs/song-2/stream')
    expect(vi.mocked(getPlaybackTicket).mock.calls
      .filter(([, songId]) => songId === 'song-2').length).toBe(ticketsBefore)
  })

  it('fetches a fresh ticket when the prepared blob URL was evicted', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    localStorage.setItem('jesty-playback-settings', JSON.stringify({
      normalizeLoudness: false,
      crossfadeSeconds: 6,
    }))
    vi.mocked(getSongs).mockResolvedValue(songs)
    mockPlaylist(songs)
    vi.mocked(getPlaybackTicket).mockImplementation(async (_token, songId) => ({
      streamUrl: `/api/songs/${songId}/stream`,
      expiresAt: '2099-12-02T15:00:00Z',
    }))
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue()
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {})
    const originalCreateObjectUrl = URL.createObjectURL
    const originalRevokeObjectUrl = URL.revokeObjectURL
    let counter = 0
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      value: vi.fn(() => `blob:cached-${++counter}`),
    })
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() })
    restoreUrlMethods = () => {
      if (originalCreateObjectUrl) {
        Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreateObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'createObjectURL')
      }
      if (originalRevokeObjectUrl) {
        Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevokeObjectUrl })
      } else {
        Reflect.deleteProperty(URL, 'revokeObjectURL')
      }
    }
    await storeCachedAudio('song-2', new Blob(['audio'], { type: 'audio/mpeg' }))
    render(<App />)
    await openPlaylist('Evening mix', songs[0]!)
    fireEvent.click(await screen.findByRole('button', { name: 'Play all' }))

    await waitFor(() => expect(screen.getByLabelText('Audio player').getAttribute('src'))
      .toBe('/api/songs/song-1/stream'))
    const decks = Array.from(document.querySelectorAll('audio'))
    await waitFor(() => expect(decks.some((deck) =>
      (deck.getAttribute('src') ?? '').startsWith('blob:'))).toBe(true))

    // Evicting the cache revokes the blob URL the standby deck still holds.
    clearAudioCache()
    fireEvent.click(screen.getByRole('button', { name: 'Next song' }))

    await waitFor(() => expect(screen.getByLabelText('Audio player').getAttribute('src'))
      .toBe('/api/songs/song-2/stream'))
    expect(vi.mocked(getPlaybackTicket).mock.calls
      .filter(([, songId]) => songId === 'song-2').length).toBeGreaterThan(0)
  })

  it('shows playlist shelves on Home and opens the chosen collection', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-1',
      name: 'Evening mix',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 2,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getSmartPlaylists).mockResolvedValue([{
      id: 'top-rated',
      name: 'Top rated',
      description: 'Songs you gave four or five stars.',
      songCount: 2,
    }])
    vi.mocked(getSmartPlaylist).mockResolvedValue({
      id: 'top-rated',
      name: 'Top rated',
      description: 'Songs you gave four or five stars.',
      songCount: 2,
      songs,
    })
    render(<App />)

    const yourShelf = await screen.findByRole('region', { name: 'Your playlists' })
    expect(within(yourShelf).getByText('Evening mix')).toBeTruthy()
    fireEvent.click(within(yourShelf).getByRole('button', { name: 'Open playlist Evening mix' }))
    await waitFor(() => expect(getPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'playlist-1'))

    openLibrary()
    fireEvent.click(screen.getByRole('button', { name: /^Home/ }))
    const smartShelf = await screen.findByRole('region', { name: 'Smart playlists' })
    fireEvent.click(within(smartShelf).getByRole('button', { name: 'Open smart playlist Top rated' }))
    await waitFor(() => expect(getSmartPlaylist).toHaveBeenCalledWith(authTokens.accessToken, 'top-rated'))
  })

  it('loads a private saved playlist cover from the own playlist endpoint', async () => {
    const playlist: PlaylistSummary = {
      id: 'playlist-private',
      name: 'da',
      createdAt: '2026-12-01T12:00:00Z',
      updatedAt: '2026-12-01T12:00:00Z',
      songCount: 181,
      hasCover: true,
      ownerUserId: authTokens.userId,
      ownerUsername: authTokens.username,
      isOwner: true,
      isShared: false,
      isPublic: false,
    }
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getPlaylists).mockResolvedValue([playlist])
    vi.mocked(getPlaylist).mockResolvedValue({ ...playlist, songs })
    vi.mocked(getPlaylistCover).mockResolvedValue(null)
    vi.mocked(getUserPlaylistCover).mockClear()
    render(<App />)

    await screen.findByRole('region', { name: 'Your playlists' })
    await waitFor(() => expect(getPlaylistCover).toHaveBeenCalledWith(
      authTokens.accessToken,
      'playlist-private',
      expect.anything(),
    ))
    expect(getUserPlaylistCover).not.toHaveBeenCalled()
  })

  it('does not block the library when Home fails to load', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockRejectedValue(new Error('Home is unavailable.'))
    render(<App />)

    expect(await screen.findByText('Home is unavailable.')).toBeTruthy()
    expect(screen.queryByText('Recommended for you')).toBeNull()
    openLibrary()
    expect(await screen.findByText('First Train')).toBeTruthy()
  })

  it('asks a new listener to pick their taste and saves it', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getTasteProfile).mockResolvedValue({
      configured: false,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [{ id: 'latino', label: 'Latino', songCount: 1 }],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    })
    vi.mocked(updateTasteProfile).mockResolvedValue({
      configured: true,
      genres: ['pop'],
      origins: [],
      artists: ['City Lights'],
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [{ id: 'latino', label: 'Latino', songCount: 1 }],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    })
    render(<App />)

    const dialog = await screen.findByRole(
      'dialog',
      { name: 'Pick what you want to hear' },
      { timeout: 3000 },
    )
    fireEvent.click(within(dialog).getByRole('checkbox', { name: /Pop/ }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }))
    expect(within(dialog).getByRole('checkbox', { name: /Latino/ })).toBeTruthy()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Back' }))
    expect((within(dialog).getByRole('checkbox', { name: /Pop/ }) as HTMLInputElement).checked).toBe(true)
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(dialog).getByRole('checkbox', { name: /City Lights/ }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save and start listening' }))

    await waitFor(() => expect(updateTasteProfile).toHaveBeenCalledWith(
      authTokens.accessToken,
      { genres: ['pop'], origins: [], artists: ['City Lights'] },
    ))
    await waitFor(() => expect(screen.queryByRole(
      'dialog',
      { name: 'Pick what you want to hear' },
    )).toBeNull())
  })

  it('skips taste onboarding with everything welcome', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getTasteProfile).mockResolvedValue({
      configured: false,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    })
    vi.mocked(updateTasteProfile).mockResolvedValue({
      configured: true,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    })
    render(<App />)

    const dialog = await screen.findByRole(
      'dialog',
      { name: 'Pick what you want to hear' },
      { timeout: 3000 },
    )
    fireEvent.click(within(dialog).getByRole('button', { name: 'Skip — show everything' }))

    await waitFor(() => expect(updateTasteProfile).toHaveBeenCalledWith(
      authTokens.accessToken,
      { genres: [], origins: [], artists: [] },
    ))
  })

  it('does not show taste onboarding on an empty server', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue([])
    vi.mocked(getTasteProfile).mockResolvedValue({
      configured: false,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [],
      availableOrigins: [],
      availableArtists: [],
    })
    render(<App />)

    await waitFor(() => expect(getTasteProfile).toHaveBeenCalled())
    // Let the boot splash finish before checking the picker stays hidden.
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 1100))
    })
    expect(screen.queryByRole('dialog', { name: 'Pick what you want to hear' })).toBeNull()
  })

  it('lets a listener edit their taste from the profile page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const facets = {
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [{ id: 'latino', label: 'Latino', songCount: 1 }],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    }
    vi.mocked(getTasteProfile).mockResolvedValue({
      configured: true,
      genres: [],
      origins: [],
      artists: [],
      ...facets,
    })
    vi.mocked(updateTasteProfile).mockResolvedValue({
      configured: true,
      genres: ['pop'],
      origins: ['latino'],
      artists: [],
      ...facets,
    })
    render(<App />)
    openLibrary()

    fireEvent.click(screen.getByRole('button', { name: 'Open profile' }))
    expect(await screen.findByRole('heading', { name: 'Profile' })).toBeTruthy()
    expect(await screen.findByText('Everything is welcome right now.')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Edit taste' }))

    const dialog = await screen.findByRole('dialog', { name: 'Your taste' })
    fireEvent.click(within(dialog).getByRole('checkbox', { name: /Pop/ }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(dialog).getByRole('checkbox', { name: /Latino/ }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save taste' }))

    await waitFor(() => expect(updateTasteProfile).toHaveBeenCalledWith(
      authTokens.accessToken,
      { genres: ['pop'], origins: ['latino'], artists: [] },
    ))
    expect(await screen.findByText('Your taste is updated. Recommendations follow it now.'))
      .toBeTruthy()
  })

  it('creates a custom smart playlist from the sidebar', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const builtin = {
      id: 'never-played',
      name: 'Never played',
      description: 'Songs you have not played yet.',
      songCount: 2,
    }
    const created = {
      id: 'custom-1',
      name: 'Sunday morning',
      description: '',
      songCount: 1,
      custom: true,
      rules: {
        genres: ['pop'],
        origins: [],
        artists: [],
        yearFrom: null,
        yearTo: null,
        minRating: null,
        likedOnly: false,
        unplayedOnly: false,
        sort: 'newest' as const,
      },
    }
    vi.mocked(getSmartPlaylists).mockResolvedValue([builtin])
    vi.mocked(getTasteProfile).mockResolvedValue({
      configured: true,
      genres: [],
      origins: [],
      artists: [],
      availableGenres: [{ id: 'pop', label: 'Pop', songCount: 2 }],
      availableOrigins: [],
      availableArtists: [{ name: 'City Lights', songCount: 1 }],
    })
    vi.mocked(createSmartPlaylist).mockImplementation(async () => {
      vi.mocked(getSmartPlaylists).mockResolvedValue([builtin, created])
      return { ...created, songs }
    })
    vi.mocked(getSmartPlaylist).mockResolvedValue({ ...created, songs })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'New smart playlist' }))
    const dialog = await screen.findByRole('dialog', { name: 'New smart playlist' })
    fireEvent.change(within(dialog).getByLabelText('Name'), {
      target: { value: 'Sunday morning' },
    })
    fireEvent.click(await within(dialog).findByRole('checkbox', { name: /Pop/ }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Create smart playlist' }))

    await waitFor(() => expect(createSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'Sunday morning',
      {
        genres: ['pop'],
        origins: [],
        artists: [],
        yearFrom: null,
        yearTo: null,
        minRating: null,
        likedOnly: false,
        unplayedOnly: false,
        sort: 'newest',
      },
    ))
    await waitFor(() => expect(getSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'custom-1',
    ))
  })

  it('edits and deletes a custom smart playlist', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    const rules = {
      genres: ['pop'],
      origins: [],
      artists: [],
      yearFrom: 2000,
      yearTo: null,
      minRating: 4,
      likedOnly: true,
      unplayedOnly: false,
      sort: 'rating' as const,
    }
    const custom = {
      id: 'custom-1',
      name: 'Sunday morning',
      description: '',
      songCount: 1,
      custom: true,
      rules,
    }
    vi.mocked(getSmartPlaylists).mockResolvedValue([custom])
    vi.mocked(getSmartPlaylist).mockResolvedValue({ ...custom, songs })
    vi.mocked(updateSmartPlaylist).mockResolvedValue({
      ...custom,
      name: 'Sunday chill',
      songs,
    })
    vi.mocked(deleteSmartPlaylist).mockResolvedValue(undefined)
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Sunday morning/ }))
    await waitFor(() => expect(getSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'custom-1',
    ))
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }))

    let dialog = await screen.findByRole('dialog', { name: 'Edit smart playlist' })
    fireEvent.change(within(dialog).getByLabelText('Name'), {
      target: { value: 'Sunday chill' },
    })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save changes' }))

    await waitFor(() => expect(updateSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'custom-1',
      'Sunday chill',
      rules,
    ))

    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    dialog = await screen.findByRole('dialog', { name: 'Edit smart playlist' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Delete' }))

    await waitFor(() => expect(deleteSmartPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'custom-1',
    ))
  })

  it('collapses and restores the smart playlists sidebar section', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getSmartPlaylists).mockResolvedValue([{
      id: 'never-played',
      name: 'Never played',
      description: 'Songs you have not played yet.',
      songCount: 2,
    }])
    render(<App />)
    openLibrary()

    expect(await screen.findByRole('group', { name: 'Smart playlists' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Hide smart playlists' }))
    expect(screen.queryByRole('group', { name: 'Smart playlists' })).toBeNull()
    expect(localStorage.getItem('jesty-smart-playlists-hidden')).toBe('true')

    fireEvent.click(screen.getByRole('button', { name: 'Show smart playlists' }))
    expect(await screen.findByRole('group', { name: 'Smart playlists' })).toBeTruthy()
    expect(localStorage.getItem('jesty-smart-playlists-hidden')).toBe('false')
  })

  it('shows Daily mixes on Home and opens a mix', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getHome).mockResolvedValue({
      recommended: [],
      recentlyPlayed: [],
      dailyMixes: [{
        id: 'mix-pop',
        title: 'Pop mix',
        subtitle: 'Pop',
        songs,
      }],
    })
    render(<App />)

    const shelf = await screen.findByRole('region', { name: 'Daily mixes' })
    fireEvent.click(within(shelf).getByRole('button', { name: 'Open Pop mix' }))
    expect(await screen.findByRole('dialog', { name: 'Pop mix' })).toBeTruthy()
  })

  it('asks for a narrower search when more songs matched than were returned', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 100,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    vi.mocked(getSongsPage).mockResolvedValue({
      songs: [],
      total: 100,
      page: 1,
      pageSize: 60,
      hasMore: true,
    })
    vi.mocked(searchLibrary).mockResolvedValue({
      ...emptySearchResponse('city'),
      songs: [songs[0]!],
      hasMoreSongs: true,
    })
    render(<App />)
    openLibrary()

    fireEvent.change(screen.getByLabelText('Search your library and accounts'), {
      target: { value: 'city' },
    })
    expect(await screen.findByText('Showing the best 1 match — refine your search')).toBeTruthy()
  })

  it('drops cached search results after a song is edited', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    vi.mocked(getSongsPage).mockResolvedValue({
      songs,
      total: 2,
      page: 1,
      pageSize: 60,
      hasMore: false,
    })
    const updated: Song = { ...songs[0]!, title: 'Last Train' }
    vi.mocked(updateSong).mockResolvedValue(updated)
    vi.mocked(searchLibrary)
      .mockResolvedValueOnce({ ...emptySearchResponse('first'), songs: [songs[0]!] })
      .mockResolvedValue({ ...emptySearchResponse('first'), songs: [updated] })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.change(screen.getByLabelText('Search your library and accounts'), {
      target: { value: 'first' },
    })
    expect(await screen.findByText('Showing the best 1 match')).toBeTruthy()
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(1))

    fireEvent.click(await screen.findByRole('button', { name: 'Edit First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Edit song' })
    fireEvent.change(within(dialog).getByLabelText('Title'), { target: { value: 'Last Train' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(searchLibrary).toHaveBeenCalledTimes(2))
    expect(screen.getByText('Last Train')).toBeTruthy()
  })

  it('pages and searches a large library on the server', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 3,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.page === 2) {
        return { songs: [thirdSong], total: 3, page: 2, pageSize: 60, hasMore: false }
      }
      return { songs, total: 3, page: 1, pageSize: 60, hasMore: true }
    })
    vi.mocked(searchLibrary).mockResolvedValue({
      ...emptySearchResponse('third'),
      songs: [thirdSong],
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    expect(getSongs).not.toHaveBeenCalled()
    await waitFor(() => expect(getSongsPage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ page: 1, pageSize: 60, sort: 'title', direction: 'asc' }),
    ))
    expect(screen.getByText('Showing 1–2 of 3 songs')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Load more songs' }))
    expect(await screen.findByText('Third Rail')).toBeTruthy()
    expect(screen.getByText('Showing 1–3 of 3 songs')).toBeTruthy()

    fireEvent.change(screen.getByLabelText('Search your library and accounts'), {
      target: { value: 'third' },
    })
    await waitFor(() => expect(searchLibrary).toHaveBeenCalledWith(
      authTokens.accessToken,
      'third',
      { limit: 50, signal: expect.any(AbortSignal) },
    ))
    expect(await screen.findByText('Showing the best 1 match')).toBeTruthy()
    expect(screen.getByText('Third Rail')).toBeTruthy()
    expect(screen.queryByText('First Train')).toBeNull()
    expect(getSongsPage).not.toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ q: 'third' }),
    )
  })

  it('opens a paged artist with the artist filter and loads every page', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    const guestTrack: Song = {
      ...songs[1],
      id: 'song-guest',
      title: 'Guest Track',
      artist: 'City Lights feat. Soft Circuits',
    }
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.artist === 'City Lights') {
        if (query.page === 2) {
          return { songs: [guestTrack], total: 2, page: 2, pageSize: 200, hasMore: false }
        }
        return { songs: [songs[0]], total: 2, page: 1, pageSize: 200, hasMore: true }
      }
      return { songs, total: songs.length, page: 1, pageSize: 60, hasMore: false }
    })
    render(<App />)
    openLibrary()

    expect(await screen.findByText('First Train')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'City Lights' }))
    const dialog = await screen.findByRole('dialog', { name: 'City Lights' })
    await waitFor(() => expect(getSongsPage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ artist: 'City Lights', page: 1 }),
    ))
    await waitFor(() => expect(getSongsPage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ artist: 'City Lights', page: 2 }),
    ))
    expect(await within(dialog).findByRole('button', { name: 'Play Guest Track' })).toBeTruthy()
    expect(getSongsPage).not.toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ q: 'City Lights' }),
    )
  })

  it('loads add-song candidates page by page in a paged library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 101,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    mockPlaylist([])
    const firstPage: Song[] = Array.from({ length: 100 }, (_, index) => ({
      ...songs[0],
      id: `paged-${index}`,
      title: `Track ${String(index + 1).padStart(3, '0')}`,
      filePath: `/music/paged/${index}.wav`,
    }))
    const secondPage: Song = {
      ...songs[0],
      id: 'paged-100',
      title: 'Track 101',
      filePath: '/music/paged/100.wav',
    }
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.page === 2) {
        return { songs: [secondPage], total: 101, page: 2, pageSize: 100, hasMore: false }
      }
      return { songs: firstPage, total: 101, page: 1, pageSize: 100, hasMore: true }
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Add song' }))
    const dialog = await screen.findByRole('dialog', { name: 'Add songs to Evening mix' })
    expect(await within(dialog).findByRole('checkbox', { name: 'Select Track 001' })).toBeTruthy()
    expect(within(dialog).queryByRole('checkbox', { name: 'Select Track 101' })).toBeNull()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Show 40 more' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Show 20 more' }))

    expect(await within(dialog).findByRole('checkbox', { name: 'Select Track 101' })).toBeTruthy()
    await waitFor(() => expect(getSongsPage).toHaveBeenCalledWith(
      authTokens.accessToken,
      expect.objectContaining({ page: 2, pageSize: 100 }),
    ))
  })

  it('keeps add-song selections from earlier searches in a paged library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    mockPlaylist([])
    vi.mocked(addSongToPlaylist).mockResolvedValue()
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.q === 'first') {
        return { songs: [songs[0]], total: 1, page: 1, pageSize: 100, hasMore: false }
      }
      if (query?.q === 'quiet') {
        return { songs: [songs[1]], total: 1, page: 1, pageSize: 100, hasMore: false }
      }
      return { songs, total: songs.length, page: 1, pageSize: 100, hasMore: false }
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: /Evening mix/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Add song' }))
    const dialog = await screen.findByRole('dialog', { name: 'Add songs to Evening mix' })
    const search = within(dialog).getByLabelText('Search songs to add')

    fireEvent.change(search, { target: { value: 'first' } })
    fireEvent.click(await within(dialog).findByRole('checkbox', { name: 'Select First Train' }))
    fireEvent.change(search, { target: { value: 'quiet' } })
    fireEvent.click(await within(dialog).findByRole('checkbox', { name: 'Select Quiet Orbit' }))
    expect(within(dialog).getByRole('button', { name: 'Add 2 songs' })).toBeTruthy()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Add 2 songs' }))

    await waitFor(() => {
      expect(addSongToPlaylist).toHaveBeenNthCalledWith(1, authTokens.accessToken, 'playlist-1', 'song-1')
      expect(addSongToPlaylist).toHaveBeenNthCalledWith(2, authTokens.accessToken, 'playlist-1', 'song-2')
    })
  })

  it('stops retrying a failed paged load-more until the user asks again', async () => {
    type ObserverCallback = (entries: { isIntersecting: boolean }[]) => void
    const observers: { callback: ObserverCallback; observed: Element[] }[] = []
    vi.stubGlobal('IntersectionObserver', class {
      callback: ObserverCallback
      observed: Element[] = []
      constructor(callback: ObserverCallback) {
        this.callback = callback
        observers.push(this)
      }
      observe(target: Element) {
        this.observed.push(target)
      }
      unobserve(target: Element) {
        this.observed = this.observed.filter((item) => item !== target)
      }
      disconnect() {
        this.observed = []
      }
    })
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 120,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    let pageTwoCalls = 0
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.page === 2) {
        pageTwoCalls += 1
        if (pageTwoCalls === 1) throw new Error('Network down')
        return { songs: [thirdSong], total: 3, page: 2, pageSize: 60, hasMore: false }
      }
      return { songs, total: 3, page: 1, pageSize: 60, hasMore: true }
    })
    try {
      render(<App />)
      openLibrary()

      expect(await screen.findByText('First Train')).toBeTruthy()
      const loadMoreButton = screen.getByRole('button', { name: 'Load more songs' })
      let sentinelObserver: { callback: ObserverCallback; observed: Element[] } | undefined
      await waitFor(() => {
        sentinelObserver = observers.find((observer) => observer.observed.includes(loadMoreButton))
        expect(sentinelObserver).toBeDefined()
      })

      act(() => sentinelObserver?.callback([{ isIntersecting: true }]))
      expect(await screen.findByText('Network down')).toBeTruthy()
      await new Promise((resolve) => setTimeout(resolve, 120))
      expect(pageTwoCalls).toBe(1)

      fireEvent.click(screen.getByRole('button', { name: 'Load more songs' }))
      expect(await screen.findByText('Third Rail')).toBeTruthy()
      expect(pageTwoCalls).toBe(2)
    } finally {
      vi.unstubAllGlobals()
    }
  })

  it('loads album suggestions for the artist in a paged library', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getLibraryMeta).mockResolvedValue({
      songCount: 2,
      libraryVersion: 'v1',
      searchMode: 'paged',
      threshold: 2,
    })
    const artistAlbums: Song[] = [
      songs[0],
      { ...songs[0], id: 'song-x', title: 'Late Train', album: 'Night Drive' },
    ]
    vi.mocked(getSongsPage).mockImplementation(async (_token, query) => {
      if (query?.artist === 'City Lights') {
        return { songs: artistAlbums, total: 2, page: 1, pageSize: 200, hasMore: false }
      }
      return { songs, total: songs.length, page: 1, pageSize: 60, hasMore: false }
    })
    render(<App />)
    openLibrary()

    fireEvent.click(await screen.findByRole('button', { name: 'Edit First Train' }))
    const dialog = await screen.findByRole('dialog', { name: 'Edit song' })
    const albumInput = within(dialog).getByLabelText('Album')
    const listId = albumInput.getAttribute('list')
    await waitFor(() => {
      const options = Array.from(
        document.getElementById(listId ?? '')?.querySelectorAll('option') ?? [],
      ).map((option) => option.getAttribute('value'))
      expect(options).toEqual(expect.arrayContaining(['Weekend Synth', 'Night Drive']))
    })
  })

  it('shows matching accounts ahead of matching artists in the search bar and opens the artist dialog', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    vi.mocked(searchLibrary).mockResolvedValue({
      ...emptySearchResponse('City'),
      accounts: [
        {
          userId: 'user-city',
          username: 'City Lights',
          role: 'user',
          hasAvatar: false,
          isOnline: true,
        },
      ],
      artists: [
        {
          name: 'City Lights',
          songCount: 4,
          coverSongId: songs[0].id,
          pictureUrl: 'https://cdn-images.dzcdn.net/city-lights.jpg',
          popularity: 0,
        },
      ],
    })
    render(<App />)
    openLibrary()

    const searchInput = await screen.findByPlaceholderText(/Search/i)
    fireEvent.focus(searchInput)
    fireEvent.change(searchInput, { target: { value: 'City' } })

    const listbox = await screen.findByRole('listbox', { name: 'Accounts and artists' })
    const options = within(listbox).getAllByRole('option')
    expect(options).toHaveLength(2)
    expect(options.length).toBe(2)
    expect(options[0].textContent).toContain('Account')
    expect(options[1].textContent).toContain('Artist · 4 songs')
    expect(options[1].querySelector('img')?.getAttribute('src'))
      .toBe('https://cdn-images.dzcdn.net/city-lights.jpg')

    expect(searchLibrary).toHaveBeenCalledWith('access-token', 'City', {
      limit: 50,
      signal: expect.any(AbortSignal),
    })
    fireEvent.click(options[1])
    expect(await screen.findByRole('dialog', { name: 'City Lights' })).toBeTruthy()
  })

  it('drops a synced playlist from the sidebar after it is added', async () => {
    localStorage.setItem('jesty-session', JSON.stringify(authTokens))
    vi.mocked(getSongs).mockResolvedValue(songs)
    let imported = false
    vi.mocked(getSharedPlaylists).mockImplementation(async () => [{
      id: 'shared-1',
      name: 'Road trip',
      peerName: 'Studio',
      songCount: 1,
      availableSongCount: 1,
      imported,
      localPlaylistId: imported ? 'playlist-copy' : null,
      dismissed: false,
    }])
    vi.mocked(getSharedPlaylist).mockResolvedValue({
      id: 'shared-1',
      name: 'Road trip',
      peerName: 'Studio',
      songCount: 1,
      availableSongCount: 1,
      imported: false,
      localPlaylistId: null,
      dismissed: false,
      songs: [{
        songId: 'song-1',
        title: 'First Train',
        artist: 'City Lights',
        album: 'Weekend Synth',
        durationSeconds: 75,
        available: true,
      }],
    })
    vi.mocked(importSharedPlaylist).mockImplementation(async () => {
      imported = true
      return { playlistId: 'playlist-copy', name: 'Road trip', songCount: 1 }
    })
    render(<App />)
    openLibrary()

    const synced = await screen.findByRole('group', { name: 'From your synced server' })
    expect(within(synced).getByText('Road trip')).toBeTruthy()
    fireEvent.click(within(synced).getByRole('button', { name: /Road trip/ }))

    fireEvent.click(await screen.findByRole('button', { name: 'Add to my library' }))
    await waitFor(() => expect(importSharedPlaylist).toHaveBeenCalledWith(
      authTokens.accessToken,
      'shared-1',
    ))
    await waitFor(() => expect(screen.queryByRole(
      'group',
      { name: 'From your synced server' },
    )).toBeNull())
  })
})
