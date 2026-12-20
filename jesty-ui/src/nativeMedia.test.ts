import { afterEach, describe, expect, it, vi } from 'vitest'
import { nativeMediaAvailable, syncNativeMediaPosition, syncNativeMediaState } from './nativeMedia'

function enableNativeMedia() {
  ;(window as Window & { __JESTY_NATIVE_MEDIA__?: boolean }).__JESTY_NATIVE_MEDIA__ = true
}

function enableDesktopShell() {
  ;(window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ = true
}

afterEach(() => {
  delete (window as Window & { __JESTY_NATIVE_MEDIA__?: boolean }).__JESTY_NATIVE_MEDIA__
  delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
  vi.restoreAllMocks()
})

describe('nativeMedia', () => {
  it('reports whether the shell handles the OS media commands', () => {
    expect(nativeMediaAvailable()).toBe(false)
    enableNativeMedia()
    expect(nativeMediaAvailable()).toBe(true)
  })

  it('posts media command state only inside a desktop shell', () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}'))
    const payload = {
      canPrevious: true,
      canNext: true,
      canSeek: true,
      canLike: true,
      liked: true,
      canShuffle: true,
      shuffle: false,
      playing: true,
      position: 12,
      duration: 180,
      reassert: true,
    }

    syncNativeMediaState(payload)
    expect(fetchSpy).not.toHaveBeenCalled()

    enableDesktopShell()
    syncNativeMediaState(payload)
    expect(fetchSpy).toHaveBeenCalledWith(
      '/__media/state',
      expect.objectContaining({ method: 'POST' }),
    )
    const firstBody = JSON.parse(String((fetchSpy.mock.calls[0] as [string, RequestInit])[1].body))
    expect(firstBody).toMatchObject(payload)
    expect(firstBody.seq).toBeGreaterThan(0)

    delete (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__
    fetchSpy.mockClear()
    enableNativeMedia()
    syncNativeMediaState(payload)
    expect(fetchSpy).toHaveBeenCalledWith(
      '/__media/state',
      expect.objectContaining({ method: 'POST' }),
    )
    const secondBody = JSON.parse(String((fetchSpy.mock.calls[0] as [string, RequestInit])[1].body))
    expect(secondBody).toMatchObject(payload)
    expect(secondBody.seq).toBeGreaterThan(firstBody.seq)
  })

  it('sends position frames only in the native shell', () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}'))

    syncNativeMediaPosition(30, 240)
    expect(fetchSpy).not.toHaveBeenCalled()

    enableNativeMedia()
    syncNativeMediaPosition(30, 240)
    expect(fetchSpy).toHaveBeenCalledWith(
      '/__media/state',
      expect.objectContaining({ method: 'POST' }),
    )
    const body = JSON.parse(String((fetchSpy.mock.calls[0] as [string, RequestInit])[1].body))
    expect(body).toMatchObject({ position: 30, duration: 240 })
    expect(body.seq).toBeGreaterThan(0)
  })
})
