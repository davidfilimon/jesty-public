import { useEffect, useRef, useState } from 'react'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { JestyLogo } from './Logo'
import MiniPlayer from './MiniPlayer'
import {
  emptyMiniPlaybackState,
  miniPlayerChannelName,
  type HostToMiniMessage,
  type MiniPlaybackState,
  type MiniSong,
  type MiniToHostMessage,
} from './miniPlayerBridge'
import {
  getOverlayInteractive,
  setOverlayInteractive,
} from './overlayBridge'
import type { Song } from './api'
import './Overlay.css'

function overlaySong(song: MiniSong): Song {
  return {
    id: song.id,
    title: song.title,
    artist: song.artist,
    album: song.album,
    filePath: '',
    format: '',
    durationSeconds: song.durationSeconds,
    sizeBytes: 0,
    modifiedAt: '',
    indexedAt: '',
  }
}

export default function Overlay() {
  const [state, setState] = useState<MiniPlaybackState>(emptyMiniPlaybackState)
  const [interactive, setInteractive] = useState(false)
  const [position, setPosition] = useState(0)
  const [flash, setFlash] = useState(false)

  const channelRef = useRef<BroadcastChannel | null>(null)
  const baseRef = useRef({ position: 0, at: Date.now(), playing: false, duration: 0 })
  const songIdRef = useRef<string | null>(null)
  const flashTimerRef = useRef<number | null>(null)
  const modeVersionRef = useRef(0)

  useEffect(() => {
    try {
      document.documentElement.dataset.theme =
        localStorage.getItem('jesty-theme') === 'light' ? 'light' : 'dark'
    } catch {
      document.documentElement.dataset.theme = 'dark'
    }
  }, [])

  useEffect(() => {
    let active = true
    const version = modeVersionRef.current
    void getOverlayInteractive().then((value) => {
      if (active && modeVersionRef.current === version) setInteractive(value)
    })
    const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
    modeWindow.__jestyOverlayMode = (next) => {
      modeVersionRef.current += 1
      setInteractive(Boolean(next))
    }
    return () => {
      active = false
      delete modeWindow.__jestyOverlayMode
    }
  }, [])

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault()
        setInteractive(false)
        void setOverlayInteractive(false)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [])

  useEffect(() => {
    if (typeof BroadcastChannel === 'undefined') return
    const channel = new BroadcastChannel(miniPlayerChannelName)
    channelRef.current = channel
    channel.onmessage = (event: MessageEvent<HostToMiniMessage>) => {
      const message = event.data
      if (!message || typeof message !== 'object') return
      switch (message.type) {
        case 'state': {
          const next = message.state
          setState(next)
          const at = Date.now()
          baseRef.current = {
            position: next.position,
            at,
            playing: next.isPlaying,
            duration: next.duration,
          }
          setPosition(next.position)
          const songId = next.song?.id ?? null
          if (songId !== songIdRef.current) {
            songIdRef.current = songId
            if (songId) {
              setFlash(true)
              if (flashTimerRef.current !== null) window.clearTimeout(flashTimerRef.current)
              flashTimerRef.current = window.setTimeout(() => setFlash(false), 4_000)
            }
          }
          break
        }
        case 'position': {
          baseRef.current = {
            position: message.position,
            at: Date.now(),
            playing: message.playing,
            duration: message.duration,
          }
          setPosition(message.position)
          break
        }
      }
    }
    channel.postMessage({ type: 'hello' } satisfies MiniToHostMessage)
    return () => {
      channel.onmessage = null
      channel.close()
      channelRef.current = null
      if (flashTimerRef.current !== null) window.clearTimeout(flashTimerRef.current)
    }
  }, [])

  useEffect(() => {
    const timer = window.setInterval(() => {
      const base = baseRef.current
      if (!base.playing) return
      const elapsed = Math.max(0, (Date.now() - base.at) / 1000)
      const next = base.duration > 0
        ? Math.min(base.duration, base.position + elapsed)
        : base.position + elapsed
      setPosition(next)
    }, 250)
    return () => window.clearInterval(timer)
  }, [])

  function unlock() {
    setInteractive(false)
    void setOverlayInteractive(false)
  }

  // Interactive mode is the full player surface, sized to the same 380×116
  // footprint; passive mode keeps the compact click-through badge below.
  if (interactive) {
    return <MiniPlayer onExit={unlock} />
  }

  const duration = state.duration > 0 ? state.duration : 0
  const clamped = duration > 0 ? Math.min(position, duration) : position
  const progress = duration > 0 ? Math.min(100, (clamped / duration) * 100) : 0

  const title = state.song
    ? state.song.title
    : state.authenticated ? 'Nothing playing' : 'Sign in to Jesty'
  const subtitle = state.song
    ? state.song.artist || 'Unknown artist'
    : state.queueName || 'Jesty'

  return (
    <div className="overlay-root">
      <section
        className={`overlay-card${flash ? ' overlay-card--flash' : ''}`}
        data-interactive="false"
        aria-label="Jesty overlay HUD"
      >
        <div className="overlay-card__row">
          <span className="overlay-cover">
            {state.song && state.accessToken
              ? <CoverArt song={overlaySong(state.song)} accessToken={state.accessToken} size="sm" eager />
              : <Icon name="music" size={18} />}
          </span>
          <div className="overlay-meta">
            <div className="overlay-title-row">
              <strong className="overlay-title" title={title}>{title}</strong>
            </div>
            <span className="overlay-artist" title={subtitle}>{subtitle}</span>
          </div>
          <span className="overlay-logo" aria-hidden="true">
            <JestyLogo size={14} />
          </span>
        </div>

        <div className="overlay-progress" aria-label="Playback progress">
          <span className="overlay-progress__fill" style={{ width: `${progress}%` }} />
        </div>
      </section>
    </div>
  )
}
