import { render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { getSongCover, type Song } from './api'
import { CoverArt } from './CoverArt'
import { clearCovers, loadSongCover } from './coverCache'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return { ...actual, getSongCover: vi.fn() }
})

const song: Song = {
  id: 'song-1',
  title: 'First Train',
  artist: 'Lumen',
  album: 'Evening mix',
  filePath: '/music/first-train.mp3',
  format: 'mp3',
  durationSeconds: 210,
  sizeBytes: 1024,
  modifiedAt: '2026-12-01T12:00:00Z',
  indexedAt: '2026-12-01T12:00:00Z',
}

const secondSong: Song = {
  ...song,
  id: 'song-2',
  title: 'Second Wind',
}

class FakeIntersectionObserver {
  static instances: FakeIntersectionObserver[] = []
  readonly elements = new Set<Element>()
  private readonly callback: IntersectionObserverCallback

  constructor(callback: IntersectionObserverCallback) {
    this.callback = callback
    FakeIntersectionObserver.instances.push(this)
  }

  observe(element: Element) {
    this.elements.add(element)
  }

  unobserve(element: Element) {
    this.elements.delete(element)
  }

  disconnect() {
    this.elements.clear()
  }

  takeRecords(): IntersectionObserverEntry[] {
    return []
  }

  trigger(isIntersecting: boolean) {
    const targets = [...this.elements]
    this.callback(
      targets.map((target) => ({ target, isIntersecting } as IntersectionObserverEntry)),
      this as unknown as IntersectionObserver,
    )
  }
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.mocked(getSongCover).mockReset()
  clearCovers()
  FakeIntersectionObserver.instances = []
})

describe('CoverArt', () => {
  it('waits for the artwork to scroll into view before requesting it', async () => {
    vi.stubGlobal('IntersectionObserver', FakeIntersectionObserver)
    vi.mocked(getSongCover).mockResolvedValue(null)

    render(<CoverArt song={song} accessToken="access-token" />)

    expect(getSongCover).not.toHaveBeenCalled()
    const observer = FakeIntersectionObserver.instances[0]
    expect(observer?.elements.size).toBe(1)

    observer?.trigger(true)

    await waitFor(() => {
      expect(getSongCover).toHaveBeenCalledWith('access-token', 'song-1', expect.any(AbortSignal))
    })
  })

  it('paints an already-cached cover immediately when the track changes', async () => {
    vi.stubGlobal('IntersectionObserver', FakeIntersectionObserver)
    vi.mocked(getSongCover).mockResolvedValue(new Blob(['cover'], { type: 'image/jpeg' }))
    const originalCreate = URL.createObjectURL
    const originalRevoke = URL.revokeObjectURL
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      value: vi.fn(() => 'blob:cached-cover'),
    })
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() })

    try {
      // A list row already loaded this track's artwork, so it is in the cache.
      await loadSongCover('access-token', secondSong.id)
      expect(getSongCover).toHaveBeenCalledTimes(1)

      // The player switches to the warm track; the row was never in view here.
      render(<CoverArt song={secondSong} accessToken="access-token" />)

      // The cached art paints in the same render, before any effect or fetch.
      expect(screen.getByRole('img', { name: 'Second Wind cover art' })).toBeTruthy()
      expect(getSongCover).toHaveBeenCalledTimes(1)
    } finally {
      Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreate })
      Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevoke })
    }
  })
})
