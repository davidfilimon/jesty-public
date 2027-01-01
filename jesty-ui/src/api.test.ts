import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  acknowledgePartyCommand,
  deleteSong,
  getHome,
  getSongCover,
  recordListened,
  recordPlay,
  refreshTokens,
  rememberAuthTokens,
  requestPartyCommand,
  scanSongsIfNeeded,
  searchLibrary,
  startAudioAnalysis,
  updateSong,
} from './api'

afterEach(() => {
  rememberAuthTokens(null)
  vi.unstubAllGlobals()
})

describe('song artwork and deletion API', () => {
  it('fetches embedded artwork with the current access token', async () => {
    const cover = new Blob(['cover'], { type: 'image/jpeg' })
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      blob: () => Promise.resolve(cover),
    })
    vi.stubGlobal('fetch', fetchMock)
    const signal = new AbortController().signal

    await expect(getSongCover('access-token', 'song-id', signal)).resolves.toBe(cover)

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-id/cover', {
      headers: { Authorization: 'Bearer access-token' },
      signal,
    })
  })

  it('deletes a song using the authenticated DELETE endpoint', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await expect(deleteSong('access-token', 'song-id')).resolves.toBeUndefined()

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-id', {
      headers: { Authorization: 'Bearer access-token' },
      method: 'DELETE',
    })
  })

  it('scans for external file changes with the current access token', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: () => Promise.resolve({
        discoveredCount: 1,
        addedCount: 0,
        updatedCount: 0,
        removedCount: 1,
      }),
    })
    vi.stubGlobal('fetch', fetchMock)

    await expect(scanSongsIfNeeded('access-token')).resolves.toEqual({
      discoveredCount: 1,
      addedCount: 0,
      updatedCount: 0,
      removedCount: 1,
    })

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/scan?ifCountChanged=true', {
      headers: { Authorization: 'Bearer access-token' },
      method: 'POST',
    })
  })

  it('updates a song with a PUT request', async () => {
    const song = { id: 'song-id', title: 'New', artist: null, album: null }
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve(song) })
    vi.stubGlobal('fetch', fetchMock)

    await expect(updateSong('access-token', 'song-id', { title: 'New', artist: null, album: null }))
      .resolves.toEqual(song)

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-id', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer access-token' },
      body: JSON.stringify({ title: 'New', artist: null, album: null }),
    })
  })

  it('records a play with a POST request', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await expect(recordPlay('access-token', 'song-id')).resolves.toBeUndefined()

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-id/played', {
      headers: { Authorization: 'Bearer access-token' },
      method: 'POST',
    })
  })

  it('loads the home shelves', async () => {
    const home = { recommended: [], recentlyPlayed: [] }
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve(home) })
    vi.stubGlobal('fetch', fetchMock)

    await expect(getHome('access-token')).resolves.toEqual(home)

    expect(fetchMock).toHaveBeenCalledWith('/api/home', {
      headers: { Authorization: 'Bearer access-token' },
    })
  })

  it('sends the refresh nonce when the listener asks for another selection', async () => {
    const home = { recommended: [], recentlyPlayed: [] }
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve(home) })
    vi.stubGlobal('fetch', fetchMock)

    await getHome('access-token', undefined, 'nonce-1')

    expect(fetchMock).toHaveBeenCalledWith('/api/home?refresh=nonce-1', {
      headers: { Authorization: 'Bearer access-token' },
    })
  })

  it('shares one refresh request between simultaneous callers', async () => {
    const tokens = {
      userId: 'user-id',
      username: 'david',
      accessToken: 'new-access-token',
      accessTokenExpiresAt: '2026-12-05T12:00:00Z',
      refreshToken: 'new-refresh-token',
      refreshTokenExpiresAt: '2027-03-05T12:00:00Z',
      role: 'user',
    }
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: () => Promise.resolve(tokens),
    })
    vi.stubGlobal('fetch', fetchMock)

    const [first, second] = await Promise.all([
      refreshTokens('shared-refresh-token'),
      refreshTokens('shared-refresh-token'),
    ])

    // Replaying a rotated token would end the session, so both callers share one request.
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(first).toEqual(tokens)
    expect(second).toEqual(tokens)
  })

  it('returns the current pair instead of replaying a rotated token', async () => {
    const current = {
      userId: 'user-id',
      username: 'david',
      accessToken: 'current-access-token',
      accessTokenExpiresAt: '2026-12-05T12:00:00Z',
      refreshToken: 'current-refresh-token',
      refreshTokenExpiresAt: '2027-03-05T12:00:00Z',
      role: 'user' as const,
    }
    rememberAuthTokens(current)
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)

    // A screen that still holds the previous refresh token must not rotate again:
    // replaying it after the grace window signs every device out.
    await expect(refreshTokens('stale-refresh-token')).resolves.toEqual(current)
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('adopts a pair another screen rotated while this request was in flight', async () => {
    let answer: (value: unknown) => void = () => undefined
    const fetchMock = vi.fn()
      .mockReturnValue(new Promise((resolve) => { answer = resolve }))
    vi.stubGlobal('fetch', fetchMock)

    const pending = refreshTokens('stale-refresh-token')
    const rotated = {
      userId: 'user-id',
      username: 'david',
      accessToken: 'rotated-access-token',
      accessTokenExpiresAt: '2026-12-05T12:00:00Z',
      refreshToken: 'rotated-refresh-token',
      refreshTokenExpiresAt: '2027-03-05T12:00:00Z',
      role: 'user' as const,
    }
    // Another tab stores its pair first; our own replay is refused afterwards.
    rememberAuthTokens(rotated)
    answer({ ok: false, status: 401, text: () => Promise.resolve('') })

    await expect(pending).resolves.toEqual(rotated)
  })

  it('sends where a play started when the caller knows', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await recordPlay('access-token', 'song-1', {
      sessionId: 'session-1',
      source: 'recommendation',
      recommendationReason: 'Because you like Daft Punk',
      recommendationRank: 2,
      device: 'desktop',
    })

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-1/played', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer access-token' },
      body: JSON.stringify({
        sessionId: 'session-1',
        source: 'recommendation',
        recommendationReason: 'Because you like Daft Punk',
        recommendationRank: 2,
        device: 'desktop',
      }),
    })
  })

  it('keeps the plain play call when there is no context', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await recordPlay('access-token', 'song-1')

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-1/played', {
      method: 'POST',
      headers: { Authorization: 'Bearer access-token' },
    })
  })

  it('reports how much of the track was heard', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', fetchMock)

    await recordListened('access-token', 'song-1', {
      sessionId: 'session-1',
      listenedSeconds: 42,
      completed: true,
      skipped: false,
    })

    expect(fetchMock).toHaveBeenCalledWith('/api/songs/song-1/listened', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer access-token' },
      body: JSON.stringify({
        sessionId: 'session-1',
        listenedSeconds: 42,
        completed: true,
        skipped: false,
      }),
    })
  })

  it('sends a party transport command and acknowledges it as the host', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: () => Promise.resolve({}),
    })
    vi.stubGlobal('fetch', fetchMock)

    await requestPartyCommand('access-token', 'party-1', { action: 'next', songId: 'song-1' })

    expect(fetchMock).toHaveBeenCalledWith('/api/parties/party-1/commands', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer access-token' },
      body: JSON.stringify({ action: 'next', songId: 'song-1' }),
    })

    await acknowledgePartyCommand('access-token', 'party-1', 'command-1')

    expect(fetchMock).toHaveBeenCalledWith('/api/parties/party-1/commands/command-1/ack', {
      method: 'POST',
      headers: {
        Authorization: 'Bearer access-token',
        'X-Jesty-Party-Client': expect.any(String),
      },
    })
  })
})

