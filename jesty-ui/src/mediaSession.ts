import type { Song } from './api'

interface MediaSessionHandlers {
  play: () => void
  pause: () => void
  previous: () => void
  next: () => void
  seek: (time: number) => void
}

function mediaSessionAvailable(): boolean {
  return typeof navigator !== 'undefined'
    && 'mediaSession' in navigator
    && typeof MediaMetadata !== 'undefined'
}

/** Registers the hardware/widget buttons (play, pause, next, previous, seek). */
export function setMediaSessionHandlers(
  handlers: MediaSessionHandlers,
  options: { trackButtons?: boolean } = {},
): () => void {
  if (!mediaSessionAvailable()) {
    return () => undefined
  }

  const trackButtons = options.trackButtons ?? true
  const session = navigator.mediaSession
  const set = (action: MediaSessionAction, handler: MediaSessionActionHandler | null) => {
    try {
      session.setActionHandler(action, handler)
    } catch {
      // Not every action is supported by every browser.
    }
  }

  set('play', () => handlers.play())
  set('pause', () => handlers.pause())
  if (trackButtons) {
    set('previoustrack', () => handlers.previous())
    set('nexttrack', () => handlers.next())
  }
  set('seekto', (details) => {
    if (typeof details.seekTime === 'number') {
      handlers.seek(details.seekTime)
    }
  })

  return () => {
    const actions: MediaSessionAction[] = ['play', 'pause', 'seekto']
    if (trackButtons) actions.push('previoustrack', 'nexttrack')
    for (const action of actions) {
      set(action, null)
    }
  }
}

/** The declared MIME has to match the data URL, or WebKit may skip the artwork. */
function artworkType(url: string): string {
  if (url.startsWith('data:image/png')) return 'image/png'
  if (url.startsWith('data:image/webp')) return 'image/webp'
  if (url.startsWith('data:image/gif')) return 'image/gif'
  return 'image/jpeg'
}

/** Publishes the track to the OS now playing widget (Control Center, notch...). */
export function setMediaSessionTrack(song: Song, artworkUrl: string | null): void {
  if (!mediaSessionAvailable()) {
    return
  }

  navigator.mediaSession.metadata = new MediaMetadata({
    title: song.title,
    artist: song.artist ?? '',
    album: song.album ?? 'Jesty',
    artwork: artworkUrl
      ? [{ src: artworkUrl, sizes: '512x512', type: artworkType(artworkUrl) }]
      : [],
  })
}

export function setMediaSessionPlaybackState(state: MediaSessionPlaybackState): void {
  if (!mediaSessionAvailable()) {
    return
  }
  navigator.mediaSession.playbackState = state
}

export function setMediaSessionPosition(position: number, duration: number): void {
  if (!mediaSessionAvailable() || !Number.isFinite(duration) || duration <= 0) {
    return
  }

  try {
    navigator.mediaSession.setPositionState({
      duration,
      position: Math.min(Math.max(position, 0), duration),
      playbackRate: 1,
    })
  } catch {
    // Some browsers reject position state for unsupported durations.
  }
}

export function clearMediaSession(): void {
  if (!mediaSessionAvailable()) {
    return
  }
  navigator.mediaSession.metadata = null
  navigator.mediaSession.playbackState = 'none'
}
