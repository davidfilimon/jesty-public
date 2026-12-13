import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  clearCovers,
  coverKeys,
  getCachedCover,
  invalidateCovers,
  loadCover,
} from './coverCache'

const originalCreate = URL.createObjectURL
const originalRevoke = URL.revokeObjectURL

function stubObjectUrls(url = 'blob:cover') {
  const create = vi.fn(() => url)
  const revoke = vi.fn()
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: create })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revoke })
  return { create, revoke }
}

afterEach(() => {
  vi.unstubAllGlobals()
  clearCovers()
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreate })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevoke })
})

describe('cover cache', () => {
  it('downloads a cover once and reuses the object URL', async () => {
    const { create } = stubObjectUrls()
    const fetcher = vi.fn().mockResolvedValue(new Blob(['cover'], { type: 'image/jpeg' }))

    const first = await loadCover('song:one', fetcher)
    const second = await loadCover('song:one', fetcher)

    expect(first).toBe('blob:cover')
    expect(second).toBe('blob:cover')
    expect(fetcher).toHaveBeenCalledTimes(1)
    expect(create).toHaveBeenCalledTimes(1)
    expect(getCachedCover('song:one')).toBe('blob:cover')
  })

  it('shares one request between callers that ask at the same time', async () => {
    stubObjectUrls()
    const fetcher = vi.fn().mockResolvedValue(new Blob(['cover'], { type: 'image/jpeg' }))

    const [first, second] = await Promise.all([
      loadCover('playlist:me:one:1', fetcher),
      loadCover('playlist:me:one:1', fetcher),
    ])

    expect(first).toBe(second)
    expect(fetcher).toHaveBeenCalledTimes(1)
  })

  it('remembers a missing cover instead of asking again', async () => {
    stubObjectUrls()
    const fetcher = vi.fn().mockResolvedValue(null)

    expect(await loadCover('song:missing', fetcher)).toBeNull()
    expect(await loadCover('song:missing', fetcher)).toBeNull()
    expect(fetcher).toHaveBeenCalledTimes(1)
  })

  it('asks the server again when a forced load follows a miss', async () => {
    stubObjectUrls()
    const fetcher = vi.fn()
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce(new Blob(['cover'], { type: 'image/jpeg' }))

    expect(await loadCover('song:retry', fetcher)).toBeNull()
    expect(await loadCover('song:retry', fetcher, { force: true })).toBe('blob:cover')
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

  it('uses a cover already on disk even after a recent miss', async () => {
    stubObjectUrls()
    const stored = new Response(new Blob(['cover'], { type: 'image/jpeg' }))
    const match = vi.fn()
      .mockResolvedValueOnce(null)
      .mockResolvedValue(stored)
    vi.stubGlobal('caches', {
      open: vi.fn(async () => ({
        match,
        put: vi.fn(async () => undefined),
        delete: vi.fn(async () => true),
      })),
      delete: vi.fn(async () => true),
    })
    const fetcher = vi.fn().mockResolvedValue(null)

    // The first call records a miss; the cover is written to disk afterwards.
    expect(await loadCover('song:disk', fetcher)).toBeNull()
    expect(await loadCover('song:disk', fetcher)).toBe('blob:cover')
    expect(fetcher).toHaveBeenCalledTimes(1)
  })

  it('downloads a song cover again after the metadata job replaced it', async () => {
    stubObjectUrls()
    const fetcher = vi.fn().mockResolvedValue(new Blob(['cover'], { type: 'image/jpeg' }))
    const before = coverKeys.song('one')

    await loadCover(before, fetcher)
    invalidateCovers()

    const after = coverKeys.song('one')
    expect(after).not.toBe(before)
    expect(getCachedCover(after)).toBeNull()
    await loadCover(after, fetcher)
    expect(fetcher).toHaveBeenCalledTimes(2)
  })
})
