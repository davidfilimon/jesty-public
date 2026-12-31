import { act, renderHook, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  createParty,
  getCurrentParty,
  getParty,
  joinParty,
  leaveParty,
  setPartyHostOnlyAudio,
  updatePartyPlayback,
  type AuthTokens,
  type PartyState,
  type Song,
} from './api'
import { useParty } from './useParty'
import { getPartyClientId } from './clientId'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    createParty: vi.fn(),
    getCurrentParty: vi.fn().mockResolvedValue(null),
    getParty: vi.fn(),
    joinParty: vi.fn(),
    leaveParty: vi.fn().mockResolvedValue(undefined),
    setPartyHostOnlyAudio: vi.fn(),
    updatePartyPlayback: vi.fn(),
  }
})

const tokens: AuthTokens = {
  userId: 'user-id',
  username: 'david',
  accessToken: 'access-token',
  accessTokenExpiresAt: '2026-12-02T15:00:00Z',
  refreshToken: 'refresh-token',
  refreshTokenExpiresAt: '2027-01-01T00:00:00Z',
  role: 'admin',
}

const hostedParty: PartyState = {
  id: 'party-1',
  code: 'ABC123',
  hostUserId: tokens.userId,
  hostUsername: tokens.username,
  hostClientId: getPartyClientId(),
  members: [{
    userId: tokens.userId,
    username: tokens.username,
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
  commands: [],
  updatedAt: '2026-12-01T12:00:00Z',
}

const guestParty: PartyState = {
  ...hostedParty,
  hostUserId: 'friend-id',
  hostUsername: 'ana',
  hostClientId: 'friend-client',
}

function renderParty() {
  return renderHook(() => useParty({
    tokens,
    withAccessToken: (action) => action(tokens.accessToken),
    songLookup: () => undefined,
    getSnapshot: () => ({
      songId: null,
      queue: [],
      queueIndex: 0,
      queueName: '',
      positionSeconds: 0,
      isPlaying: false,
    }),
    onFollow: () => undefined,
    onApplyRequest: () => true,
    onApplyCommand: () => undefined,
  }))
}

afterEach(() => {
  vi.clearAllMocks()
  vi.mocked(getParty).mockReset()
  vi.mocked(setPartyHostOnlyAudio).mockReset()
  vi.mocked(updatePartyPlayback).mockReset()
  vi.mocked(getCurrentParty).mockResolvedValue(null)
  vi.mocked(leaveParty).mockResolvedValue(undefined)
  sessionStorage.clear()
  localStorage.clear()
})

describe('useParty leave', () => {
  it('leaves a party hosted by this client', async () => {
    vi.mocked(createParty).mockResolvedValue(hostedParty)
    vi.mocked(getParty).mockResolvedValue(hostedParty)
    vi.mocked(leaveParty).mockResolvedValue(undefined)

    const { result } = renderParty()

    await act(async () => {
      await result.current.host()
    })
    expect(result.current.party?.id).toBe('party-1')

    await act(async () => {
      await result.current.leave()
    })

    expect(leaveParty).toHaveBeenCalledWith(tokens.accessToken, 'party-1')
    expect(result.current.party).toBeNull()
    expect(result.current.notice).toBe('Party ended.')
  })

  it('leaves a guest party', async () => {
    vi.mocked(joinParty).mockResolvedValue(guestParty)
    vi.mocked(getParty).mockResolvedValue(guestParty)

    const { result } = renderParty()

    await act(async () => {
      await result.current.join('ABC123')
    })
    expect(result.current.party?.id).toBe('party-1')

    await act(async () => {
      await result.current.leave()
    })

    expect(leaveParty).toHaveBeenCalledWith(tokens.accessToken, 'party-1')
    expect(result.current.party).toBeNull()
    expect(result.current.notice).toBe('You left the party.')
  })

  it('does not let an in-flight poll resurrect a party after leaving', async () => {
    vi.stubGlobal('sessionStorage', sessionStorage)
    let resolvePoll: ((value: PartyState) => void) | null = null
    vi.mocked(joinParty).mockResolvedValue(guestParty)
    vi.mocked(getParty).mockImplementation(() => new Promise<PartyState>((resolve) => {
      resolvePoll = resolve
    }))

    const { result } = renderParty()

    await act(async () => {
      await result.current.join('ABC123')
    })
    expect(result.current.party?.id).toBe('party-1')
    await waitFor(() => expect(getParty).toHaveBeenCalled())

    await act(async () => {
      await result.current.leave()
    })
    expect(result.current.party).toBeNull()

    await act(async () => {
      resolvePoll?.(guestParty)
      await Promise.resolve()
    })

    expect(result.current.party).toBeNull()
  })

  it('waits for an in-flight leave before joining another party', async () => {
    vi.mocked(joinParty).mockResolvedValue(guestParty)
    vi.mocked(getParty).mockResolvedValue(guestParty)
    const { result } = renderParty()
    await act(async () => {
      await result.current.join('ABC123')
    })
    vi.mocked(joinParty).mockClear()
    let finishLeave: () => void = () => undefined
    vi.mocked(leaveParty).mockImplementation(() => new Promise<void>((resolve) => {
      finishLeave = resolve
    }))

    let leaving: Promise<void> = Promise.resolve()
    await act(async () => {
      leaving = result.current.leave()
      await Promise.resolve()
    })
    expect(result.current.party).toBeNull()

    await act(async () => {
      const joining = result.current.join('XYZ789')
      await Promise.resolve()
      expect(joinParty).not.toHaveBeenCalled()
      finishLeave()
      await Promise.all([leaving, joining])
    })
    expect(joinParty).toHaveBeenCalledWith(tokens.accessToken, 'XYZ789')
    expect(result.current.party?.id).toBe('party-1')
  })

  it('resolves missing songs for a guest with a paged library', async () => {
    const song: Song = {
      id: 'song-paged',
      title: 'Paged Track',
      artist: 'City Lights',
      album: null,
      filePath: '/music/paged.mp3',
      format: 'mp3',
      durationSeconds: 90,
      sizeBytes: 1200,
      modifiedAt: '2026-12-01T12:00:00Z',
      indexedAt: '2026-12-02T12:00:00Z',
    }
    const playing: PartyState = {
      ...guestParty,
      songId: song.id,
      queue: [song.id],
      queueIndex: 0,
      isPlaying: true,
    }
    const loadSong = vi.fn().mockResolvedValue(song)
    const onFollow = vi.fn()
    vi.mocked(joinParty).mockResolvedValue(playing)
    vi.mocked(getParty).mockResolvedValue(playing)
    const { result } = renderHook(() => useParty({
      tokens,
      withAccessToken: (action) => action(tokens.accessToken),
      songLookup: () => undefined,
      loadSong,
      getSnapshot: () => ({
        songId: null,
        queue: [],
        queueIndex: 0,
        queueName: '',
        positionSeconds: 0,
        isPlaying: false,
      }),
      onFollow,
      onApplyRequest: () => true,
      onApplyCommand: () => undefined,
    }))

    await act(async () => {
      await result.current.join('ABC123')
    })

    await waitFor(() => expect(onFollow).toHaveBeenCalled())
    expect(loadSong).toHaveBeenCalledWith('song-paged')
    expect(onFollow).toHaveBeenCalledWith(expect.objectContaining({
      song,
      queue: [song],
      index: 0,
      isPlaying: true,
    }))
  })

  it('lets the host keep audio on their own device', async () => {
    const updated: PartyState = { ...hostedParty, hostOnlyAudio: true }
    vi.mocked(createParty).mockResolvedValue(hostedParty)
    vi.mocked(getParty).mockResolvedValue(updated)
    vi.mocked(updatePartyPlayback).mockResolvedValue(updated)
    vi.mocked(setPartyHostOnlyAudio).mockResolvedValue(updated)

    const { result } = renderParty()
    await act(async () => {
      await result.current.host()
    })
    await act(async () => {
      await result.current.setHostOnlyAudio(true)
    })

    expect(setPartyHostOnlyAudio).toHaveBeenCalledWith(tokens.accessToken, 'party-1', true)
    expect(result.current.party?.hostOnlyAudio).toBe(true)
  })

  it('sends the leave for an own-account party hosted by another client and keeps it suppressed after reload', async () => {
    const otherHostParty: PartyState = { ...hostedParty, hostClientId: 'another-client' }
    vi.mocked(getCurrentParty).mockResolvedValue(otherHostParty)
    vi.mocked(getParty).mockResolvedValue(otherHostParty)
    const first = renderParty()

    await waitFor(() => expect(first.result.current.party?.id).toBe('party-1'))
    await act(async () => {
      await first.result.current.leave()
    })
    // The server keeps the party alive when that host is active; the DELETE lets
    // it end a stale host's zombie party instead.
    expect(leaveParty).toHaveBeenCalledWith(tokens.accessToken, 'party-1')
    expect(first.result.current.party).toBeNull()
    expect(first.result.current.notice).toBe('Stopped following the party.')
    first.unmount()

    const callsBefore = vi.mocked(getCurrentParty).mock.calls.length
    const second = renderParty()
    await waitFor(() => {
      expect(vi.mocked(getCurrentParty).mock.calls.length).toBeGreaterThan(callsBefore)
    })
    await act(async () => {
      await Promise.resolve()
    })
    expect(second.result.current.party).toBeNull()
  })
})
