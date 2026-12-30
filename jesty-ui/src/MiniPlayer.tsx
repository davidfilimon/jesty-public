import {
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent as ReactKeyboardEvent,
  type MouseEvent as ReactMouseEvent,
  type PointerEvent as ReactPointerEvent,
} from 'react'
import { CoverArt } from './CoverArt'
import { Icon } from './Icon'
import { JestyLogo } from './Logo'
import { coverKeys, getCachedCover, loadSongCover } from './coverCache'
import type { Song } from './api'
import { parseLrc, type LyricLine } from './lrc'
import { SwipeableSongRow } from './SongSwipe'
import {
  emptyMiniPlaybackState,
  MINI_COLLAPSED_HEIGHT,
  MINI_PANEL_HEIGHT,
  MINI_WIDTH,
  miniPlayerChannelName,
  showMainWindow,
  type HostToMiniMessage,
  type MiniLyricsPayload,
  type MiniPanelPlacement,
  type MiniPlaybackState,
  type MiniQueueTuner,
  type MiniSong,
  type MiniToHostMessage,
} from './miniPlayerBridge'
import './MiniPlayer.css'
import {
  readOverlayLocked,
  resizeOverlay,
  setOverlayFocusable,
  startOverlayWindowDrag,
  writeOverlayLocked,
} from './overlayBridge'

type MiniPanel = 'queue' | 'lyrics' | 'party' | null

export interface MiniPlayerProps {
  /** Leaves interactive mode and returns the overlay to click-through. */
  onExit?: () => void
}

/** The full player surface shown inside the interactive overlay window. */

const tuners: Array<{ id: MiniQueueTuner; label: string }> = [
  { id: 'all', label: 'All' },
  { id: 'similar', label: 'Similar' },
  { id: 'same', label: 'Same type' },
  { id: 'familiar', label: 'Familiar' },
  { id: 'discover', label: 'Discover' },
]

function formatTime(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return '0:00'
  const total = Math.floor(seconds)
  const minutes = Math.floor(total / 60)
  const rest = total % 60
  return `${minutes}:${rest.toString().padStart(2, '0')}`
}

function MiniCover({
  songId,
  accessToken,
}: {
  songId: string
  accessToken: string | null
}) {
  const key = coverKeys.song(songId)
  const [url, setUrl] = useState<string | null>(() => getCachedCover(key))

  useEffect(() => {
    setUrl(getCachedCover(key))
    if (!accessToken) return
    let active = true
    void loadSongCover(accessToken, songId).then((resolved) => {
      if (active && resolved) setUrl(resolved)
    })
    return () => {
      active = false
    }
  }, [accessToken, key, songId])

  return url
    ? <img className="mini-cover" src={url} alt="" draggable={false} />
    : (
      <span className="mini-cover mini-cover--empty" aria-hidden="true">
        <Icon name="music" size={22} />
      </span>
    )
}

function searchSongLabel(song: MiniSong): string {
  return song.artist ? `${song.title} — ${song.artist}` : song.title
}

