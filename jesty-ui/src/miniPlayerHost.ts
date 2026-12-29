import { useEffect, useRef } from 'react'
import { getSongLyrics, type Song, type WithAccessToken } from './api'
import { subscribePlaybackTime } from './playbackClock'
import {
  emptyMiniPlaybackState,
  miniPlayerChannelName,
  miniSongFromSong,
  type HostToMiniMessage,
  type MiniLyricsPayload,
  type MiniPartyState,
  type MiniRadioDjState,
  type MiniPlaybackState,
  type MiniQueueTuner,
  type MiniToHostMessage,
} from './miniPlayerBridge'

export interface MiniPlayerActions {
  toggle: () => void
  play: () => void
  pause: () => void
  previous: () => void
  next: () => void
  seek: (position: number) => void
  toggleLike: () => void
  setVolume: (volume: number) => void
  volumeUp: () => void
  volumeDown: () => void
  toggleMute: () => void
  playIndex: (index: number) => void
  playNext: (song: Song) => void
  addToQueue: (song: Song) => void
  removeQueueItem: (index: number) => void
  setTuner: (tuner: MiniQueueTuner) => void
  startParty: () => void
  joinParty: (code: string) => void
  leaveParty: () => void
  openParty: () => void
}

export interface MiniPlayerHostInput {
  enabled: boolean
  accessToken: string
  currentSong: Song | null
  isRadio: boolean
  isPlaying: boolean
  duration: number
  liked: boolean
  volume: number
  getPosition: () => number
  queue: Song[]
  queueIndex: number
  queueName: string
  tuner: MiniQueueTuner
  tunerAvailable: boolean
  party: MiniPartyState | null
  partyBusy: boolean
  partyError: string
  partyNotice: string
  radioDj?: MiniRadioDjState | null
  findSong: (songId: string) => Song | undefined
  searchSongs: (query: string) => Song[] | Promise<Song[]>
  withAccessToken: WithAccessToken
  actions: MiniPlayerActions
}

function post(channel: BroadcastChannel, message: HostToMiniMessage): void {
  try {
    channel.postMessage(message)
  } catch {
    // A closed channel is replaced on the next effect run.
  }
}

function snapshot(input: MiniPlayerHostInput): MiniPlaybackState {
  const position = input.getPosition()
  const duration = Number.isFinite(input.duration) ? Math.max(0, input.duration) : 0
  const hasTrack = Boolean(input.currentSong && !input.isRadio)
  return {
    authenticated: Boolean(input.accessToken),
    accessToken: input.accessToken || null,
    song: input.currentSong ? miniSongFromSong(input.currentSong) : null,
    isRadio: input.isRadio,
    isPlaying: input.isPlaying,
    position: Number.isFinite(position) ? Math.max(0, position) : 0,
    duration,
    queueName: input.queueName,
    canPrevious: hasTrack,
    canNext: hasTrack,
    canSeek: hasTrack && duration > 0,
    liked: hasTrack && input.liked,
    canLike: hasTrack,
    volume: Number.isFinite(input.volume) ? Math.min(1, Math.max(0, input.volume)) : 1,
    tuner: input.tuner,
    tunerAvailable: input.tunerAvailable,
    party: input.party,
    partyBusy: input.partyBusy,
    partyError: input.partyError,
    partyNotice: input.partyNotice,
    radioDj: input.radioDj ?? null,
  }
}

function sendQueue(channel: BroadcastChannel, input: MiniPlayerHostInput): void {
  post(channel, {
    type: 'queue',
    queue: input.queue.map(miniSongFromSong),
    index: input.queueIndex,
    name: input.queueName,
  })
}

/**
 * Publishes playback state and answers commands for the separate mini-player
 * window. Only active inside the desktop shell; browser builds skip it.
 */
