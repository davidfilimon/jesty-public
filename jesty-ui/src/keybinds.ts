import { useCallback, useEffect, useState } from 'react'
import { desktopBridgeAvailable, desktopBridgeHeaders } from './desktopBridge'

export type KeybindAction =
  | 'playPause'
  | 'previous'
  | 'next'
  | 'toggleMiniPlayer'
  | 'volumeUp'
  | 'volumeDown'

export interface KeybindSettings {
  /** KeyboardEvent.code for the action, or null when disabled. */
  playPause: string | null
  previous: string | null
  next: string | null
  toggleMiniPlayer: string | null
  volumeUp: string | null
  volumeDown: string | null
}

export const keybindActions: ReadonlyArray<{ id: KeybindAction; label: string }> = [
  { id: 'playPause', label: 'Play / pause' },
  { id: 'previous', label: 'Previous track' },
  { id: 'next', label: 'Next track' },
  { id: 'toggleMiniPlayer', label: 'Show / hide mini player' },
  { id: 'volumeUp', label: 'Volume up' },
  { id: 'volumeDown', label: 'Volume down' },
]

const storageKey = 'jesty-keybinds'
const settingsEvent = 'jesty-keybinds'
const codePattern = /^[A-Za-z0-9]{1,32}$/

export const defaultKeybindSettings: KeybindSettings = {
  playPause: 'F8',
  previous: 'F7',
  next: 'F9',
  toggleMiniPlayer: 'F6',
  volumeUp: 'F11',
  volumeDown: 'F10',
}

const normalizeBinding = (value: unknown, fallback: string | null): string | null => {
  if (value === null) return null
  if (typeof value === 'string' && codePattern.test(value)) return value
  return fallback
}

export function normalizeKeybindSettings(value: unknown): KeybindSettings {
  if (!value || typeof value !== 'object') return defaultKeybindSettings
  const raw = value as Partial<Record<KeybindAction, unknown>>
  return {
    playPause: raw.playPause === undefined
      ? defaultKeybindSettings.playPause
      : normalizeBinding(raw.playPause, defaultKeybindSettings.playPause),
    previous: raw.previous === undefined
      ? defaultKeybindSettings.previous
      : normalizeBinding(raw.previous, defaultKeybindSettings.previous),
    next: raw.next === undefined
      ? defaultKeybindSettings.next
      : normalizeBinding(raw.next, defaultKeybindSettings.next),
    toggleMiniPlayer: raw.toggleMiniPlayer === undefined
      ? defaultKeybindSettings.toggleMiniPlayer
      : normalizeBinding(raw.toggleMiniPlayer, defaultKeybindSettings.toggleMiniPlayer),
    volumeUp: raw.volumeUp === undefined
      ? defaultKeybindSettings.volumeUp
      : normalizeBinding(raw.volumeUp, defaultKeybindSettings.volumeUp),
    volumeDown: raw.volumeDown === undefined
      ? defaultKeybindSettings.volumeDown
      : normalizeBinding(raw.volumeDown, defaultKeybindSettings.volumeDown),
  }
}

export function readKeybindSettings(): KeybindSettings {
  try {
    const raw = localStorage.getItem(storageKey)
    return raw ? normalizeKeybindSettings(JSON.parse(raw)) : defaultKeybindSettings
  } catch {
    return defaultKeybindSettings
  }
}

export function writeKeybindSettings(settings: KeybindSettings): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify(normalizeKeybindSettings(settings)))
  } catch {
    // Storage can be refused in private mode; the change lasts for the session.
  }
  window.dispatchEvent(new Event(settingsEvent))
}

async function postKeybindBridge(path: string, body: unknown): Promise<void> {
  if (!desktopBridgeAvailable()) return
  try {
    await fetch(path, {
      method: 'POST',
      headers: desktopBridgeHeaders({ 'Content-Type': 'application/json' }),
      body: JSON.stringify(body),
    })
  } catch {
    // The shell may be restarting; the next setting change syncs again.
  }
}

/** Sends the saved shortcuts to the desktop shell so they work globally. */
export async function syncDesktopKeybinds(settings: KeybindSettings): Promise<void> {
  await postKeybindBridge('/__keybinds/sync', {
    bindings: normalizeKeybindSettings(settings),
  })
}

/** Pauses the native global shortcuts while the settings card records a key. */
export async function setDesktopKeybindsSuspended(suspended: boolean): Promise<void> {
  await postKeybindBridge('/__keybinds/suspend', { suspended })
}

export function useKeybindSettings(): [
  KeybindSettings,
  (patch: Partial<KeybindSettings>) => void,
] {
  const [settings, setSettings] = useState(readKeybindSettings)

  useEffect(() => {
    const refresh = () => setSettings(readKeybindSettings())
    window.addEventListener(settingsEvent, refresh)
    window.addEventListener('storage', refresh)
    return () => {
      window.removeEventListener(settingsEvent, refresh)
      window.removeEventListener('storage', refresh)
    }
  }, [])

  useEffect(() => {
    void syncDesktopKeybinds(settings)
  }, [settings])

  const update = useCallback((patch: Partial<KeybindSettings>) => {
    writeKeybindSettings({ ...readKeybindSettings(), ...patch })
  }, [])

  return [settings, update]
}

/** A short printable label for a KeyboardEvent.code such as F7 or KeyP. */
export function keybindLabel(code: string | null): string {
  if (!code) return 'Not set'
  if (code.startsWith('Key') && code.length === 4) return code.slice(3)
  if (code.startsWith('Digit') && code.length === 6) return code.slice(5)
  if (code.startsWith('Numpad') && code.length > 6) return `Num ${code.slice(6)}`
  if (/^F[0-9]{1,2}$/.test(code)) return code
  const names: Record<string, string> = {
    Space: 'Space',
    Enter: 'Enter',
    Comma: ',',
    Period: '.',
    Slash: '/',
    Semicolon: ';',
    Quote: "'",
    BracketLeft: '[',
    BracketRight: ']',
    Backslash: '\\',
    Minus: '-',
    Equal: '=',
    Backquote: '`',
    ArrowUp: '↑',
    ArrowDown: '↓',
    ArrowLeft: '←',
    ArrowRight: '→',
    MediaTrackNext: 'Media next',
    MediaTrackPrevious: 'Media previous',
    MediaPlayPause: 'Media play/pause',
    MediaStop: 'Media stop',
    Insert: 'Insert',
    Home: 'Home',
    End: 'End',
    PageUp: 'Page up',
    PageDown: 'Page down',
  }
  return names[code] ?? code
}

const modifierCodes = new Set([
  'ShiftLeft',
  'ShiftRight',
  'ControlLeft',
  'ControlRight',
  'AltLeft',
  'AltRight',
  'MetaLeft',
  'MetaRight',
  'CapsLock',
  'Fn',
  'FnLock',
  'ContextMenu',
])

/**
 * The key code that can be assigned from a keydown event. Modifier-only keys,
 * Escape/Tab/Space and modifier chords are reserved for the UI or the browser.
 */
export function recordableKeyCode(event: KeyboardEvent): string | null {
  const code = event.code
  if (!code || modifierCodes.has(code)) return null
  if (code === 'Escape' || code === 'Backspace' || code === 'Delete' || code === 'Tab' || code === 'Space') {
    return null
  }
  if (event.ctrlKey || event.metaKey || event.altKey) return null
  return codePattern.test(code) ? code : null
}