function miniSongAsSong(song: MiniSong): Song {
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

function MiniSongCover({
  song,
  accessToken,
}: {
  song: MiniSong
  accessToken: string | null
}) {
  if (!accessToken) {
    return (
      <span className="mini-queue-cover" aria-hidden="true">
        <Icon name="music" size={16} />
      </span>
    )
  }
  return <CoverArt song={miniSongAsSong(song)} accessToken={accessToken} size="sm" />
}

export default function MiniPlayer({ onExit }: MiniPlayerProps) {
  // On Windows the overlay is non-activating so it does not alt-tab a game;
  // text fields temporarily enable keyboard focus while they are being used.
  function setHostFocus(focusable: boolean) {
    void setOverlayFocusable(focusable)
  }
  const [state, setState] = useState<MiniPlaybackState>(emptyMiniPlaybackState)
  const [queue, setQueue] = useState<MiniSong[]>([])
  const [queueIndex, setQueueIndex] = useState(-1)
  const [queueName, setQueueName] = useState('')
  const [panel, setPanel] = useState<MiniPanel>(null)
  const [panelPlacement, setPanelPlacement] = useState<MiniPanelPlacement>('down')
  const panelPlacementRef = useRef<MiniPanelPlacement>('down')
  const [volumeOpen, setVolumeOpen] = useState(false)
  const [locked, setLocked] = useState(readOverlayLocked)
  const [activeLyricIndex, setActiveLyricIndex] = useState(-1)
  const [search, setSearch] = useState('')
  const [results, setResults] = useState<MiniSong[]>([])
  const [searching, setSearching] = useState(false)
  const [lyrics, setLyrics] = useState<MiniLyricsPayload | null>(null)
  const [lyricsError, setLyricsError] = useState('')
  const [lyricsLoading, setLyricsLoading] = useState(false)
  const [copied, setCopied] = useState(false)
  const [dragVolume, setDragVolume] = useState<number | null>(null)
  const [partyCode, setPartyCode] = useState('')

  const channelRef = useRef<BroadcastChannel | null>(null)
  const currentSongId = state.song?.id ?? null
  const currentSongIdRef = useRef<string | null>(currentSongId)
  currentSongIdRef.current = currentSongId
  const searchRequestRef = useRef(0)
  const resizeRequestRef = useRef(0)
  const copiedTimerRef = useRef<number | null>(null)
  const lyricsScrollRef = useRef<HTMLDivElement>(null)
  const headerRef = useRef<HTMLElement>(null)
  const nowRef = useRef<HTMLDivElement>(null)
  const panelContentRef = useRef<HTMLDivElement>(null)
  const volumeTrackRef = useRef<HTMLDivElement>(null)
  const draggingVolumeRef = useRef(false)
  const volumeSendTimerRef = useRef<number | null>(null)
  const pendingVolumeRef = useRef<number | null>(null)
  const positionRef = useRef(0)
  const durationRef = useRef(0)
  const isRadioRef = useRef(false)
  const seekSliderRef = useRef<HTMLInputElement>(null)
  const timeLabelRef = useRef<HTMLSpanElement>(null)
  const syncedLinesRef = useRef<LyricLine[]>([])
  const activeLyricIndexRef = useRef(-1)
  const baseRef = useRef({
    position: 0,
    at: Date.now(),
    playing: false,
    duration: 0,
  })

  function send(message: MiniToHostMessage) {
    try {
      channelRef.current?.postMessage(message)
    } catch {
      // The main window may be restarting; the channel reconnects on reload.
    }
  }

  async function resizePanel(width: number, height: number) {
    const request = ++resizeRequestRef.current
    const placement = await resizeOverlay(width, height)
    if (request !== resizeRequestRef.current || placement === panelPlacementRef.current) return
    panelPlacementRef.current = placement
    setPanelPlacement(placement)
  }

  useEffect(() => {
    const applyTheme = () => {
      try {
        document.documentElement.dataset.theme =
          localStorage.getItem('jesty-theme') === 'light' ? 'light' : 'dark'
      } catch {
        document.documentElement.dataset.theme = 'dark'
      }
    }
    applyTheme()
    window.addEventListener('storage', applyTheme)
    return () => window.removeEventListener('storage', applyTheme)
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
          if (!next.authenticated) {
            setQueue([])
            setQueueIndex(-1)
            setQueueName('')
          }
          const at = Date.now()
          baseRef.current = {
            position: next.position,
            at,
            playing: next.isPlaying,
            duration: next.duration,
          }
          durationRef.current = Number.isFinite(next.duration) && next.duration > 0 ? next.duration : 0
          isRadioRef.current = next.isRadio
          paintPosition(next.position)
          break
        }
        case 'position': {
          const at = Date.now()
          baseRef.current = {
            position: message.position,
            at,
            playing: message.playing,
            duration: message.duration,
          }
          durationRef.current = Number.isFinite(message.duration) && message.duration > 0
            ? message.duration
            : 0
          paintPosition(message.position)
          break
        }
        case 'queue':
          setQueue(message.queue)
          setQueueIndex(message.index)
          setQueueName(message.name)
          break
        case 'search-results':
          if (message.requestId === searchRequestRef.current) {
            setResults(message.results)
            setSearching(false)
          }
          break
        case 'lyrics':
          if (message.songId === currentSongIdRef.current) {
            setLyrics(message.lyrics)
            setLyricsError(message.error ?? '')
            setLyricsLoading(false)
          }
          break
      }
    }
    channel.postMessage({ type: 'hello' } satisfies MiniToHostMessage)
    const hello = () => {
      try {
        channel.postMessage({ type: 'hello' } satisfies MiniToHostMessage)
      } catch {
        // ignore
      }
    }
    window.addEventListener('focus', hello)
    return () => {
      window.removeEventListener('focus', hello)
      channel.onmessage = null
      channel.close()
      channelRef.current = null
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
      paintPosition(next)
    }, 250)
    return () => window.clearInterval(timer)
  }, [])

  useEffect(() => {
    if (panel === 'party') return
    void resizePanel(MINI_WIDTH, panel ? MINI_PANEL_HEIGHT : MINI_COLLAPSED_HEIGHT)
  }, [panel])

  // The party panel grows with its content instead of always reserving the
  // tall queue/lyrics height; its member list caps and scrolls inside it.
  useLayoutEffect(() => {
    if (panel !== 'party') return
    const measure = () => {
      const content = panelContentRef.current
      if (!content) return
      const children = Array.from(content.children) as HTMLElement[]
      const contentHeight = children.reduce(
        (total, child) => total + child.getBoundingClientRect().height,
        0,
      ) + 8 * Math.max(0, children.length - 1)
      const chromeHeight = (headerRef.current?.offsetHeight ?? 28)
        + (nowRef.current?.offsetHeight ?? 90)
      const desired = Math.min(
        MINI_PANEL_HEIGHT,
        Math.max(MINI_COLLAPSED_HEIGHT + 60, Math.ceil(chromeHeight + 1 + 20 + contentHeight) + 2),
      )
      void resizePanel(MINI_WIDTH, desired)
    }
    measure()
    const timer = window.setTimeout(measure, 0)
    return () => window.clearTimeout(timer)
  }, [
    panel,
    state.party?.code,
    state.party?.members.length,
    state.partyBusy,
    state.partyError,
    state.partyNotice,
  ])

  useEffect(() => {
    if (!draggingVolumeRef.current) setDragVolume(null)
  }, [state.volume])

  useEffect(() => {
    if (!volumeOpen) return
    function closeVolume() {
      draggingVolumeRef.current = false
      setDragVolume(null)
      setVolumeOpen(false)
    }
    function onPointerDown(event: PointerEvent) {
      // SVG icons are Elements but not HTMLElements; use Element.closest so a
      // click on the volume icon is not mistaken for an outside click.
      const target = event.target instanceof Element ? event.target : null
      if (target?.closest('.mini-volume-popover, .mini-control--volume')) return
      closeVolume()
    }
    function onWindowBlur() {
      // Clicking the desktop, another app or the main window never reaches the
      // webview as a pointer event, but the overlay loses focus.
      closeVolume()
    }
    function onVisibilityChange() {
      if (document.visibilityState === 'hidden') closeVolume()
    }
    window.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('blur', onWindowBlur)
    window.addEventListener('pagehide', onWindowBlur)
    document.addEventListener('visibilitychange', onVisibilityChange)
    return () => {
      window.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('blur', onWindowBlur)
      window.removeEventListener('pagehide', onWindowBlur)
      document.removeEventListener('visibilitychange', onVisibilityChange)
    }
  }, [volumeOpen])

  useEffect(() => {
    if (panel !== 'lyrics') return
    if (!currentSongId) {
      setLyrics(null)
      setLyricsError('')
      setLyricsLoading(false)
      return
    }
    setLyrics(null)
    setLyricsError('')
    setLyricsLoading(true)
    send({ type: 'requestLyrics', songId: currentSongId })
  }, [panel, currentSongId])

  useEffect(() => {
    const query = search.trim()
    if (!query) {
      setResults([])
      setSearching(false)
      return
    }
    setSearching(true)
    const timer = window.setTimeout(() => {
      const requestId = searchRequestRef.current + 1
      searchRequestRef.current = requestId
      send({ type: 'search', requestId, query })
    }, 140)
    return () => window.clearTimeout(timer)
  }, [search])

  useEffect(() => () => {
    if (copiedTimerRef.current) window.clearTimeout(copiedTimerRef.current)
    if (volumeSendTimerRef.current !== null) window.clearTimeout(volumeSendTimerRef.current)
    void setOverlayFocusable(false)
  }, [])

  function seek(value: number) {
    const duration = state.duration > 0 ? state.duration : Number.POSITIVE_INFINITY
    const clamped = Math.min(Math.max(value, 0), duration)
    baseRef.current = {
      ...baseRef.current,
      position: clamped,
      at: Date.now(),
    }
    paintPosition(clamped)
    send({ type: 'seek', position: clamped })
  }

  function toggleLock() {
    setLocked((current) => {
      const next = !current
      writeOverlayLocked(next)
      return next
    })
  }

  function startDrag(event: ReactMouseEvent<HTMLElement>) {
    if (locked || event.button !== 0) return
    const target = event.target
    if (target instanceof HTMLElement && target.closest('button, input, select, textarea')) return
    event.preventDefault()
    void startOverlayWindowDrag()
  }

  function togglePanel(next: MiniPanel) {
    setVolumeOpen(false)
    setPanel((current) => (current === next ? null : next))
  }

  async function copyPartyCode() {
    if (!state.party) return
    try {
      await navigator.clipboard.writeText(state.party.code)
      setCopied(true)
      if (copiedTimerRef.current) window.clearTimeout(copiedTimerRef.current)
      copiedTimerRef.current = window.setTimeout(() => setCopied(false), 2_000)
    } catch {
      setCopied(false)
    }
  }

  function openPartyInApp() {
    send({ type: 'openParty' })
    void showMainWindow()
  }

  const volumeValue = dragVolume ?? state.volume

  function volumeFromClientY(clientY: number): number | null {
    const rect = volumeTrackRef.current?.getBoundingClientRect()
    if (!rect || rect.height <= 0) return null
    const fraction = 1 - (clientY - rect.top) / rect.height
    return Math.min(1, Math.max(0, Math.round(fraction * 100) / 100))
  }

  function flushVolume() {
    if (volumeSendTimerRef.current !== null) {
      window.clearTimeout(volumeSendTimerRef.current)
      volumeSendTimerRef.current = null
    }
    const pending = pendingVolumeRef.current
    if (pending === null) return
    pendingVolumeRef.current = null
    send({ type: 'setVolume', volume: pending })
  }

  function applyVolume(next: number, immediate = false) {
    setDragVolume(next)
    pendingVolumeRef.current = next
    if (immediate) {
      flushVolume()
      return
    }
    if (volumeSendTimerRef.current !== null) return
    volumeSendTimerRef.current = window.setTimeout(() => {
      volumeSendTimerRef.current = null
      flushVolume()
    }, 50)
  }

  function handleVolumePointerDown(event: ReactPointerEvent<HTMLDivElement>) {
    if (event.button !== 0) return
    event.preventDefault()
    draggingVolumeRef.current = true
    try {
      event.currentTarget.setPointerCapture(event.pointerId)
    } catch {
      // Pointer capture is best effort (not available in every test webview).
    }
    const next = volumeFromClientY(event.clientY)
    if (next !== null) applyVolume(next, true)
  }

  function handleVolumePointerMove(event: ReactPointerEvent<HTMLDivElement>) {
    if (!draggingVolumeRef.current) return
    const next = volumeFromClientY(event.clientY)
    if (next !== null) applyVolume(next)
  }

  function handleVolumePointerUp(event: ReactPointerEvent<HTMLDivElement>) {
    draggingVolumeRef.current = false
    flushVolume()
    try {
      event.currentTarget.releasePointerCapture(event.pointerId)
    } catch {
      // Nothing to release.
    }
  }

  function adjustVolume(delta: number) {
    applyVolume(Math.min(1, Math.max(0, Math.round((volumeValue + delta) * 100) / 100)), true)
  }

  function handleVolumeKey(event: ReactKeyboardEvent<HTMLDivElement>) {
    if (event.key === 'ArrowUp' || event.key === 'ArrowRight') {
      event.preventDefault()
      adjustVolume(0.02)
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowLeft') {
      event.preventDefault()
      adjustVolume(-0.02)
    } else if (event.key === 'Home') {
      event.preventDefault()
      applyVolume(0, true)
    } else if (event.key === 'End') {
      event.preventDefault()
      applyVolume(1, true)
    }
  }

  const duration = state.duration > 0 ? state.duration : 0
  durationRef.current = duration
  isRadioRef.current = state.isRadio
  const clampedPosition = duration > 0 ? Math.min(positionRef.current, duration) : positionRef.current
  const progressPercent = duration > 0 ? Math.min(100, (clampedPosition / duration) * 100) : 0

  function paintPosition(nextPosition: number) {
    const total = durationRef.current
    const raw = Number.isFinite(nextPosition) ? Math.max(0, nextPosition) : 0
    positionRef.current = total > 0 ? Math.min(raw, total) : raw
    const slider = seekSliderRef.current
    if (slider) {
      slider.value = String(total > 0 ? Math.min(positionRef.current, total) : 0)
      const percent = total > 0 ? Math.min(100, (positionRef.current / total) * 100) : 0
      slider.style.setProperty('--fill', `${percent}%`)
    }
    if (timeLabelRef.current) {
      timeLabelRef.current.textContent = isRadioRef.current
        ? 'Live'
        : formatTime(positionRef.current)
    }
    syncActiveLyric()
  }

  function syncActiveLyric() {
    const lines = syncedLinesRef.current
    let index = -1
    if (lines.length > 0) {
      const target = positionRef.current + 0.2
      for (let i = 0; i < lines.length; i += 1) {
        const line = lines[i]
        if (!line || line.time > target) break
        index = i
      }
    }
    if (index !== activeLyricIndexRef.current) {
      activeLyricIndexRef.current = index
      setActiveLyricIndex(index)
    }
  }

  const queueWindow = useMemo(() => {
    if (queue.length === 0) return []
    const start = Math.max(0, (queueIndex < 0 ? 0 : queueIndex) - 20)
    const end = Math.min(queue.length, start + 160)
    return queue.slice(start, end).map((song, offset) => ({ song, index: start + offset }))
  }, [queue, queueIndex])

  const syncedLines = useMemo(
    () => (lyrics?.syncedLyrics ? parseLrc(lyrics.syncedLyrics) : []),
    [lyrics],
  )
  const plainLines = useMemo(
    () => (lyrics?.plainLyrics
      ? lyrics.plainLyrics
        .split(/\r?\n/)
        .map((line) => line.trim())
        .filter(Boolean)
      : []),
    [lyrics],
  )
  syncedLinesRef.current = syncedLines

  useEffect(() => {
    syncActiveLyric()
  }, [syncedLines])

  useEffect(() => {
    paintPosition(positionRef.current)
  }, [duration, state.isRadio, state.song?.id])

  useEffect(() => {
    const node = lyricsScrollRef.current?.querySelector<HTMLElement>('.mini-lyric--active')
    node?.scrollIntoView?.({ block: 'center', behavior: 'smooth' })
  }, [activeLyricIndex, panel])

  return (
    <div
      className="mini-player"
      data-locked={locked ? 'true' : undefined}
      data-panel-placement={panel ? panelPlacement : undefined}
    >
      <header className="mini-header" ref={headerRef} onMouseDown={startDrag}>
        <button
          className="mini-brand"
          type="button"
          onClick={() => void showMainWindow()}
          title="Open Jesty"
          aria-label="Open Jesty"
        >
          <JestyLogo size={18} />
        </button>
        <div className="mini-window-actions">
          <button
            className="mini-window-button"
            type="button"
            aria-label={locked ? 'Unlock position' : 'Lock position'}
            title={locked ? 'Unlock position' : 'Lock position'}
            aria-pressed={locked}
            onClick={toggleLock}
          >
            <Icon name="lock" size={13} />
          </button>
          <button
            className="mini-window-button"
            type="button"
            aria-label="Lock overlay"
            title="Lock overlay (Esc)"
            onClick={() => onExit?.()}
          >
            <Icon name="close" size={13} />
          </button>
        </div>
      </header>

      <div className="mini-now" ref={nowRef}>
        {state.song ? (
          <MiniCover songId={state.song.id} accessToken={state.accessToken} />
        ) : (
          <span className="mini-cover mini-cover--empty" aria-hidden="true">
            <Icon name="music" size={22} />
          </span>
        )}
        <div className="mini-now__body">
          <div className="mini-now__meta">
            <span className="mini-now__meta-text">
              <strong className="mini-now__title" title={state.song?.title ?? 'Nothing playing'}>
                {state.song ? state.song.title : state.authenticated ? 'Nothing playing' : 'Sign in to Jesty'}
              </strong>
              <span className="mini-now__artist">
                {state.song ? (state.song.artist || 'Unknown artist') : 'Jesty'}
              </span>
            </span>
            <button
              className={`mini-like${state.liked ? ' mini-like--active' : ''}`}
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
          <div className="mini-progress-row">
            <span className="mini-time" ref={timeLabelRef}>
              {state.isRadio ? 'Live' : formatTime(clampedPosition)}
            </span>
            <input
              ref={seekSliderRef}
              className="mini-progress"
              type="range"
              min={0}
              max={Math.max(1, duration)}
              step={1}
              value={duration > 0 ? Math.min(clampedPosition, duration) : 0}
              disabled={!state.canSeek || duration <= 0}
              aria-label="Seek"
              style={{ '--fill': `${progressPercent}%` } as CSSProperties}
              onChange={(event) => seek(Number(event.currentTarget.value))}
            />
            <span className="mini-time">
              {state.isRadio ? 'Radio' : formatTime(duration)}
            </span>
          </div>
          <div className="mini-controls">
            <div className="mini-controls__side mini-controls__side--left">
              <button
                className={`mini-control mini-control--volume${volumeOpen ? ' mini-control--active' : ''}`}
                type="button"
                aria-label="Volume"
                title={state.volume === 0 ? 'Muted' : `Volume ${Math.round(state.volume * 100)}%`}
                aria-expanded={volumeOpen}
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => {
                  setPanel(null)
                  setVolumeOpen((current) => !current)
                }}
              >
                <Icon name={state.volume === 0 ? 'volumeMute' : 'volume'} size={16} />
              </button>
              {volumeOpen && (
                <div className="mini-volume-popover" role="group" aria-label="Volume control">
                  <div
                    className="mini-volume-track"
                    ref={volumeTrackRef}
                    role="slider"
                    tabIndex={0}
                    aria-label="Volume"
                    aria-valuemin={0}
                    aria-valuemax={100}
                    aria-valuenow={Math.round(volumeValue * 100)}
                    onPointerDown={handleVolumePointerDown}
                    onPointerMove={handleVolumePointerMove}
                    onPointerUp={handleVolumePointerUp}
                    onPointerCancel={handleVolumePointerUp}
                    onKeyDown={handleVolumeKey}
                  >
                    <span className="mini-volume-rail" />
                    <span
                      className="mini-volume-fill"
                      style={{ height: `${volumeValue * 100}%` }}
                    />
                    <span
                      className="mini-volume-thumb"
                      style={{ bottom: `${volumeValue * 100}%` }}
                    />
                  </div>
                </div>
              )}
              <button
                className={`mini-control${panel === 'party' || state.party ? ' mini-control--active' : ''}`}
                type="button"
                aria-label="Listening party"
                title={state.party ? `Party ${state.party.code}` : 'Start a listening party'}
                aria-pressed={panel === 'party'}
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => togglePanel('party')}
              >
                <Icon name="party" size={15} />
              </button>
            </div>
            <div className="mini-controls__transport">
              <button
                className="mini-control"
                type="button"
                aria-label="Previous track"
                title="Previous"
                disabled={!state.canPrevious}
                onClick={() => send({ type: 'previous' })}
              >
                <Icon name="skipPrevious" size={16} />
              </button>
              <button
                className="mini-control mini-control--primary"
                type="button"
                aria-label={state.isPlaying ? 'Pause' : 'Play'}
                title={state.isPlaying ? 'Pause' : 'Play'}
                disabled={!state.song}
                onClick={() => send({ type: 'toggle' })}
              >
                <Icon name={state.isPlaying ? 'pause' : 'play'} size={17} />
              </button>
              <button
                className="mini-control"
                type="button"
                aria-label="Next track"
                title="Next"
                disabled={!state.canNext}
                onClick={() => send({ type: 'next' })}
              >
                <Icon name="skipNext" size={16} />
              </button>
            </div>
            <div className="mini-controls__side mini-controls__side--right">
              <button
                className={`mini-control${panel === 'queue' ? ' mini-control--active' : ''}`}
                type="button"
                aria-label="Queue"
                title="Queue"
                aria-pressed={panel === 'queue'}
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => togglePanel('queue')}
              >
                <Icon name="queue" size={15} />
              </button>
              <button
                className={`mini-control${panel === 'lyrics' ? ' mini-control--active' : ''}`}
                type="button"
                aria-label="Lyrics"
                title="Lyrics"
                aria-pressed={panel === 'lyrics'}
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => togglePanel('lyrics')}
              >
                <Icon name="lyrics" size={15} />
              </button>
            </div>
          </div>
        </div>
      </div>

      {panel && (
        <section className={`mini-panel mini-panel--${panel}`} aria-label={
          panel === 'queue'
            ? 'Queue'
            : panel === 'lyrics' ? 'Lyrics' : 'Listening party'
        }>
          <div className="mini-panel__content" ref={panelContentRef}>
          {panel === 'queue' && (
            <>
              <div className="mini-panel__head">
                <strong>Up next</strong>
                <span className="mini-panel__meta">
                  {queue.length > 0
                    ? `${queueName || 'Queue'} · ${queue.length} song${queue.length === 1 ? '' : 's'}`
                    : 'Queue is empty'}
                </span>
              </div>
              {state.tunerAvailable && (
                <div className="mini-tuners" role="group" aria-label="Queue type">
                  {tuners.map((tuner) => (
                    <button
                      key={tuner.id}
                      className={`mini-tuner${state.tuner === tuner.id ? ' mini-tuner--active' : ''}`}
                      type="button"
                      aria-pressed={state.tuner === tuner.id}
                      onClick={() => send({ type: 'setTuner', tuner: tuner.id })}
                    >
                      {tuner.label}
                    </button>
                  ))}
                </div>
              )}
              <label className="mini-search">
                <Icon name="search" size={13} />
                <input
                  type="search"
                  value={search}
                  placeholder="Search songs to add…"
                  aria-label="Search songs to add to the queue"
                  onPointerDown={() => setHostFocus(true)}
                  onFocus={() => setHostFocus(true)}
                  onBlur={() => setHostFocus(false)}
                  onChange={(event) => {
                    setSearch(event.target.value)
                    setResults([])
                  }}
                />
              </label>
              {search.trim().length > 0 && (
                <div className="mini-search-results">
                  {searching && results.length === 0 ? (
                    <p className="mini-empty">Searching…</p>
                  ) : results.length === 0 ? (
                    <p className="mini-empty">No songs found.</p>
                  ) : results.map((song) => (
                    <SwipeableSongRow
                      key={song.id}
                      onQueue={() => send({ type: 'addToQueue', songId: song.id })}
                      onNext={() => send({ type: 'playNext', songId: song.id })}
                    >
                      <div className="mini-result">
                        <MiniSongCover song={song} accessToken={state.accessToken} />
                        <span className="mini-result__text" title={searchSongLabel(song)}>
                          <strong>{song.title}</strong>
                          <small>{song.artist || 'Unknown artist'}</small>
                        </span>
                      </div>
                    </SwipeableSongRow>
                  ))}
                </div>
              )}
              <div className="mini-queue-list">
                {queueWindow.length === 0 ? (
                  <p className="mini-empty">Search above to add a song to the queue.</p>
                ) : queueWindow.map(({ song, index }) => (
                  <div
                    key={`${song.id}-${index}`}
                    className={`mini-queue-row${index === queueIndex ? ' mini-queue-row--current' : ''}`}
                  >
                    <button
                      className="mini-queue-row__play"
                      type="button"
                      title={`Play ${song.title}`}
                      onClick={() => send({ type: 'playIndex', index })}
                    >
                      <span className="mini-queue-row__index">
                        {index === queueIndex
                          ? <Icon name={state.isPlaying ? 'pause' : 'play'} size={12} />
                          : index + 1}
                      </span>
                      <MiniSongCover song={song} accessToken={state.accessToken} />
                      <span className="mini-queue-row__text">
                        <strong>{song.title}</strong>
                        <small>{song.artist || 'Unknown artist'}</small>
                      </span>
                    </button>
                    {index !== queueIndex && !state.party?.isFollowing && (
                      <button
                        className="mini-queue-row__remove"
                        type="button"
                        aria-label={`Remove ${song.title} from the queue`}
                        title="Remove from queue"
                        onClick={() => send({ type: 'removeQueueItem', index })}
                      >
                        <Icon name="close" size={12} />
                      </button>
                    )}
                  </div>
                ))}
              </div>
            </>
          )}

          {panel === 'lyrics' && (
            <>
              <div className="mini-panel__head">
                <strong>Lyrics</strong>
                <span className="mini-panel__meta">
                  {state.song ? state.song.title : 'Nothing playing'}
                </span>
              </div>
              <div className="mini-lyrics" ref={lyricsScrollRef}>
                {!state.song ? (
                  <p className="mini-empty">Play a song to see its lyrics.</p>
                ) : lyricsLoading ? (
                  <p className="mini-empty" role="status">Loading lyrics…</p>
                ) : lyrics?.instrumental ? (
                  <p className="mini-empty">Instrumental track.</p>
                ) : lyricsError ? (
                  <p className="mini-empty">{lyricsError}</p>
                ) : syncedLines.length > 0 ? (
                  syncedLines.map((line, index) => (
                    <p
                      key={`${line.time}-${index}`}
                      className={`mini-lyric${index === activeLyricIndex ? ' mini-lyric--active' : ''}`}
                    >
                      {line.text || '\u00a0'}
                    </p>
                  ))
                ) : plainLines.length > 0 ? (
                  plainLines.map((line, index) => (
                    <p key={`${index}-${line}`} className="mini-lyric mini-lyric--plain">{line}</p>
                  ))
                ) : (
                  <p className="mini-empty">No lyrics available for this song yet.</p>
                )}
              </div>
            </>
          )}

          {panel === 'party' && (
            <>
              <div className="mini-panel__head">
                <strong>Listening party</strong>
                <span className="mini-panel__meta">
                  {state.party
                    ? state.party.isHost ? 'You host' : `Following ${state.party.hostUsername}`
                    : 'Quick party'}
                </span>
              </div>
              {state.party ? (
                <div className="mini-party">
                  <button
                    className="mini-party-code"
                    type="button"
                    onClick={() => void copyPartyCode()}
                    title="Copy party code"
                  >
                    <span>{state.party.code}</span>
                    <small>{copied ? 'Copied' : 'Click to copy'}</small>
                  </button>
                  <p className="mini-party-meta">
                    {state.party.memberCount} listener{state.party.memberCount === 1 ? '' : 's'} in the party
                  </p>
                  {state.party.members.length > 0 && (
                    <ul className="mini-party-members" aria-label="Party members">
                      {state.party.members.map((member, index) => (
                        <li key={`${member.username}-${index}`} className="mini-party-member">
                          <span className="mini-party-member__name">{member.username}</span>
                          {member.isHost && <span className="mini-party-badge">Host</span>}
                          {member.isYou && (
                            <span className="mini-party-badge mini-party-badge--you">You</span>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                  <div className="mini-party-actions">
                    <button className="mini-party-button" type="button" onClick={openPartyInApp}>
                      Open in Jesty
                    </button>
                    <button
                      className="mini-party-button mini-party-button--danger"
                      type="button"
                      disabled={state.partyBusy}
                      onClick={() => send({ type: 'leaveParty' })}
                    >
                      {state.party.isHost ? 'End party' : 'Leave'}
                    </button>
                  </div>
                </div>
              ) : (
                <div className="mini-party">
                  <p className="mini-party-meta">
                    Start a listening party and friends follow your player with a code.
                  </p>
                  <div className="mini-party-actions">
                    <button
                      className="mini-party-button mini-party-button--primary"
                      type="button"
                      disabled={state.partyBusy || !state.authenticated}
                      onClick={() => send({ type: 'startParty' })}
                    >
                      {state.partyBusy ? 'Starting…' : 'Start party'}
                    </button>
                    <button className="mini-party-button" type="button" onClick={openPartyInApp}>
                      Open in Jesty
                    </button>
                  </div>
                  <div className="mini-party-join">
                    <input
                      type="text"
                      value={partyCode}
                      maxLength={12}
                      placeholder="Party code"
                      aria-label="Party code"
                      onPointerDown={() => setHostFocus(true)}
                      onFocus={() => setHostFocus(true)}
                      onBlur={() => setHostFocus(false)}
                      onChange={(event) => {
                        setPartyCode(event.target.value
                          .toUpperCase()
                          .replace(/[^A-Z0-9]/g, '')
                          .slice(0, 12))
                      }}
                      onKeyDown={(event) => {
                        if (event.key === 'Enter' && partyCode.trim().length >= 4) {
                          send({ type: 'joinParty', code: partyCode.trim() })
                        }
                      }}
                    />
                    <button
                      className="mini-party-button"
                      type="button"
                      disabled={state.partyBusy || partyCode.trim().length < 4}
                      onClick={() => send({ type: 'joinParty', code: partyCode.trim() })}
                    >
                      Join
                    </button>
                  </div>
                </div>
              )}
              {state.partyNotice && <p className="mini-party-note">{state.partyNotice}</p>}
              {state.partyError && <p className="mini-party-error" role="alert">{state.partyError}</p>}
            </>
          )}
          </div>
        </section>
      )}
    </div>
  )
}
