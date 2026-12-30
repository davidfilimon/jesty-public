import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type MouseEvent as ReactMouseEvent,
} from 'react'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { parseLrc } from './lrc'
import {
  emptyMiniPlaybackState,
  miniPlayerChannelName,
  type HostToMiniMessage,
  type MiniLyricsPayload,
  type MiniPlaybackState,
  type MiniSong,
  type MiniToHostMessage,
} from './miniPlayerBridge'
import {
  getOverlayInteractive,
  setOverlayInteractive,
  startOverlayWindowDrag,
} from './overlayBridge'
import type { Song } from './api'
import './Overlay.css'

function formatTime(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return '0:00'
  const total = Math.floor(seconds)
  return `${Math.floor(total / 60)}:${(total % 60).toString().padStart(2, '0')}`
}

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
  const [lyrics, setLyrics] = useState<MiniLyricsPayload | null>(null)
  const [position, setPosition] = useState(0)
  const [flash, setFlash] = useState(false)

  const channelRef = useRef<BroadcastChannel | null>(null)
  const baseRef = useRef({ position: 0, at: Date.now(), playing: false, duration: 0 })
  const songIdRef = useRef<string | null>(null)
  const flashTimerRef = useRef<number | null>(null)
  const modeVersionRef = useRef(0)

  function send(message: MiniToHostMessage) {
    try {
      channelRef.current?.postMessage(message)
    } catch {
      // The main window may be restarting; the channel reconnects on reload.
    }
  }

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
            setLyrics(null)
            if (songId && !next.isRadio) {
              send({ type: 'requestLyrics', songId })
            }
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
        case 'lyrics':
          if (message.songId === songIdRef.current) {
            setLyrics(message.lyrics)
          }
          break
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

  const duration = state.duration > 0 ? state.duration : 0
  const clamped = duration > 0 ? Math.min(position, duration) : position
  const progress = duration > 0 ? Math.min(100, (clamped / duration) * 100) : 0

  const syncedLines = useMemo(
    () => (lyrics?.syncedLyrics ? parseLrc(lyrics.syncedLyrics) : []),
    [lyrics],
  )
  const lyricLines = useMemo(() => {
    if (syncedLines.length === 0) return []
    const target = clamped + 0.2
    let index = -1
    for (let i = 0; i < syncedLines.length; i += 1) {
      if (syncedLines[i]!.time > target) break
      index = i
    }
    if (index < 0) return syncedLines.slice(0, 2).map((line) => line.text).filter(Boolean)
    return syncedLines
      .slice(index, index + 2)
      .map((line) => line.text)
      .filter(Boolean)
  }, [clamped, syncedLines])

  function beginDrag(event: ReactMouseEvent<HTMLDivElement>) {
    if (!interactive || event.button !== 0) return
    const target = event.target
    if (target instanceof HTMLElement && target.closest('button, input, select, textarea')) return
    event.preventDefault()
    void startOverlayWindowDrag()
  }

  function unlock() {
    setInteractive(false)
    void setOverlayInteractive(false)
  }

  const radioDj = state.radioDj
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
        data-interactive={interactive ? 'true' : 'false'}
        aria-label="Jesty overlay HUD"
      >
        <div className="overlay-card__row" onMouseDown={beginDrag}>
          <span className="overlay-cover">
            {state.song && state.accessToken
              ? <CoverArt song={overlaySong(state.song)} accessToken={state.accessToken} size="sm" eager />
              : <Icon name="music" size={18} />}
          </span>
          <div className="overlay-meta">
            <div className="overlay-title-row">
              <strong className="overlay-title" title={title}>{title}</strong>
              {interactive && radioDj && <span className="overlay-onair">ON AIR</span>}
              {interactive && state.party && <span className="overlay-party">{state.party.code}</span>}
            </div>
            <span className="overlay-artist" title={subtitle}>{subtitle}</span>
            {interactive && (radioDj ? (
              <span className="overlay-line overlay-line--dj" title={radioDj.script}>
                {radioDj.script}
              </span>
            ) : lyricLines.length > 0 ? (
              <span className="overlay-lines">
                {lyricLines.map((line, index) => (
                  <span
                    key={`${index}-${line}`}
                    className={`overlay-line${index === 0 ? ' overlay-line--current' : ''}`}
                    title={line}
                  >
                    {line}
                  </span>
                ))}
              </span>
            ) : (
              <span className="overlay-line overlay-line--muted">
                Space play/pause · arrows seek · Esc locks
              </span>
            ))}
          </div>
          {interactive && (
            <div className="overlay-row-actions">
              <button
                className="overlay-icon-button"
                type="button"
                aria-label="Lock overlay"
                title="Back to click-through"
                onClick={unlock}
              >
                <Icon name="lock" size={13} />
              </button>
              <button
                className={`overlay-icon-button overlay-like${state.liked ? ' overlay-icon-button--active' : ''}`}
                type="button"
                aria-label={state.liked ? 'Unlike song' : 'Like song'}
                title={state.liked ? 'Unlike' : 'Like'}
                aria-pressed={state.liked}
                disabled={!state.canLike}
                onClick={() => send({ type: 'like' })}
              >
                <Icon name="heart" size={15} />
              </button>
            </div>
          )}
        </div>

        <div className="overlay-progress" aria-label="Playback progress">
          <span className="overlay-progress__fill" style={{ width: `${progress}%` }} />
        </div>

        {interactive ? (
          <div className="overlay-controls">
            <button
              className="overlay-icon-button"
              type="button"
              aria-label="Previous track"
              disabled={!state.canPrevious}
              onClick={() => send({ type: 'previous' })}
            >
              <Icon name="skipPrevious" size={16} />
            </button>
            <button
              className="overlay-icon-button overlay-icon-button--primary"
              type="button"
              aria-label={state.isPlaying ? 'Pause' : 'Play'}
              disabled={!state.song}
              onClick={() => send({ type: 'toggle' })}
            >
              <Icon name={state.isPlaying ? 'pause' : 'play'} size={17} />
            </button>
            <button
              className="overlay-icon-button"
              type="button"
              aria-label="Next track"
              disabled={!state.canNext}
              onClick={() => send({ type: 'next' })}
            >
              <Icon name="skipNext" size={16} />
            </button>
            <span className="overlay-time">{formatTime(clamped)} / {formatTime(duration)}</span>
            <div className="overlay-volume">
              <Icon name={state.volume === 0 ? 'volumeMute' : 'volume'} size={14} />
              <input
                type="range"
                aria-label="Overlay volume"
                min={0}
                max={1}
                step={0.02}
                value={state.volume}
                onChange={(event) => send({ type: 'setVolume', volume: Number(event.currentTarget.value) })}
              />
            </div>
          </div>
        ) : null}
      </section>
    </div>
  )
}
