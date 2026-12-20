import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  audioCacheGeneration,
  clearAudioCache,
  getCachedAudioUrl,
  loadCachedAudioUrl,
  markPlayingSong,
  setProtectedAudioSongs,
  storeCachedAudio,
} from './audioCache'

const originalCreate = URL.createObjectURL
const originalRevoke = URL.revokeObjectURL

function stubObjectUrls() {
  let counter = 0
  const create = vi.fn(() => `blob:audio-${++counter}`)
  const revoke = vi.fn()
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: create })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revoke })
  return { create, revoke }
}

afterEach(() => {
  clearAudioCache()
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: originalCreate })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: originalRevoke })
})

describe('audio cache', () => {
  it('remembers a downloaded track and answers from memory', async () => {
    stubObjectUrls()

    await storeCachedAudio('song-1', new Blob(['audio'], { type: 'audio/mpeg' }))

    expect(getCachedAudioUrl('song-1')).toBe('blob:audio-1')
    expect(await loadCachedAudioUrl('song-1')).toBe('blob:audio-1')
  })

  it('keeps the newest tracks and never evicts the one playing', async () => {
    const { revoke } = stubObjectUrls()
    markPlayingSong('song-1')

    for (let index = 1; index <= 13; index += 1) {
      await storeCachedAudio(`song-${index}`, new Blob([`track ${index}`]))
    }

    expect(getCachedAudioUrl('song-1')).not.toBeNull()
    expect(getCachedAudioUrl('song-2')).toBeNull()
    // Only the playing track plus the eight newest survive the nine-track window.
    expect(getCachedAudioUrl('song-5')).toBeNull()
    expect(getCachedAudioUrl('song-6')).not.toBeNull()
    expect(getCachedAudioUrl('song-13')).not.toBeNull()
    expect(revoke).toHaveBeenCalled()
  })

  it('never evicts the protected neighbours of the playing track', async () => {
    const { revoke } = stubObjectUrls()
    markPlayingSong('song-1')
    setProtectedAudioSongs(['song-1', 'song-3'])

    for (let index = 1; index <= 13; index += 1) {
      await storeCachedAudio(`song-${index}`, new Blob([`track ${index}`]))
    }

    // The prepared next track keeps its blob URL even when it is the oldest.
    expect(getCachedAudioUrl('song-1')).not.toBeNull()
    expect(getCachedAudioUrl('song-3')).not.toBeNull()
    expect(getCachedAudioUrl('song-2')).toBeNull()
    expect(getCachedAudioUrl('song-13')).not.toBeNull()
    expect(revoke).toHaveBeenCalled()
  })

  it('drops a store that started before the cache was cleared', async () => {
    stubObjectUrls()
    const generation = audioCacheGeneration()

    clearAudioCache()
    await storeCachedAudio('song-1', new Blob(['audio']), generation)

    expect(getCachedAudioUrl('song-1')).toBeNull()
  })

  it('ignores an empty download', async () => {
    stubObjectUrls()

    await storeCachedAudio('song-1', new Blob([]))

    expect(getCachedAudioUrl('song-1')).toBeNull()
  })
})