describe('unified search API', () => {
  it('encodes the query and only adds limit and liked when asked', async () => {
    const result = {
      query: 'a b',
      topResult: null,
      songs: [],
      hasMoreSongs: false,
      artists: [],
      albums: [],
      accounts: [],
    }
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: () => Promise.resolve(result),
    })
    vi.stubGlobal('fetch', fetchMock)

    await expect(searchLibrary('access-token', 'a b')).resolves.toEqual(result)
    expect(fetchMock).toHaveBeenLastCalledWith('/api/search?q=a%20b', {
      headers: { Authorization: 'Bearer access-token' },
    })

    await searchLibrary('access-token', 'kendrick', { limit: 10, likedOnly: true })
    expect(fetchMock).toHaveBeenLastCalledWith('/api/search?q=kendrick&limit=10&liked=true', {
      headers: { Authorization: 'Bearer access-token' },
    })
  })

  it('forwards an abort signal and rethrows abort errors untouched', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: () => Promise.resolve({}),
    })
    vi.stubGlobal('fetch', fetchMock)
    const signal = new AbortController().signal

    await searchLibrary('access-token', 'kendrick', { signal })
    expect(fetchMock).toHaveBeenLastCalledWith('/api/search?q=kendrick', {
      headers: { Authorization: 'Bearer access-token' },
      signal,
    })

    const abortError = new DOMException('Aborted', 'AbortError')
    fetchMock.mockRejectedValueOnce(abortError)
    await expect(searchLibrary('access-token', 'kendrick')).rejects.toBe(abortError)
  })
})

describe('audio analysis starts', () => {
  it('hands back the running job when a second start is refused', async () => {
    const running = {
      running: true,
      processed: 54,
      total: 3722,
      analyzed: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      ok: false,
      status: 409,
      text: () => Promise.resolve(JSON.stringify({
        error: 'An audio analysis is already running.',
        status: running,
      })),
    }))

    await expect(startAudioAnalysis('access-token')).resolves.toEqual(running)
  })
})
