import { beforeEach, describe, expect, it } from 'vitest'
import {
  clearPendingPlays,
  forgetPendingPlays,
  pendingPlays,
  queuePendingPlay,
} from './pendingPlays'

describe('pending listening log', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('keeps a failed write scoped to its account and server', () => {
    queuePendingPlay('http://server', 'user-1', {
      kind: 'play',
      songId: 'song-1',
      start: { sessionId: 'session-1', source: 'playlist' },
    })
    queuePendingPlay('http://server', 'user-2', { kind: 'play', songId: 'song-2' })

    const mine = pendingPlays('http://server', 'user-1')

    expect(mine).toHaveLength(1)
    expect(mine[0]).toMatchObject({ kind: 'play', songId: 'song-1' })
    expect(pendingPlays('http://other', 'user-1')).toHaveLength(0)
  })

  it('forgets only the entries the server accepted', () => {
    queuePendingPlay('http://server', 'user-1', {
      kind: 'listened',
      songId: 'song-1',
      result: { listenedSeconds: 10, completed: false, skipped: true },
    })
    queuePendingPlay('http://server', 'user-1', { kind: 'play', songId: 'song-2' })

    const [accepted] = pendingPlays('http://server', 'user-1')
    forgetPendingPlays([accepted.id])

    expect(pendingPlays('http://server', 'user-1').map((entry) => entry.songId)).toEqual(['song-2'])
  })

  it('keeps the writes in order so a play is replayed before its result', () => {
    queuePendingPlay('http://server', 'user-1', { kind: 'play', songId: 'song-1' })
    queuePendingPlay('http://server', 'user-1', {
      kind: 'listened',
      songId: 'song-1',
      result: { listenedSeconds: 40, completed: true, skipped: false },
    })

    expect(pendingPlays('http://server', 'user-1').map((entry) => entry.kind))
      .toEqual(['play', 'listened'])
  })

  it('drops the oldest writes so a long offline stretch cannot fill storage', () => {
    for (let index = 0; index < 520; index += 1) {
      queuePendingPlay('http://server', 'user-1', { kind: 'play', songId: `song-${index}` })
    }

    const entries = pendingPlays('http://server', 'user-1')

    expect(entries).toHaveLength(500)
    expect(entries[0].songId).toBe('song-20')
    expect(entries.at(-1)?.songId).toBe('song-519')
  })

  it('clears every queued write', () => {
    queuePendingPlay('http://server', 'user-1', { kind: 'play', songId: 'song-1' })
    clearPendingPlays()

    expect(pendingPlays('http://server', 'user-1')).toHaveLength(0)
  })
})
