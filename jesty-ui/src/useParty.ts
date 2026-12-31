import { useCallback, useEffect, useRef, useState } from 'react'
import { getPartyClientId } from './clientId'
import {
  ApiError,
  acknowledgePartyCommand,
  acknowledgePartyRequest,
  createParty,
  getCurrentParty,
  getParty,
  joinParty,
  leaveParty,
  requestPartyCommand,
  requestPartySong,
  setPartyHostOnlyAudio,
  updatePartyPlayback,
  type AuthTokens,
  type PartyCommandInfo,
  type PartyCommandInput,
  type PartyPlaybackState,
  type PartyRadioDjInfo,
  type PartySongMode,
  type PartyState,
  type Song,
  type WithAccessToken,
} from './api'

export interface PartyFollow {
  song: Song
  queue: Song[]
  index: number
  name: string
  position: number
  isPlaying: boolean
  /** Host Radio DJ clip currently speaking, if any. */
  radioDj: PartyRadioDjInfo | null
  /** True when only the host's device should output sound. */
  hostOnlyAudio: boolean
  /** Client clock when the host's snapshot was received, for extrapolating. */
  receivedAt: number
}

interface PartyOptions {
  tokens: AuthTokens
  withAccessToken: WithAccessToken
  songLookup: (songId: string) => Song | undefined
  /** Fetches a song the client does not have in memory (paged libraries). */
  loadSong?: (songId: string) => Promise<Song | undefined>
  getSnapshot: () => PartyPlaybackState
  onFollow: (follow: PartyFollow) => void
  /** True when the host's client actually added the requested song. */
  onApplyRequest: (song: Song, mode: PartySongMode) => boolean
  /** Applies a transport change a member asked for on the host's player. */
  onApplyCommand: (command: PartyCommandInfo) => void
}

const POLL_MS = 500
// After a guest sends a command the host needs a tick to apply it. Poll quickly
// for a few seconds so the guest notices the change as soon as it lands instead
// of waiting for a whole interval on top of the host's own poll.
const FAST_POLL_MS = 200
const FAST_POLL_WINDOW_MS = 4_000
const PUBLISH_MS = 1_000
// Network latency is estimated from request round trips. The host adds the
// upload leg to the position it publishes and guests add the download leg when
// they extrapolate, so the audio stays aligned instead of trailing by a full
// round trip between the two listeners.
const MAX_LATENCY_COMPENSATION_MS = 1_500

const leftPartyKey = (userId: string) => `jesty-left-party-${userId}`

function readLeftPartyId(userId: string): string | null {
  try {
    return localStorage.getItem(leftPartyKey(userId))
  } catch {
    return null
  }
}

function writeLeftPartyId(userId: string, partyId: string | null): void {
  try {
    if (partyId) localStorage.setItem(leftPartyKey(userId), partyId)
    else localStorage.removeItem(leftPartyKey(userId))
  } catch {
    // Storage can be refused in private mode; the local ref still stops polling.
  }
}

function partyErrorMessage(caught: unknown, fallback: string): string {
  if (caught instanceof ApiError && caught.status === 404) {
    return 'Listening parties need a newer server version.'
  }
  return caught instanceof Error ? caught.message : fallback
}

/**
 * One listening party at a time. The host publishes its player; guests poll and
 * follow. Guests cannot write the queue directly: they leave a request, and the
 * host's client applies it, so the shared queue has a single writer.
 */
