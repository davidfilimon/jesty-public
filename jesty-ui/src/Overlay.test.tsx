import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import Overlay from './Overlay'
import { miniPlayerChannelName, type MiniPlaybackState } from './miniPlayerBridge'

class FakeBroadcastChannel {
  static instances: FakeBroadcastChannel[] = []
  readonly name: string
  readonly sent: unknown[] = []
  onmessage: ((event: MessageEvent) => void) | null = null

  constructor(name: string) {
    this.name = name
    FakeBroadcastChannel.instances.push(this)
  }

  postMessage(message: unknown) {
    this.sent.push(message)
  }

  close() {
    // nothing to release in the fake
  }
}

function emit(message: unknown) {
  const channel = FakeBroadcastChannel.instances.at(-1)
  expect(channel).toBeTruthy()
  act(() => {
    channel?.onmessage?.({ data: message } as MessageEvent)
  })
}

function emitState(state: Partial<MiniPlaybackState>) {
  emit({
    type: 'state',
    state: {
      authenticated: true,
      accessToken: null,
      song: {
        id: 'song-1',
        title: 'First Train',
        artist: 'Daft Punk',
        album: null,
        durationSeconds: 240,
      },
      isRadio: false,
      isPlaying: true,
      position: 30,
      duration: 240,
      queueName: 'Queue',
      canPrevious: true,
      canNext: true,
      canSeek: true,
      liked: false,
      canLike: true,
      volume: 0.8,
      tuner: 'all',
      tunerAvailable: true,
      party: null,
      partyBusy: false,
      partyError: '',
      partyNotice: '',
      radioDj: null,
      ...state,
    },
  })
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  FakeBroadcastChannel.instances = []
  localStorage.clear()
  delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
  delete (window as Window & { __jestyOverlayMode?: (next: boolean) => void }).__jestyOverlayMode
})

describe('Overlay', () => {
  it('keeps the passive badge compact and renders the full player when interactive', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ interactive: false }),
    }))
    render(<Overlay />)

    const channel = FakeBroadcastChannel.instances[0]
    expect(channel?.name).toBe(miniPlayerChannelName)
    expect(channel?.sent).toContainEqual({ type: 'hello' })

    emitState({})
    expect(screen.getByText('First Train')).toBeTruthy()
    expect(screen.getByText('Daft Punk')).toBeTruthy()
    // Passive mode stays compact: no transport, panels or lyrics.
    expect(screen.queryByRole('button', { name: 'Next track' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Queue' })).toBeNull()

    act(() => {
      const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
      modeWindow.__jestyOverlayMode?.(true)
    })
    // The interactive overlay mounts the full player surface.
    const miniChannel = FakeBroadcastChannel.instances.at(-1)
    expect(miniChannel).not.toBe(channel)
    emitState({})
    expect(await screen.findByRole('button', { name: 'Queue' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Lyrics' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Listening party' })).toBeTruthy()
    expect(screen.getByRole('slider', { name: 'Seek' })).toBeTruthy()
  })

  it('forwards transport commands and returns to passive on Escape', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ interactive: false }),
    })
    vi.stubGlobal('fetch', fetchMock)
    render(<Overlay />)
    emitState({})

    act(() => {
      const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
      modeWindow.__jestyOverlayMode?.(true)
    })
    emitState({})

    const channel = FakeBroadcastChannel.instances.at(-1)
    fireEvent.click(screen.getByRole('button', { name: 'Pause' }))
    expect(channel?.sent).toContainEqual({ type: 'toggle' })
    fireEvent.click(screen.getByRole('button', { name: 'Next track' }))
    expect(channel?.sent).toContainEqual({ type: 'next' })

    fireEvent.keyDown(window, { key: 'Escape' })
    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        '/__overlay/mode?interactive=0',
        expect.objectContaining({ method: 'POST' }),
      )
    })
    expect(screen.queryByRole('button', { name: 'Next track' })).toBeNull()
  })

  it('resizes the overlay window when the player opens a panel', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ ok: true, placement: 'down' }),
    })
    vi.stubGlobal('fetch', fetchMock)
    render(<Overlay />)
    act(() => {
      const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
      modeWindow.__jestyOverlayMode?.(true)
    })
    emitState({})

    fireEvent.click(screen.getByRole('button', { name: 'Queue' }))
    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        '/__overlay/resize?width=380&height=560',
        expect.objectContaining({ method: 'POST' }),
      )
    })
  })
})
