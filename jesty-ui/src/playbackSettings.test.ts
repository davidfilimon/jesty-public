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
    expect(defaultPlaybackSettings.discordRichPresence).toBe(true)
  })

  it('clamps the crossfade and radio DJ frequency and reads the stored values', () => {
    writePlaybackSettings({
      normalizeLoudness: false,
      crossfadeSeconds: 99,
      discordRichPresence: false,
      radioDjEnabled: true,
      radioDjVoice: 'midnight',
      radioDjEverySongs: 42,
    })
    expect(readPlaybackSettings()).toEqual({
      normalizeLoudness: false,
      crossfadeSeconds: 12,
      discordRichPresence: false,
      radioDjEnabled: true,
      radioDjVoice: 'midnight',
      radioDjEverySongs: 6,
    })
    localStorage.setItem('jesty-playback-settings', '{not json')
    expect(readPlaybackSettings()).toEqual(defaultPlaybackSettings)
  })
})
