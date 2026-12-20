import { afterEach, describe, expect, it } from 'vitest'
import {
  keybindLabel,
  normalizeKeybindSettings,
  readKeybindSettings,
  recordableKeyCode,
  writeKeybindSettings,
} from './keybinds'

afterEach(() => {
  localStorage.clear()
})

describe('keybinds', () => {
  it('uses F7/F8/F9/F6 as defaults', () => {
    expect(readKeybindSettings()).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F9',
      toggleMiniPlayer: 'F6',
    })
  })

  it('round-trips custom bindings and cleared actions', () => {
    writeKeybindSettings({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleMiniPlayer: 'KeyM',
    })

    expect(readKeybindSettings()).toEqual({
      playPause: 'KeyP',
      previous: null,
      next: 'MediaTrackNext',
      toggleMiniPlayer: 'KeyM',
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
    })
  })

  it('normalizes missing fields to defaults', () => {
    expect(normalizeKeybindSettings({ next: 'F10' })).toEqual({
      playPause: 'F8',
      previous: 'F7',
      next: 'F10',
      toggleMiniPlayer: 'F6',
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
})
