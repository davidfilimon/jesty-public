import { useCallback, useEffect, useState } from 'react'
import { desktopBridgeAvailable, desktopBridgeHeaders } from './desktopBridge'

export type KeybindAction =
  | 'playPause'
  | 'previous'
  | 'next'
  | 'toggleOverlay'
  | 'volumeUp'
  | 'volumeDown'

export interface KeybindSettings {
  /** KeyboardEvent.code for the action, or null when disabled. */
  playPause: string | null
  previous: string | null
  next: string | null
  toggleOverlay: string | null
  volumeUp: string | null
  volumeDown: string | null
}

export const keybindActions: ReadonlyArray<{ id: KeybindAction; label: string }> = [
  { id: 'playPause', label: 'Play / pause' },
  { id: 'previous', label: 'Previous track' },
  { id: 'next', label: 'Next track' },
  { id: 'toggleOverlay', label: 'Show / hide overlay' },
  { id: 'volumeUp', label: 'Volume up' },
  { id: 'volumeDown', label: 'Volume down' },
]

const storageKey = 'jesty-keybinds'
const settingsEvent = 'jesty-keybinds'
const codePattern = /^[A-Za-z0-9]{1,32}$/

export type KeybindModifier = 'Meta' | 'Ctrl' | 'Alt' | 'Shift'

export interface KeybindChord {
  modifiers: KeybindModifier[]
  code: string
}

const modifierOrder: KeybindModifier[] = ['Meta', 'Ctrl', 'Alt', 'Shift']
const modifierAliases: Record<string, KeybindModifier> = {
  Meta: 'Meta',
  Ctrl: 'Ctrl',
  Control: 'Ctrl',
  Alt: 'Alt',
  Shift: 'Shift',
}

export const defaultKeybindSettings: KeybindSettings = {
  playPause: 'F8',
  previous: 'F7',
  next: 'F9',
  toggleOverlay: 'Alt+Shift+KeyJ',
  volumeUp: 'F11',
  volumeDown: 'F10',
}

export function parseKeybind(value: string | null | undefined): KeybindChord | null {
  if (!value) return null
  const parts = value.split('+')
  const code = parts.pop()
  if (!code || !codePattern.test(code)) return null
  const modifiers = new Set<KeybindModifier>()
  for (const part of parts) {
    const modifier = modifierAliases[part]
    if (!modifier || modifiers.has(modifier)) return null
    modifiers.add(modifier)
  }
  return {
    modifiers: modifierOrder.filter((modifier) => modifiers.has(modifier)),
    code,
  }
}

function formatKeybind(chord: KeybindChord): string {
  return [...chord.modifiers, chord.code].join('+')
}

const normalizeBinding = (value: unknown, fallback: string | null): string | null => {
  if (value === null) return null
  if (typeof value !== 'string') return fallback
  const chord = parseKeybind(value)
  return chord ? formatKeybind(chord) : fallback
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
    toggleOverlay: raw.toggleOverlay === undefined
      ? defaultKeybindSettings.toggleOverlay
      : normalizeBinding(raw.toggleOverlay, defaultKeybindSettings.toggleOverlay),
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

export interface KeybindSyncError {
  action?: KeybindAction
  key?: string
  error: string
}

export interface KeybindSyncStatus {
  backend?: string
  registered: KeybindAction[]
  errors: KeybindSyncError[]
}

const syncStatusEvent = 'jesty-keybinds-status'
let lastSyncStatus: KeybindSyncStatus | null = null

function publishSyncStatus(status: KeybindSyncStatus | null) {
  lastSyncStatus = status
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new Event(syncStatusEvent))
  }
}

function parseSyncStatus(raw: unknown): KeybindSyncStatus | null {
  if (!raw || typeof raw !== 'object') return null
  const value = raw as {
    backend?: unknown
    registered?: unknown
    errors?: unknown
  }
  const registered = Array.isArray(value.registered)
    ? value.registered.filter((item): item is KeybindAction => typeof item === 'string')
    : []
  const errors: KeybindSyncError[] = Array.isArray(value.errors)
    ? value.errors
        .filter((item): item is Record<string, unknown> => Boolean(item && typeof item === 'object'))
        .map((item) => ({
          ...(typeof item.action === 'string' ? { action: item.action as KeybindAction } : {}),
          ...(typeof item.key === 'string' ? { key: item.key } : {}),
          error: typeof item.error === 'string' ? item.error : 'Could not register shortcut',
        }))
    : []
  return {
    ...(typeof value.backend === 'string' ? { backend: value.backend } : {}),
    registered,
    errors,
  }
}

