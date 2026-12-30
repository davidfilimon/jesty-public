import type { Song } from './api'
import { desktopBridgeHeaders } from './desktopBridge'

/** Same-origin channel between the main window and the overlay window. */
export const miniPlayerChannelName = 'jesty-mini-player'

export const MINI_WIDTH = 380
export const MINI_COLLAPSED_HEIGHT = 116
export const MINI_PANEL_HEIGHT = 560

export type MiniQueueTuner = 'all' | 'similar' | 'same' | 'familiar' | 'discover'

export interface MiniSong {
  id: string
  title: string
  artist: string | null
  album: string | null
  durationSeconds: number | null
}

export interface MiniLyricsPayload {
  syncedLyrics: string | null
  plainLyrics: string | null
  instrumental: boolean
}

export interface MiniPartyMember {
  username: string
  isHost: boolean
  isYou: boolean
}

export interface MiniRadioDjState {
  script: string
  voiceLabel: string
}

export interface MiniPartyState {
  code: string
  isHost: boolean
  isFollowing: boolean
  hostUsername: string
  memberCount: number
  members: MiniPartyMember[]
}

export interface MiniPlaybackState {
  authenticated: boolean
  accessToken: string | null
  song: MiniSong | null
  isRadio: boolean
  isPlaying: boolean
  position: number
  duration: number
  queueName: string
  canPrevious: boolean
  canNext: boolean
  canSeek: boolean
  liked: boolean
  canLike: boolean
  volume: number
  tuner: MiniQueueTuner
  tunerAvailable: boolean
  party: MiniPartyState | null
  partyBusy: boolean
  partyError: string
  partyNotice: string
  radioDj?: MiniRadioDjState | null
}

export const emptyMiniPlaybackState: MiniPlaybackState = {
  authenticated: false,
  accessToken: null,
  song: null,
  isRadio: false,
  isPlaying: false,
  position: 0,
  duration: 0,
  queueName: '',
  canPrevious: false,
  canNext: false,
  canSeek: false,
  liked: false,
  canLike: false,
  volume: 1,
  tuner: 'all',
  tunerAvailable: false,
  party: null,
  partyBusy: false,
  partyError: '',
  partyNotice: '',
  radioDj: null,
}

export type HostToMiniMessage =
  | { type: 'state'; state: MiniPlaybackState }
  | { type: 'position'; position: number; duration: number; playing: boolean; at: number }
  | { type: 'queue'; queue: MiniSong[]; index: number; name: string }
  | { type: 'search-results'; requestId: number; results: MiniSong[] }
  | { type: 'lyrics'; songId: string; lyrics: MiniLyricsPayload | null; error?: string }

export type MiniToHostMessage =
  | { type: 'hello' }
  | { type: 'bye' }
  | { type: 'toggle' }
  | { type: 'play' }
  | { type: 'pause' }
  | { type: 'next' }
  | { type: 'previous' }
  | { type: 'seek'; position: number }
  | { type: 'like' }
  | { type: 'setVolume'; volume: number }
  | { type: 'volumeUp' }
  | { type: 'volumeDown' }
  | { type: 'toggleMute' }
  | { type: 'playIndex'; index: number }
  | { type: 'playNext'; songId: string }
  | { type: 'addToQueue'; songId: string }
  | { type: 'removeQueueItem'; index: number }
  | { type: 'search'; requestId: number; query: string }
  | { type: 'requestLyrics'; songId: string }
  | { type: 'setTuner'; tuner: MiniQueueTuner }
  | { type: 'startParty' }
  | { type: 'joinParty'; code: string }
  | { type: 'leaveParty' }
  | { type: 'openParty' }

export function miniSongFromSong(song: Song): MiniSong {
  return {
    id: song.id,
    title: song.title,
    artist: song.artist,
    album: song.album,
    durationSeconds: song.durationSeconds,
  }
}

interface TauriBridgeWindow extends Window {
  __JESTY_DESKTOP__?: boolean
  __TAURI_INTERNALS__?: unknown
}

function desktopBridgeAvailable(): boolean {
  if (typeof window === 'undefined') return false
  const target = window as TauriBridgeWindow
  return target.__JESTY_DESKTOP__ === true || '__TAURI_INTERNALS__' in window
}

async function postDesktopBridge(path: string): Promise<void> {
  if (!desktopBridgeAvailable()) return
  try {
    await fetch(path, {
      method: 'POST',
      headers: desktopBridgeHeaders(),
    })
  } catch {
    // The shell may be restarting; the next click can try again.
  }
}

export type MiniPanelPlacement = 'up' | 'down'

export async function showMainWindow(): Promise<void> {
  await postDesktopBridge('/__overlay/show-main')
}
