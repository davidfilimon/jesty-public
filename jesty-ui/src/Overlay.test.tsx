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
  delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
  delete (window as Window & { __jestyOverlayMode?: (next: boolean) => void }).__jestyOverlayMode
})

describe('Overlay', () => {
  it('shows the current track, requests lyrics and displays Radio DJ On Air', async () => {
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
    expect(channel?.sent).toContainEqual({ type: 'requestLyrics', songId: 'song-1' })
    expect(screen.queryByText('Alt+Shift+J for controls')).toBeNull()

    emit({
      type: 'lyrics',
      songId: 'song-1',
      lyrics: {
        syncedLyrics: '[00:00.00]First line\n[00:30.00]Current line\n[00:34.00]Next line',
        plainLyrics: null,
        instrumental: false,
      },
    })
    // Passive mode stays compact: no lyrics, only the track and progress.
    expect(screen.queryByText('Current line')).toBeNull()

    act(() => {
      const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
      modeWindow.__jestyOverlayMode?.(true)
    })
    expect(await screen.findByText('Current line')).toBeTruthy()
    expect(screen.getByText('Next line')).toBeTruthy()

    emitState({ radioDj: { script: 'Oh, this is a banger!', voiceLabel: 'Jesty FM' } })
    expect(screen.getByText('ON AIR')).toBeTruthy()
    expect(screen.getByText('Oh, this is a banger!')).toBeTruthy()
  })

  it('becomes interactive on the native mode hook and goes passive on Escape', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ interactive: false }),
    })
    vi.stubGlobal('fetch', fetchMock)
    render(<Overlay />)
    emitState({})

    expect(screen.queryByRole('button', { name: 'Next track' })).toBeNull()
    act(() => {
      const modeWindow = window as Window & { __jestyOverlayMode?: (next: boolean) => void }
      modeWindow.__jestyOverlayMode?.(true)
    })

    const channel = FakeBroadcastChannel.instances[0]
    fireEvent.click(screen.getByRole('button', { name: 'Pause' }))
    expect(channel?.sent).toContainEqual({ type: 'toggle' })
    fireEvent.click(screen.getByRole('button', { name: 'Next track' }))
    expect(channel?.sent).toContainEqual({ type: 'next' })
    fireEvent.change(screen.getByRole('slider', { name: 'Overlay volume' }), {
      target: { value: '0.5' },
    })
    expect(channel?.sent).toContainEqual({ type: 'setVolume', volume: 0.5 })

    fireEvent.keyDown(window, { key: 'Escape' })
    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        '/__overlay/mode?interactive=0',
        expect.objectContaining({ method: 'POST' }),
      )
    })
    expect(screen.queryByRole('button', { name: 'Next track' })).toBeNull()
  })
})
