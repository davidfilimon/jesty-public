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
  updatePartyPlayback,
  type AuthTokens,
  type PartyCommandInfo,
  type PartyCommandInput,
  type PartyPlaybackState,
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
  /** Client clock when the host's snapshot was received, for extrapolating. */
  receivedAt: number
}

interface PartyOptions {
  tokens: AuthTokens
  withAccessToken: WithAccessToken
  songLookup: (songId: string) => Song | undefined
  getSnapshot: () => PartyPlaybackState
  onFollow: (follow: PartyFollow) => void
  /** True when the host's client actually added the requested song. */
  onApplyRequest: (song: Song, mode: PartySongMode) => boolean
  /** Applies a transport change a member asked for on the host's player. */
  onApplyCommand: (command: PartyCommandInfo) => void
}

const POLL_MS = 1_000
// After a guest sends a command the host needs a tick to apply it. Poll quickly
// for a few seconds so the guest notices the change as soon as it lands instead
// of waiting for a whole interval on top of the host's own poll.
const FAST_POLL_MS = 300
const FAST_POLL_WINDOW_MS = 4_000
const PUBLISH_MS = 3_000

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
  const live = useRef({ songLookup, getSnapshot, onFollow, onApplyRequest, onApplyCommand })
  useEffect(() => {
    live.current = { songLookup, getSnapshot, onFollow, onApplyRequest, onApplyCommand }
  })

  const partyRef = useRef<PartyState | null>(null)
  useEffect(() => {
    partyRef.current = party
  }, [party])

  const handledRequests = useRef(new Set<string>())
  const handledCommands = useRef(new Set<string>())
  const pollingFor = useRef<string | null>(null)
  const fastPollUntil = useRef(0)
  const pollNow = useRef<(() => void) | null>(null)
  const isHost = party?.hostUserId === tokens.userId
    && party.hostClientId === getPartyClientId()

  const follow = useCallback((state: PartyState) => {
    if (!state.songId) return
    const song = live.current.songLookup(state.songId)
    if (!song) return

    const queue: Song[] = []
    for (const id of state.queue) {
      const item = live.current.songLookup(id)
      if (item) queue.push(item)
    }
    if (queue.length === 0) queue.push(song)

    let index = state.queueIndex
    if (index < 0 || index >= queue.length || queue[index]?.id !== song.id) {
      const found = queue.findIndex((item) => item.id === song.id)
      index = found >= 0 ? found : 0
    }

    live.current.onFollow({
      song,
      queue,
      index,
      name: state.queueName ?? 'Listening party',
      position: state.positionSeconds,
      isPlaying: state.isPlaying,
      // The host keeps playing while the snapshot travels and this client
      // loads the stream, so the followers extrapolate from this moment.
      receivedAt: Date.now(),
    })
  }, [])

  // Restore an active party after a reload or in a second tab.
  useEffect(() => {
    let active = true
    void withAccessToken((token) => getCurrentParty(token))
      .then((state) => {
        if (!active || !state) return
        setParty(state)
        if (state.hostClientId !== getPartyClientId()) follow(state)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [tokens.userId, withAccessToken, follow])

  // Poll the shared state: the host applies song requests, everyone else follows.
  useEffect(() => {
    const partyId = party?.id
    if (!partyId) return

    let active = true
    let timer: number | undefined

    const tick = async () => {
      try {
        const state = await withAccessToken((token) => getParty(token, partyId))
        if (!active) return
        setParty(state)

        const ownsHosting = state.hostUserId === tokens.userId
          && state.hostClientId === getPartyClientId()
        if (ownsHosting) {
          const pending = state.requests.filter(
            (request) => !handledRequests.current.has(request.id))
          for (const request of pending) {
            const song = live.current.songLookup(request.songId)
            const applied = song ? live.current.onApplyRequest(song, request.mode) : true
            if (!applied) continue
            handledRequests.current.add(request.id)
            void withAccessToken((token) =>
              acknowledgePartyRequest(token, state.id, request.id)).catch(() => undefined)
          }

          const commands = (state.commands ?? []).filter(
            (command) => !handledCommands.current.has(command.id))
          for (const command of commands) {
            // Mark it handled before applying, so a publish that lands while
            // this tick is still running cannot apply it twice.
            handledCommands.current.add(command.id)
            live.current.onApplyCommand(command)
            void withAccessToken((token) =>
              acknowledgePartyCommand(token, state.id, command.id)).catch(() => undefined)
          }
        } else {
          follow(state)
        }
      } catch (caught) {
        if (!active) return
        if (caught instanceof ApiError && caught.status === 404) {
          setParty(null)
          setNotice('The host ended the party.')
          return
        }
      }

      if (active) {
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
  }, [party?.id, tokens.userId, withAccessToken, follow])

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
      const state = await withAccessToken((token) =>
        updatePartyPlayback(token, current.id, live.current.getSnapshot()))
      setParty(state)
    } catch (caught) {
      if (caught instanceof ApiError && (caught.status === 404 || caught.status === 400)) {
        setParty(null)
        setNotice('The party ended.')
      }
    }
  }, [tokens.userId, withAccessToken])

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
      const state = await withAccessToken((token) => createParty(token))
      setParty(state)
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not start the party.'))
    } finally {
      setBusy(false)
    }
  }, [withAccessToken])

  const join = useCallback(async (code: string) => {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const state = await withAccessToken((token) => joinParty(token, code.trim()))
      setParty(state)
      if (state.hostClientId !== getPartyClientId()) follow(state)
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not join that party.'))
    } finally {
      setBusy(false)
    }
  }, [follow, withAccessToken])

  const leave = useCallback(async () => {
    const current = partyRef.current
    if (!current) return
    setBusy(true)
    setError('')

    // Another tab of this account is the host. Leaving only stops this tab from
    // following; it must not delete the party the real host is running.
    if (current.hostUserId === tokens.userId
      && current.hostClientId !== getPartyClientId()) {
      setParty(null)
      setNotice('Stopped following the party.')
      setBusy(false)
      return
    }

    try {
      await withAccessToken((token) => leaveParty(token, current.id))
    } catch {
      // Leaving is best effort; the party expires on its own if this fails.
    }
    setParty(null)
    setNotice(current.hostUserId === tokens.userId ? 'Party ended.' : 'You left the party.')
    setBusy(false)
  }, [tokens.userId, withAccessToken])

  const requestSong = useCallback(async (song: Song, mode: PartySongMode): Promise<boolean> => {
    const current = partyRef.current
    if (!current) return false
    setError('')
    try {
      const state = await withAccessToken((token) =>
        requestPartySong(token, current.id, song.id, mode))
      setParty(state)
      setNotice(mode === 'next'
        ? `Asked the host to play “${song.title}” next.`
        : `Sent “${song.title}” to the party queue.`)
      return true
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not send that song to the host.'))
      return false
    }
  }, [withAccessToken])

  // Any member can change the transport; the host applies it so everybody
  // follows the same queue.
  const command = useCallback(async (input: PartyCommandInput): Promise<boolean> => {
    const current = partyRef.current
    if (!current) return false
    setError('')
    try {
      const state = await withAccessToken((token) =>
        requestPartyCommand(token, current.id, input))
      setParty(state)
      // Watch for the host applying it right away instead of on the next beat.
      fastPollUntil.current = Date.now() + FAST_POLL_WINDOW_MS
      pollNow.current?.()
      return true
    } catch (caught) {
      setError(partyErrorMessage(caught, 'Could not change the party playback.'))
      return false
    }
  }, [withAccessToken])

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
    clearError: () => setError(''),
    clearNotice: () => setNotice(''),
  }
}
