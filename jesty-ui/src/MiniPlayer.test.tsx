import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import MiniPlayer from './MiniPlayer'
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

function emit(state: Partial<MiniPlaybackState>) {
  const channel = FakeBroadcastChannel.instances.at(-1)
  expect(channel).toBeTruthy()
  act(() => {
    channel?.onmessage?.({
      data: {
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
          isPlaying: false,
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
          ...state,
        },
      },
    } as MessageEvent)
  })
}

afterEach(() => {
  cleanup()
  vi.useRealTimers()
  vi.unstubAllGlobals()
  FakeBroadcastChannel.instances = []
  localStorage.clear()
  delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
})

describe('MiniPlayer', () => {
  it('renders the current track and forwards transport commands', () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    render(<MiniPlayer />)

    const channel = FakeBroadcastChannel.instances[0]
    expect(channel?.name).toBe(miniPlayerChannelName)
    expect(channel?.sent).toContainEqual({ type: 'hello' })
    expect(screen.getByText('Sign in to Jesty')).toBeTruthy()

    emit({})

    expect(screen.getByText('First Train')).toBeTruthy()
    expect(screen.getByText('Daft Punk')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Play' }))
    expect(channel?.sent).toContainEqual({ type: 'toggle' })

    fireEvent.click(screen.getByRole('button', { name: 'Next track' }))
    expect(channel?.sent).toContainEqual({ type: 'next' })

    fireEvent.click(screen.getByRole('button', { name: 'Previous track' }))
    expect(channel?.sent).toContainEqual({ type: 'previous' })

    fireEvent.click(screen.getByRole('button', { name: 'Like song' }))
    expect(channel?.sent).toContainEqual({ type: 'like' })

    fireEvent.click(screen.getByRole('button', { name: 'Volume' }))
    const volumeSlider = screen.getByRole('slider', { name: 'Volume' })
    expect(volumeSlider.getAttribute('aria-valuenow')).toBe('80')
    fireEvent.keyDown(volumeSlider, { key: 'ArrowDown' })
    expect(channel?.sent).toContainEqual({ type: 'setVolume', volume: 0.78 })
    fireEvent.keyDown(volumeSlider, { key: 'End' })
    expect(channel?.sent).toContainEqual({ type: 'setVolume', volume: 1 })
  })

  it('closes the volume popover on outside clicks, the volume icon and window blur', () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    render(<MiniPlayer />)
    emit({})

    const volumeButton = screen.getByRole('button', { name: 'Volume' })
    fireEvent.click(volumeButton)
    expect(screen.getByRole('slider', { name: 'Volume' })).toBeTruthy()

    // Clicking the SVG icon inside the volume button must toggle it closed,
    // not close on pointerdown and reopen on click.
    const icon = volumeButton.querySelector('svg')
    expect(icon).toBeTruthy()
    fireEvent.pointerDown(icon as Element, { pointerId: 1 })
    fireEvent.click(volumeButton)
    expect(screen.queryByRole('slider', { name: 'Volume' })).toBeNull()

    fireEvent.click(volumeButton)
    expect(screen.getByRole('slider', { name: 'Volume' })).toBeTruthy()
    fireEvent.pointerDown(document.body, { pointerId: 2 })
    expect(screen.queryByRole('slider', { name: 'Volume' })).toBeNull()

    fireEvent.click(volumeButton)
    expect(screen.getByRole('slider', { name: 'Volume' })).toBeTruthy()
    act(() => {
      window.dispatchEvent(new Event('blur'))
    })
    expect(screen.queryByRole('slider', { name: 'Volume' })).toBeNull()
  })

  it('flips the panel above the controls when the shell reports upward placement', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockImplementation(async (url: string) => ({
      ok: true,
      json: async () => ({
        ok: true,
        placement: url.includes('height=560') ? 'up' : 'down',
      }),
    }))
    vi.stubGlobal('fetch', fetchMock)
    const { container } = render(<MiniPlayer />)

    emit({})
    fireEvent.click(screen.getByRole('button', { name: 'Queue' }))

    await waitFor(() => {
      expect(container.querySelector('.mini-player')?.getAttribute('data-panel-placement'))
        .toBe('up')
    })
    expect(fetchMock).toHaveBeenCalledWith(
      '/__overlay/resize?width=380&height=560',
      expect.objectContaining({ method: 'POST' }),
    )
  })

  it('uses the overlay bridge and exits instead of hiding', async () => {
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ ok: true, placement: 'down' }),
    })
    vi.stubGlobal('fetch', fetchMock)
    const onExit = vi.fn()
    render(<MiniPlayer onExit={onExit} />)
    emit({})

    fireEvent.click(screen.getByRole('button', { name: 'Queue' }))
    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        '/__overlay/resize?width=380&height=560',
        expect.objectContaining({ method: 'POST' }),
      )
    })

    fireEvent.click(screen.getByRole('button', { name: 'Lock overlay' }))
    expect(onExit).toHaveBeenCalledTimes(1)
  })

  it('shows the queue panel with the tuner and search commands', () => {
    vi.useFakeTimers()
    vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel)
    render(<MiniPlayer />)

    const channel = FakeBroadcastChannel.instances[0]
    expect(channel).toBeTruthy()

    emit({})
    act(() => {
      channel?.onmessage?.({
        data: {
          type: 'queue',
          queue: [
            { id: 'song-1', title: 'First Train', artist: 'Daft Punk', album: null, durationSeconds: 240 },
            { id: 'song-2', title: 'Quiet Orbit', artist: 'Neon Drift', album: null, durationSeconds: 180 },
          ],
          index: 0,
          name: 'Queue',
        },
      } as MessageEvent)
    })

    fireEvent.click(screen.getByRole('button', { name: 'Queue' }))
    expect(screen.getByText('Up next')).toBeTruthy()
    expect(screen.getByText('Quiet Orbit')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Same type' }))
    expect(channel?.sent).toContainEqual({ type: 'setTuner', tuner: 'same' })

    fireEvent.change(screen.getByLabelText('Search songs to add to the queue'), {
      target: { value: 'quiet' },
    })
    act(() => {
      vi.advanceTimersByTime(200)
    })
    const searchMessage = channel?.sent.find((message) => (
      typeof message === 'object' && message !== null && (message as { type?: string }).type === 'search'
    )) as { type: string; requestId: number; query: string } | undefined
    expect(searchMessage).toMatchObject({ type: 'search', query: 'quiet' })

    act(() => {
      channel?.onmessage?.({
        data: {
          type: 'search-results',
          requestId: searchMessage?.requestId ?? 0,
          results: [
            { id: 'song-2', title: 'Quiet Orbit', artist: 'Neon Drift', album: null, durationSeconds: 180 },
          ],
        },
      } as MessageEvent)
    })
    expect(screen.getAllByText('Quiet Orbit').length).toBeGreaterThan(1)

    const resultRow = screen.getAllByText('Quiet Orbit')
      .find((node) => node.closest('.mini-result'))
      ?.closest('.mini-result')
    expect(resultRow).toBeTruthy()

    fireEvent.pointerDown(resultRow as Element, {
      pointerId: 1, pointerType: 'mouse', button: 0, clientX: 100, clientY: 100,
    })
    fireEvent.pointerMove(resultRow as Element, {
      pointerId: 1, pointerType: 'mouse', clientX: 190, clientY: 100,
    })
    fireEvent.pointerUp(resultRow as Element, {
      pointerId: 1, pointerType: 'mouse', clientX: 190, clientY: 100,
    })
    expect(channel?.sent).toContainEqual({ type: 'addToQueue', songId: 'song-2' })

    fireEvent.pointerDown(resultRow as Element, {
      pointerId: 2, pointerType: 'mouse', button: 0, clientX: 100, clientY: 100,
    })
    fireEvent.pointerMove(resultRow as Element, {
      pointerId: 2, pointerType: 'mouse', clientX: 10, clientY: 100,
    })
    fireEvent.pointerUp(resultRow as Element, {
      pointerId: 2, pointerType: 'mouse', clientX: 10, clientY: 100,
    })
    expect(channel?.sent).toContainEqual({ type: 'playNext', songId: 'song-2' })
  })
})