export function useParty({
  tokens,
  withAccessToken,
  songLookup,
  loadSong,
  getSnapshot,
  onFollow,
  onApplyRequest,
  onApplyCommand,
}: PartyOptions) {
  const [party, setParty] = useState<PartyState | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  // The callbacks close over the latest player state; keeping them in a ref
  // means the polling and publishing timers never restart on a normal render.
  const live = useRef({ songLookup, loadSong, getSnapshot, onFollow, onApplyRequest, onApplyCommand })
  useEffect(() => {
    live.current = { songLookup, loadSong, getSnapshot, onFollow, onApplyRequest, onApplyCommand }
  })

  const partyRef = useRef<PartyState | null>(null)
  const updateParty = useCallback((next: PartyState | null) => {
    partyRef.current = next
    setParty(next)
  }, [])
  const resolveSong = useCallback(async (songId: string): Promise<Song | undefined> => {
    const known = live.current.songLookup(songId)
    if (known) return known
    const load = live.current.loadSong
    if (!load) return undefined
    try {
      return await load(songId)
    } catch {
      return undefined
    }
  }, [])

  const handledRequests = useRef(new Set<string>())
  const handledCommands = useRef(new Set<string>())
  const pollingFor = useRef<string | null>(null)
  const fastPollUntil = useRef(0)
  const pollNow = useRef<(() => void) | null>(null)
  const publishLeadMs = useRef(0)
  const pendingLeaveRef = useRef<Promise<void> | null>(null)
  const isHost = party?.hostUserId === tokens.userId
    && party.hostClientId === getPartyClientId()

  const follow = useCallback(async (state: PartyState, networkLagMs = 0) => {
    if (!state.songId) return
    const song = await resolveSong(state.songId)
    if (!song) return
    if (partyRef.current?.id !== state.id) return

    const requested = state.queue.length > 0 ? state.queue : [state.songId]
    const resolved = await Promise.all(requested.map((id) => (
      id === state.songId ? Promise.resolve(song) : resolveSong(id)
    )))
    if (partyRef.current?.id !== state.id) return
    const queue: Song[] = []
    for (const item of resolved) {
      if (item) queue.push(item)
    }
    if (queue.length === 0) queue.push(song)

    let index = state.queueIndex
    if (index < 0 || index >= queue.length || queue[index]?.id !== song.id) {
      const found = queue.findIndex((item) => item.id === song.id)
      if (found >= 0) {
        index = found
      } else {
        index = Math.max(0, Math.min(state.queueIndex, queue.length))
        queue.splice(index, 0, song)
      }
    }

    live.current.onFollow({
      song,
      queue,
      index,
      name: state.queueName ?? 'Listening party',
      position: state.positionSeconds,
      isPlaying: state.isPlaying,
      radioDj: state.radioDj ?? null,
      hostOnlyAudio: state.hostOnlyAudio === true,
      // The host keeps playing while the snapshot travels and this client
      // loads the stream, so the followers extrapolate from this moment. The
      // snapshot position was taken when the server answered, so subtract the
      // estimated download leg from the receive time to catch up by it.
      receivedAt: Date.now() - Math.min(MAX_LATENCY_COMPENSATION_MS, Math.max(0, networkLagMs)),
    })
  }, [resolveSong])

  // Restore an active party after a reload or in a second tab.
  useEffect(() => {
    let active = true
    let startedAt = 0
    void withAccessToken((token) => {
      startedAt = Date.now()
      return getCurrentParty(token)
    })
      .then((state) => {
        const rtt = Date.now() - startedAt
        if (!active) return
        if (!state) {
          writeLeftPartyId(tokens.userId, null)
          return
        }
        // A newer join/host started while this restore was in flight.
        if (partyRef.current && partyRef.current.id !== state.id) return
        // The user left this party on this client (or another device of the
        // same account is the host). Do not re-enter it automatically.
        if (readLeftPartyId(tokens.userId) === state.id) return
        writeLeftPartyId(tokens.userId, null)
        updateParty(state)
        if (state.hostClientId !== getPartyClientId()) void follow(state, rtt / 2)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [tokens.userId, withAccessToken, follow, updateParty])

  // Poll the shared state: the host applies song requests, everyone else follows.
  useEffect(() => {
    const partyId = party?.id
    if (!partyId) return

    let active = true
    let timer: number | undefined

    const tick = async () => {
      if (!active || partyRef.current?.id !== partyId) return
      try {
        let startedAt = 0
        const state = await withAccessToken((token) => {
          startedAt = Date.now()
          return getParty(token, partyId)
        })
        const rtt = Date.now() - startedAt
        if (!active || partyRef.current?.id !== partyId) return
        updateParty(state)

        const ownsHosting = state.hostUserId === tokens.userId
          && state.hostClientId === getPartyClientId()
        if (ownsHosting) {
          const pending = state.requests.filter(
            (request) => !handledRequests.current.has(request.id))
          for (const request of pending) {
            const song = await resolveSong(request.songId)
            if (!active || partyRef.current?.id !== partyId) return
            const applied = song ? live.current.onApplyRequest(song, request.mode) : true
            if (!applied) continue
            handledRequests.current.add(request.id)
            void withAccessToken((token) =>
              acknowledgePartyRequest(token, state.id, request.id)).catch(() => undefined)
          }

          const commands = (state.commands ?? []).filter(
            (command) => !handledCommands.current.has(command.id))
          for (const command of commands) {
            const songIds = [
              ...(command.songId ? [command.songId] : []),
              ...(command.queue ?? []),
            ]
            if (songIds.length > 0) {
              await Promise.all(songIds.map((id) => resolveSong(id)))
              if (!active || partyRef.current?.id !== partyId) return
            }
            // Mark it handled before applying, so a publish that lands while
            // this tick is still running cannot apply it twice.
            handledCommands.current.add(command.id)
            live.current.onApplyCommand(command)
            void withAccessToken((token) =>
              acknowledgePartyCommand(token, state.id, command.id)).catch(() => undefined)
          }
        } else {
          await follow(state, rtt / 2)
        }
      } catch (caught) {
        if (!active || partyRef.current?.id !== partyId) return
        if (caught instanceof ApiError && caught.status === 404) {
          writeLeftPartyId(tokens.userId, null)
          updateParty(null)
          setNotice('The host ended the party.')
          return
        }
      }

      if (active && partyRef.current?.id === partyId) {
        const delay = Date.now() < fastPollUntil.current ? FAST_POLL_MS : POLL_MS
        timer = window.setTimeout(() => void tick(), delay)
      }
    }

    // Sending a command does not change the shared state by itself; the host
    // applies it on its next tick. A command can ask for an immediate poll so
    // the fast window above starts right away.
    pollNow.current = () => {
      if (timer) window.clearTimeout(timer)
      void tick()
    }

    void tick()
    return () => {
      active = false
      pollNow.current = null
      if (timer) window.clearTimeout(timer)
    }
  }, [party?.id, tokens.userId, withAccessToken, follow, resolveSong, updateParty])

  // Requests are acknowledged per party; forget the bookkeeping when it changes.
  useEffect(() => {
    if (pollingFor.current === party?.id) return
    pollingFor.current = party?.id ?? null
    handledRequests.current.clear()
    handledCommands.current.clear()
  }, [party?.id])

  const publish = useCallback(async () => {
    const current = partyRef.current
    if (!current
      || current.hostUserId !== tokens.userId
      || current.hostClientId !== getPartyClientId()) {
      return
    }
    try {
      let startedAt = 0
      const state = await withAccessToken((token) => {
        const snapshot = live.current.getSnapshot()
        const leadMs = snapshot.isPlaying
          ? Math.min(MAX_LATENCY_COMPENSATION_MS, publishLeadMs.current)
          : 0
        const update = leadMs > 0
          ? { ...snapshot, positionSeconds: snapshot.positionSeconds + leadMs / 1000 }
          : snapshot
        startedAt = Date.now()
        return updatePartyPlayback(token, current.id, update)
      })
      const rtt = Date.now() - startedAt
      if (rtt >= 0 && rtt < 2_000) {
        const oneWay = Math.min(MAX_LATENCY_COMPENSATION_MS, rtt / 2)
        publishLeadMs.current = publishLeadMs.current === 0
          ? oneWay
          : publishLeadMs.current * 0.7 + oneWay * 0.3
      }
      if (partyRef.current?.id !== current.id) return
      updateParty(state)
    } catch (caught) {
      if (partyRef.current?.id !== current.id) return
      if (caught instanceof ApiError && (caught.status === 404 || caught.status === 400)) {
        writeLeftPartyId(tokens.userId, null)
        updateParty(null)
        setNotice('The party ended.')
      }
    }
  }, [tokens.userId, withAccessToken, updateParty])

  // Position heartbeats keep late joiners and drift in check.
  useEffect(() => {
    if (!isHost) return
    const interval = window.setInterval(() => void publish(), PUBLISH_MS)
    return () => window.clearInterval(interval)
  }, [isHost, publish])

  const host = useCallback(async () => {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const pendingLeave = pendingLeaveRef.current
      if (pendingLeave) await pendingLeave
      let startedAt = 0
      const state = await withAccessToken((token) => {
        startedAt = Date.now()
        return createParty(token)
      })
      const rtt = Date.now() - startedAt
      writeLeftPartyId(tokens.userId, null)
      updateParty(state)
      // The server returns an existing party for this account (another client
      // may host it); follow it rather than showing a host UI that cannot write.
      if (state.hostClientId !== getPartyClientId()) await follow(state, rtt / 2)
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not start the party.'))
    } finally {
      setBusy(false)
    }
  }, [follow, tokens.userId, withAccessToken, updateParty])

  const join = useCallback(async (code: string) => {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const pendingLeave = pendingLeaveRef.current
      if (pendingLeave) await pendingLeave
      let startedAt = 0
      const state = await withAccessToken((token) => {
        startedAt = Date.now()
        return joinParty(token, code.trim())
      })
      const rtt = Date.now() - startedAt
      writeLeftPartyId(tokens.userId, null)
      updateParty(state)
      if (state.hostClientId !== getPartyClientId()) await follow(state, rtt / 2)
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not join that party.'))
    } finally {
      setBusy(false)
    }
  }, [follow, tokens.userId, withAccessToken, updateParty])

  const setHostOnlyAudio = useCallback(async (enabled: boolean) => {
    const current = partyRef.current
    if (!current
      || current.hostUserId !== tokens.userId
      || current.hostClientId !== getPartyClientId()) {
      return
    }
    setError('')
    try {
      const state = await withAccessToken((token) =>
        setPartyHostOnlyAudio(token, current.id, enabled))
      if (partyRef.current?.id !== current.id) return
      updateParty(state)
    } catch (caught) {
      if (partyRef.current?.id !== current.id) return
      setError(partyErrorMessage(caught, 'Could not change where the audio plays.'))
    }
  }, [tokens.userId, withAccessToken, updateParty])

  const leave = useCallback(async () => {
    const current = partyRef.current
    if (!current) return
    setError('')
    // Stop polls and publishes from the old party immediately; any response
    // still in flight must not bring it back while the DELETE is on its way.
    partyRef.current = null
    writeLeftPartyId(tokens.userId, current.id)
    updateParty(null)
    setBusy(false)

    // Another tab/client of this account is the host. The DELETE still goes out:
    // the server keeps the party when that host is alive, and ends it when the
    // old host went stale, so a laptop left behind cannot leave a zombie party.
    const followOnly = current.hostUserId === tokens.userId
      && current.hostClientId !== getPartyClientId()
    setNotice(followOnly
      ? 'Stopped following the party.'
      : current.hostUserId === tokens.userId ? 'Party ended.' : 'You left the party.')
    const deleting = withAccessToken((token) => leaveParty(token, current.id))
      .catch(() => undefined)
      .finally(() => {
        if (pendingLeaveRef.current === deleting) pendingLeaveRef.current = null
      })
    pendingLeaveRef.current = deleting
    try {
      // Leaving is best effort; the local suppression handles a failed delete.
      // Host/join wait for this so a quick rejoin cannot race the DELETE.
      await deleting
    } catch {
      // Already swallowed above.
    }
  }, [tokens.userId, withAccessToken, updateParty])

  const requestSong = useCallback(async (song: Song, mode: PartySongMode): Promise<boolean> => {
    const current = partyRef.current
    if (!current) return false
    setError('')
    try {
      const state = await withAccessToken((token) =>
        requestPartySong(token, current.id, song.id, mode))
      if (partyRef.current?.id !== current.id) return false
      updateParty(state)
      setNotice(mode === 'next'
        ? `Asked the host to play “${song.title}” next.`
        : `Sent “${song.title}” to the party queue.`)
      return true
    } catch (caught) {
      if (partyRef.current?.id !== current.id) return false
      setError(partyErrorMessage(caught, 'Could not send that song to the host.'))
      return false
    }
  }, [updateParty, withAccessToken])

  // Any member can change the transport; the host applies it so everybody
  // follows the same queue.
  const command = useCallback(async (input: PartyCommandInput): Promise<boolean> => {
    const current = partyRef.current
    if (!current) return false
    setError('')
    try {
      const state = await withAccessToken((token) =>
        requestPartyCommand(token, current.id, input))
      if (partyRef.current?.id !== current.id) return false
      updateParty(state)
      // Watch for the host applying it right away instead of on the next beat.
      fastPollUntil.current = Date.now() + FAST_POLL_WINDOW_MS
      pollNow.current?.()
      return true
    } catch (caught) {
      if (partyRef.current?.id !== current.id) return false
      setError(partyErrorMessage(caught, 'Could not change the party playback.'))
      return false
    }
  }, [updateParty, withAccessToken])

  return {
    party,
    isHost,
    busy,
    error,
    notice,
    host,
    join,
    leave,
    requestSong,
    command,
    publish,
    setHostOnlyAudio,
    clearError: () => setError(''),
    clearNotice: () => setNotice(''),
  }
}
