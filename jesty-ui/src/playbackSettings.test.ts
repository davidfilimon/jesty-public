import { describe, expect, it, beforeEach } from 'vitest'
import { defaultPlaybackSettings, readPlaybackSettings, writePlaybackSettings } from './playbackSettings'

describe('playbackSettings', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('falls back to the defaults when nothing is stored', () => {
    expect(readPlaybackSettings()).toEqual(defaultPlaybackSettings)
    expect(defaultPlaybackSettings.normalizeLoudness).toBe(true)
    expect(defaultPlaybackSettings.crossfadeSeconds).toBe(0)
  })

  it('clamps the crossfade and reads the stored values', () => {
    writePlaybackSettings({ normalizeLoudness: false, crossfadeSeconds: 99 })
    expect(readPlaybackSettings()).toEqual({ normalizeLoudness: false, crossfadeSeconds: 12 })
    localStorage.setItem('jesty-playback-settings', '{not json')
    expect(readPlaybackSettings()).toEqual(defaultPlaybackSettings)
  })
})
