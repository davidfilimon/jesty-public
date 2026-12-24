import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { KeybindSettingsCard } from './KeybindSettingsCard'
import {
  defaultKeybindSettings,
  readKeybindSettings,
  writeKeybindSettings,
} from './keybinds'

interface CaptureWindow extends Window {
  __jestyKeybindCapture?: (code: string) => boolean
  __JESTY_DESKTOP__?: boolean
  __JESTY_OFFLINE_TOKEN__?: string
}

describe('KeybindSettingsCard', () => {
  beforeEach(() => {
    localStorage.clear()
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}')))
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    delete (window as CaptureWindow).__jestyKeybindCapture
    delete (window as CaptureWindow).__JESTY_DESKTOP__
    delete (window as CaptureWindow).__JESTY_OFFLINE_TOKEN__
  })

  it('records key combinations and native media buttons', () => {
    render(<KeybindSettingsCard />)
    fireEvent.click(screen.getByRole('button', { name: 'Change shortcut for Play / pause' }))
    expect(screen.getByText('Press a key…')).toBeTruthy()

    // Pressing only a modifier waits for the rest of the chord.
    fireEvent.keyDown(window, { code: 'ControlLeft', ctrlKey: true })
    expect(screen.getByText('Press a key…')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()

    fireEvent.keyDown(window, { code: 'KeyP', ctrlKey: true, shiftKey: true })
    expect(readKeybindSettings().playPause).toBe('Ctrl+Shift+KeyP')
    expect(
      screen.getByRole('button', { name: 'Change shortcut for Play / pause' }).textContent,
    ).toBe('Ctrl+Shift+P')

    fireEvent.click(screen.getByRole('button', { name: 'Change shortcut for Next track' }))
    const capture = (window as CaptureWindow).__jestyKeybindCapture
    expect(capture).toBeTypeOf('function')
    act(() => {
      expect(capture!('MediaTrackNext')).toBe(true)
    })
    expect(readKeybindSettings().next).toBe('MediaTrackNext')
    expect(
      screen.getByRole('button', { name: 'Change shortcut for Next track' }).textContent,
    ).toBe('Media next')
    expect((window as CaptureWindow).__jestyKeybindCapture).toBeUndefined()
  })

  it('rejects a combination already assigned to another action', () => {
    writeKeybindSettings({ ...defaultKeybindSettings, playPause: 'Ctrl+Shift+KeyP' })
    render(<KeybindSettingsCard />)
    fireEvent.click(screen.getByRole('button', { name: 'Change shortcut for Next track' }))
    fireEvent.keyDown(window, { code: 'KeyP', ctrlKey: true, shiftKey: true })

    expect(readKeybindSettings().next).toBe('F9')
    expect(screen.getByRole('alert').textContent).toContain(
      'Ctrl+Shift+P is already used for “Play / pause”.',
    )
  })

  it('surfaces global registration errors returned by the desktop shell', async () => {
    ;(window as CaptureWindow).__JESTY_DESKTOP__ = true
    ;(window as CaptureWindow).__JESTY_OFFLINE_TOKEN__ = 'bridge-token'
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        new Response(
          JSON.stringify({
            backend: 'native',
            registered: ['previous', 'next'],
            errors: [
              { action: 'playPause', error: 'HotKey already registered' },
            ],
          }),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        ),
      ),
    )

    render(<KeybindSettingsCard />)
    await waitFor(() => {
      expect(screen.getByText(/Could not register globally: HotKey already registered/)).toBeTruthy()
    })
  })
})
