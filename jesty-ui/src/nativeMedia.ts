import { desktopBridgeHeaders } from './desktopBridge'

interface NativeWindow extends Window {
  __JESTY_NATIVE_MEDIA__?: boolean
  __JESTY_DESKTOP__?: boolean
}

export interface NativeMediaState {
  canPrevious: boolean
  canNext: boolean
  canSeek: boolean
  canLike: boolean
  liked: boolean
  canShuffle: boolean
  shuffle: boolean
  playing: boolean
  position?: number
  duration?: number
  /** Shown as the taskbar thumbnail title/caption while a track is active. */
  title?: string
  artist?: string
  album?: string
  /** Public image URL for Discord Rich Presence; empty string clears the artwork. */
  coverUrl?: string
  discordPresence?: boolean
  /** Re-assert commands shortly after playback starts so WKWebView cannot clear them. */
  reassert?: boolean
}

/**
 * True inside the macOS desktop shell, where `media.rs` registers the full
 * `MPRemoteCommandCenter` set (including next/previous, like and shuffle) and
 * forwards clicks here via `window.__jestyMediaEvent`.
 */
export function nativeMediaAvailable(): boolean {
  return typeof window !== 'undefined' && (window as NativeWindow).__JESTY_NATIVE_MEDIA__ === true
}

/** True inside any Tauri desktop shell (macOS, Windows, Linux). */
export function desktopShellAvailable(): boolean {
  return typeof window !== 'undefined' && (window as NativeWindow).__JESTY_DESKTOP__ === true
}

/**
 * Pushes the current button/toggle state (previous/next, liked heart, shuffle)
 * to the desktop shell over the same loopback origin. macOS mirrors it onto
 * MPRemoteCommandCenter; Windows uses it for the taskbar thumbnail buttons.
 * No-op in the browser.
 */
export function syncNativeMediaState(state: NativeMediaState): void {
  if (!nativeMediaAvailable() && !desktopShellAvailable()) return
  void fetch('/__media/state', {
    method: 'POST',
    headers: desktopBridgeHeaders({ 'Content-Type': 'application/json' }),
    body: JSON.stringify(state),
  }).catch(() => undefined)
}

/**
 * Updates only the elapsed time and duration the shell publishes to
 * `MPNowPlayingInfoCenter`. Called instead of `mediaSession.setPositionState`
 * on macOS: that call makes WebKit rewrite `MPRemoteCommandCenter` every second
 * and drop the host's next/previous/like/shuffle commands.
 */
export function syncNativeMediaPosition(position: number, duration: number): void {
  if (!nativeMediaAvailable()) return
  void fetch('/__media/state', {
    method: 'POST',
    headers: desktopBridgeHeaders({ 'Content-Type': 'application/json' }),
    body: JSON.stringify({ position, duration }),
  }).catch(() => undefined)
}
