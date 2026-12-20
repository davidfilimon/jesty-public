import { renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  keybindLabel,
  normalizeKeybindSettings,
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
  it('uses F7/F8/F9/F6/F10/F11 as defaults', () => {
    expect(readKeybindSettings()).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F9',
      toggleMiniPlayer: 'F6',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('round-trips custom bindings and cleared actions', () => {
    writeKeybindSettings({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleMiniPlayer: 'KeyM',
      volumeUp: 'KeyU',
      volumeDown: 'KeyD',
    })

    expect(readKeybindSettings()).toEqual({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleMiniPlayer: 'KeyM',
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
      toggleMiniPlayer: 'F6',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('normalizes missing fields to defaults', () => {
    expect(normalizeKeybindSettings({ next: 'F12' })).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F12',
      toggleMiniPlayer: 'F6',
      volumeUp: 'F11',
      volumeDown: 'F10',
    })
  })

  it('formats readable labels', () => {
    expect(keybindLabel('F8')).toBe('F8')
    expect(keybindLabel('KeyP')).toBe('P')
    expect(keybindLabel('Digit1')).toBe('1')
    expect(keybindLabel(null)).toBe('Not set')
  })

  it('rejects reserved, modifier and chord keys while recording', () => {
    const key = (code: string, extra: Partial<KeyboardEvent> = {}) =>
      recordableKeyCode({
        code,
        ctrlKey: false,
        metaKey: false,
        altKey: false,
        ...extra,
      } as KeyboardEvent)

    expect(key('F8')).toBe('F8')
    expect(key('KeyP')).toBe('KeyP')
    expect(key('ShiftLeft')).toBeNull()
    expect(key('Escape')).toBeNull()
    expect(key('Space')).toBeNull()
    expect(key('KeyP', { metaKey: true })).toBeNull()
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
      toggleMiniPlayer: 'KeyM',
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
        toggleMiniPlayer: 'KeyM',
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