export function useMiniPlayerHost(input: MiniPlayerHostInput): void {
  const latest = useRef(input)
  latest.current = input
  const channelRef = useRef<BroadcastChannel | null>(null)
  const lyricsController = useRef<AbortController | null>(null)

  useEffect(() => {
    if (!input.enabled || typeof BroadcastChannel === 'undefined') return

    const channel = new BroadcastChannel(miniPlayerChannelName)
    channelRef.current = channel
    channel.onmessage = (event: MessageEvent<MiniToHostMessage>) => {
      const message = event.data
      if (!message || typeof message !== 'object') return
      const current = latest.current
      switch (message.type) {
        case 'hello':
          post(channel, { type: 'state', state: snapshot(current) })
          sendQueue(channel, current)
          break
        case 'toggle':
          current.actions.toggle()
          break
        case 'play':
          current.actions.play()
          break
        case 'pause':
          current.actions.pause()
          break
        case 'previous':
          current.actions.previous()
          break
        case 'next':
          current.actions.next()
          break
        case 'seek':
          if (Number.isFinite(message.position)) {
            current.actions.seek(Math.max(0, message.position))
          }
          break
        case 'like':
          current.actions.toggleLike()
          break
        case 'setVolume':
          if (Number.isFinite(message.volume)) {
            current.actions.setVolume(Math.min(1, Math.max(0, message.volume)))
          }
          break
        case 'volumeUp':
          current.actions.volumeUp()
          break
        case 'volumeDown':
          current.actions.volumeDown()
          break
        case 'toggleMute':
          current.actions.toggleMute()
          break
        case 'playIndex':
          current.actions.playIndex(message.index)
          break
        case 'playNext': {
          const song = current.findSong(message.songId)
          if (song) current.actions.playNext(song)
          break
        }
        case 'addToQueue': {
          const song = current.findSong(message.songId)
          if (song) current.actions.addToQueue(song)
          break
        }
        case 'removeQueueItem':
          current.actions.removeQueueItem(message.index)
          break
        case 'search': {
          const requestId = message.requestId
          Promise.resolve(current.searchSongs(message.query))
            .catch(() => [] as Song[])
            .then((songs) => {
              post(channel, {
                type: 'search-results',
                requestId,
                results: songs.map(miniSongFromSong),
              })
            })
          break
        }
        case 'setTuner':
          current.actions.setTuner(message.tuner)
          break
        case 'startParty':
          current.actions.startParty()
          break
        case 'joinParty':
          current.actions.joinParty(message.code)
          break
        case 'leaveParty':
          current.actions.leaveParty()
          break
        case 'openParty':
          current.actions.openParty()
          break
        case 'requestLyrics': {
          lyricsController.current?.abort()
          const controller = new AbortController()
          lyricsController.current = controller
          const songId = message.songId
          void current.withAccessToken((token) => getSongLyrics(token, songId, controller.signal))
            .then((lyrics) => {
              if (controller.signal.aborted) return
              const payload: MiniLyricsPayload | null = lyrics
                ? {
                    syncedLyrics: lyrics.syncedLyrics,
                    plainLyrics: lyrics.plainLyrics,
                    instrumental: lyrics.instrumental,
                  }
                : null
              post(channel, { type: 'lyrics', songId, lyrics: payload })
            })
            .catch((error: unknown) => {
              if (controller.signal.aborted) return
              post(channel, {
                type: 'lyrics',
                songId,
                lyrics: null,
                error: error instanceof Error ? error.message : 'Could not load lyrics.',
              })
            })
          break
        }
        default:
          break
      }
    }

    return () => {
      // The main window may be closing or signing out; clear the widget so it
      // does not keep the previous account's track on screen.
      post(channel, { type: 'state', state: emptyMiniPlaybackState })
      post(channel, { type: 'queue', queue: [], index: -1, name: '' })
      channel.onmessage = null
      channel.close()
      channelRef.current = null
      lyricsController.current?.abort()
      lyricsController.current = null
    }
  }, [input.enabled])

  useEffect(() => {
    if (!input.enabled) return
    const channel = channelRef.current
    if (channel) post(channel, { type: 'state', state: snapshot(latest.current) })
  }, [
    input.enabled,
    input.accessToken,
    input.currentSong?.id,
    input.currentSong?.title,
    input.currentSong?.artist,
    input.currentSong?.album,
    input.currentSong?.durationSeconds,
    input.isRadio,
    input.isPlaying,
    input.duration,
    input.liked,
    input.volume,
    input.queueName,
    input.tuner,
    input.tunerAvailable,
    input.party?.code,
    input.party?.isHost,
    input.party?.isFollowing,
    input.party?.hostUsername,
    input.party?.memberCount,
    input.party?.members.length,
    input.partyBusy,
    input.partyError,
    input.partyNotice,
    input.radioDj?.script,
    input.radioDj?.voiceLabel,
  ])

  useEffect(() => {
    if (!input.enabled) return
    const channel = channelRef.current
    if (channel) sendQueue(channel, latest.current)
  }, [input.enabled, input.queue, input.queueIndex, input.queueName])

  useEffect(() => {
    if (!input.enabled) return
    let lastSent = 0
    return subscribePlaybackTime((position) => {
      const now = Date.now()
      if (now - lastSent < 400) return
      lastSent = now
      const channel = channelRef.current
      if (!channel) return
      const current = latest.current
      post(channel, {
        type: 'position',
        position: Number.isFinite(position) ? Math.max(0, position) : 0,
        duration: Number.isFinite(current.duration) ? Math.max(0, current.duration) : 0,
        playing: current.isPlaying,
        at: now,
      })
    })
  }, [input.enabled])
}
