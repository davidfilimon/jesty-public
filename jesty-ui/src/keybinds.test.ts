import { renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  keybindLabel,
  normalizeKeybindSettings,
  parseKeybind,
  readKeybindSettings,
  recordableKeyCode,
  setDesktopKeybindsSuspended,
  syncDesktopKeybinds,
  useKeybindSettings,
  writeKeybindSettings,
} from './keybinds'

interface DesktopTestWindow extends Window {
  __JESTY_DESKTOP__?: boolean
  __JESTY_OFFLINE_TOKEN__?: string
}

const desktopWindow = () => window as DesktopTestWindow

afterEach(() => {
  localStorage.clear()
  vi.unstubAllGlobals()
  delete desktopWindow().__JESTY_DESKTOP__
  delete desktopWindow().__JESTY_OFFLINE_TOKEN__
})

describe('keybinds', () => {
  it('uses F7/F8/F9, Alt+Shift+J, F10/F11 as defaults', () => {
    expect(readKeybindSettings()).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F9',
      toggleOverlay: 'Alt+Shift+KeyJ',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('round-trips custom bindings and cleared actions', () => {
    writeKeybindSettings({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleOverlay: 'KeyM',
      volumeUp: 'KeyU',
      volumeDown: 'KeyD',
    })

    expect(readKeybindSettings()).toEqual({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleOverlay: 'KeyM',
      volumeUp: 'KeyU',
      volumeDown: 'KeyD',
    })
  })

  it('falls back to defaults for malformed storage', () => {
    localStorage.setItem(
      'jesty-keybinds',
      JSON.stringify({ playPause: 'not a key!', previous: 42, next: 'F1' }),
    )

    expect(readKeybindSettings()).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F1',
      toggleOverlay: 'Alt+Shift+KeyJ',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('normalizes missing fields to defaults', () => {
    expect(normalizeKeybindSettings({ next: 'F12' })).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F12',
      toggleOverlay: 'Alt+Shift+KeyJ',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('formats readable labels, including modifier combinations', () => {
    expect(keybindLabel('F8')).toBe('F8')
    expect(keybindLabel('KeyP')).toBe('P')
    expect(keybindLabel('Digit1')).toBe('1')
    expect(keybindLabel('Ctrl+Shift+KeyP')).toBe('Ctrl+Shift+P')
    expect(keybindLabel('Ctrl+Alt+Digit1')).toBe('Ctrl+Alt+1')
    expect(keybindLabel(null)).toBe('Not set')
  })

  it('labels Alt as Option on macOS', () => {
    const original = Object.getOwnPropertyDescriptor(window.navigator, 'platform')
    Object.defineProperty(window.navigator, 'platform', {
      configurable: true,
      value: 'MacIntel',
    })
    try {
      expect(keybindLabel('Alt+Shift+KeyJ')).toBe('Option+Shift+J')
    } finally {
      if (original) Object.defineProperty(window.navigator, 'platform', original)
    }
  })

  it('normalizes chord order and rejects malformed chords', () => {
    expect(parseKeybind('Shift+Ctrl+KeyP')).toEqual({
      modifiers: ['Ctrl', 'Shift'],
      code: 'KeyP',
    })
    expect(normalizeKeybindSettings({ next: 'Shift+Ctrl+KeyP' }).next)
      .toBe('Ctrl+Shift+KeyP')
    expect(normalizeKeybindSettings({ next: 'Hyper+KeyP' }).next).toBe('F9')
    expect(normalizeKeybindSettings({ next: 'Ctrl+Ctrl+KeyP' }).next).toBe('F9')
  })

  it('records modifier combinations and rejects reserved keys', () => {
    const key = (code: string, extra: Partial<KeyboardEvent> = {}) =>
      recordableKeyCode({
        code,
        ctrlKey: false,
        metaKey: false,
        altKey: false,
        shiftKey: false,
        ...extra,
      } as KeyboardEvent)

    expect(key('F8')).toBe('F8')
    expect(key('KeyP')).toBe('KeyP')
    expect(key('KeyP', { ctrlKey: true, shiftKey: true })).toBe('Ctrl+Shift+KeyP')
    expect(key('KeyP', { metaKey: true, altKey: true })).toBe('Meta+Alt+KeyP')
    expect(key('MediaTrackNext', { ctrlKey: true })).toBe('Ctrl+MediaTrackNext')
    expect(key('ShiftLeft')).toBeNull()
    expect(key('Escape')).toBeNull()
    expect(key('Space')).toBeNull()
  })

  it('syncs bindings and the bridge token to the desktop shell', async () => {
    desktopWindow().__JESTY_DESKTOP__ = true
    desktopWindow().__JESTY_OFFLINE_TOKEN__ = 'bridge-token'
    const fetchMock = vi.fn().mockResolvedValue(undefined)
    vi.stubGlobal('fetch', fetchMock)

    await syncDesktopKeybinds({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleOverlay: 'KeyM',
      volumeUp: 'KeyU',
      volumeDown: 'KeyD',
    })

    expect(fetchMock).toHaveBeenCalledTimes(1)
    const [path, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(path).toBe('/__keybinds/sync')
    expect(init.method).toBe('POST')
    expect(init.headers).toMatchObject({
      'Content-Type': 'application/json',
      'X-Jesty-Offline-Token': 'bridge-token',
    })
    expect(JSON.parse(String(init.body))).toEqual({
      bindings: {
        playPause: 'KeyP',
        previous: null,
        next: 'MediaTrackNext',
        toggleOverlay: 'KeyM',
        volumeUp: 'KeyU',
        volumeDown: 'KeyD',
      },
    })
  })

  it('does not call the desktop bridge in a browser', async () => {
    const fetchMock = vi.fn().mockResolvedValue(undefined)
    vi.stubGlobal('fetch', fetchMock)

    await syncDesktopKeybinds(readKeybindSettings())
    await setDesktopKeybindsSuspended(true)

    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('suspends and resumes global shortcuts while recording', async () => {
    desktopWindow().__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue(undefined)
    vi.stubGlobal('fetch', fetchMock)

    await setDesktopKeybindsSuspended(true)
    await setDesktopKeybindsSuspended(false)

    expect(fetchMock).toHaveBeenCalledTimes(2)
    const first = fetchMock.mock.calls[0] as [string, RequestInit]
    const second = fetchMock.mock.calls[1] as [string, RequestInit]
    expect(first[0]).toBe('/__keybinds/suspend')
    expect(JSON.parse(String(first[1].body))).toEqual({ suspended: true })
    expect(JSON.parse(String(second[1].body))).toEqual({ suspended: false })
  })

  it('syncs saved settings when the hook mounts', () => {
    desktopWindow().__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue(undefined)
    vi.stubGlobal('fetch', fetchMock)

    const { unmount } = renderHook(() => useKeybindSettings())

    expect(fetchMock).toHaveBeenCalledWith(
      '/__keybinds/sync',
      expect.objectContaining({ method: 'POST' }),
    )
    unmount()
  })
})