async function postKeybindBridge(path: string, body: unknown): Promise<Response | null> {
  if (!desktopBridgeAvailable()) return null
  try {
    return (await fetch(path, {
      method: 'POST',
      headers: desktopBridgeHeaders({ 'Content-Type': 'application/json' }),
      body: JSON.stringify(body),
    })) ?? null
  } catch {
    // The shell may be restarting; the next setting change syncs again.
    return null
  }
}

/** Sends the saved shortcuts to the desktop shell so they work globally. */
export async function syncDesktopKeybinds(
  settings: KeybindSettings,
  options?: { resume?: boolean },
): Promise<KeybindSyncStatus | null> {
  const payload: Record<string, unknown> = {
    bindings: normalizeKeybindSettings(settings),
  }
  if (options?.resume) payload.resume = true
  const response = await postKeybindBridge('/__keybinds/sync', payload)
  if (!response || typeof response.json !== 'function' || !response.ok) return null
  try {
    const status = parseSyncStatus(await response.json())
    if (status) publishSyncStatus(status)
    return status
  } catch {
    return null
  }
}

/** Pauses the native global shortcuts while the settings card records a key. */
export async function setDesktopKeybindsSuspended(suspended: boolean): Promise<void> {
  await postKeybindBridge('/__keybinds/suspend', { suspended })
}

export function useKeybindSyncStatus(): KeybindSyncStatus | null {
  const [status, setStatus] = useState<KeybindSyncStatus | null>(() => lastSyncStatus)
  useEffect(() => {
    const refresh = () => setStatus(lastSyncStatus)
    window.addEventListener(syncStatusEvent, refresh)
    return () => window.removeEventListener(syncStatusEvent, refresh)
  }, [])
  return status
}

export function useKeybindSettings(options?: { resumeOnMount?: boolean }): [
  KeybindSettings,
  (patch: Partial<KeybindSettings>) => void,
] {
  const [settings, setSettings] = useState(readKeybindSettings)
  const resumeOnMount = options?.resumeOnMount === true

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
    void syncDesktopKeybinds(settings, resumeOnMount ? { resume: true } : undefined)
  }, [resumeOnMount, settings])

  const update = useCallback((patch: Partial<KeybindSettings>) => {
    writeKeybindSettings({ ...readKeybindSettings(), ...patch })
  }, [])

  return [settings, update]
}

function keyCodeLabel(code: string): string {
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

function isApplePlatform(): boolean {
  if (typeof navigator === 'undefined') return false
  const platform = `${navigator.platform ?? ''} ${navigator.userAgent ?? ''}`
  return /mac|iphone|ipad|ipod/i.test(platform)
}

function metaModifierLabel(): string {
  if (typeof navigator === 'undefined') return 'Meta'
  if (isApplePlatform()) return 'Cmd'
  if (/win/i.test(navigator.platform ?? '')) return 'Win'
  return 'Super'
}

function modifierLabel(modifier: KeybindModifier): string {
  if (modifier === 'Meta') return metaModifierLabel()
  // macOS shows Alt as Option, matching the keyboard legend.
  if (modifier === 'Alt' && isApplePlatform()) return 'Option'
  return modifier
}

/** A short printable label for a KeyboardEvent.code or chord such as F7 or Ctrl+Shift+KeyP. */
export function keybindLabel(code: string | null): string {
  if (!code) return 'Not set'
  const chord = parseKeybind(code)
  if (!chord) return code
  const base = keyCodeLabel(chord.code)
  if (chord.modifiers.length === 0) return base
  return [...chord.modifiers.map(modifierLabel), base].join('+')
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

/** True for a keydown that only pressed a modifier, which cannot be a shortcut by itself. */
export function isModifierKeyCode(code: string): boolean {
  return modifierCodes.has(code)
}

/**
 * The key code (or modifier chord) that can be assigned from a keydown event.
 * Modifier-only keys and Escape/Tab/Space remain reserved for the UI or browser.
 */
export function recordableKeyCode(event: KeyboardEvent): string | null {
  const code = event.code
  if (!code || modifierCodes.has(code)) return null
  if (code === 'Escape' || code === 'Backspace' || code === 'Delete' || code === 'Tab' || code === 'Space') {
    return null
  }
  if (!codePattern.test(code)) return null
  const modifiers: KeybindModifier[] = []
  if (event.metaKey) modifiers.push('Meta')
  if (event.ctrlKey) modifiers.push('Ctrl')
  if (event.altKey) modifiers.push('Alt')
  if (event.shiftKey) modifiers.push('Shift')
  return formatKeybind({ modifiers, code })
}
