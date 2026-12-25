import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { RadioDjSettingsCard } from './RadioDjSettingsCard'
import { defaultPlaybackSettings, readPlaybackSettings, writePlaybackSettings } from './playbackSettings'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    getRadioDjStatus: vi.fn(),
    previewRadioDjVoice: vi.fn(),
    fetchRadioDjClipUrl: vi.fn(),
  }
})

import { fetchRadioDjClipUrl, getRadioDjStatus, previewRadioDjVoice } from './api'

const withAccessToken = async <T,>(action: (token: string) => Promise<T>): Promise<T> =>
  action('test-token')

describe('RadioDjSettingsCard', () => {
  afterEach(() => {
    cleanup()
  })

  beforeEach(() => {
    localStorage.clear()
    writePlaybackSettings(defaultPlaybackSettings)
    vi.clearAllMocks()
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      ttsConfigured: true,
      llmConfigured: true,
      stationName: 'Jesty FM',
      voices: [
        {
          id: 'classic',
          label: 'Voice 1 · Pop FM',
          stationTag: 'Pop FM',
          description: 'Lively British pop radio host.',
          sampleLine: 'Welcome to Jesty FM!',
        },
        {
          id: 'street',
          label: 'Voice 2 · Hit Radio',
          stationTag: 'Hit Radio',
          description: 'Bright expressive host.',
          sampleLine: 'Keeping the energy high!',
        },
        {
          id: 'midnight',
          label: 'Voice 3 · Night Drive',
          stationTag: 'Night Drive',
          description: 'Warm evening host.',
          sampleLine: 'City lights flying by.',
        },
        {
          id: 'chaotic',
          label: 'Voice 4 · Drive Time',
          stationTag: 'Drive Time',
          description: 'Upbeat quick-witted host.',
          sampleLine: 'Hands on the wheel!',
        },
      ],
    })
  })

  it('hides voices and frequency slider when the master toggle is off', () => {
    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    const toggle = screen.getByLabelText('Enable AI Radio DJ') as HTMLInputElement
    expect(toggle.checked).toBe(false)
    expect(screen.queryByRole('group', { name: 'Radio DJ voice' })).toBeNull()
    expect(screen.queryByLabelText('Frequency')).toBeNull()
  })

  it('reveals 4 voices and frequency slider when enabled and persists changes', async () => {
    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    fireEvent.click(screen.getByLabelText('Enable AI Radio DJ'))

    await waitFor(() => {
      expect(screen.getByText('Studio voice (Kokoro) + Local AI')).toBeTruthy()
    })

    const voice2 = screen.getByRole('button', { name: /Voice 2 · Hit Radio/ })
    fireEvent.click(voice2)
    expect(voice2.getAttribute('aria-pressed')).toBe('true')
    expect(readPlaybackSettings().radioDjVoice).toBe('street')

    const slider = screen.getByLabelText('Frequency') as HTMLInputElement
    fireEvent.change(slider, { target: { value: '6' } })
    expect(screen.getByText('Every song')).toBeTruthy()
    expect(readPlaybackSettings().radioDjEverySongs).toBe(1)

    fireEvent.change(slider, { target: { value: '1' } })
    expect(screen.getByText('Every 6 songs')).toBeTruthy()
    expect(readPlaybackSettings().radioDjEverySongs).toBe(6)
  })

  it('previews the selected voice and displays the generated script', async () => {
    writePlaybackSettings({ ...defaultPlaybackSettings, radioDjEnabled: true, radioDjVoice: 'chaotic' })
    vi.mocked(previewRadioDjVoice).mockResolvedValue({
      script: 'Here is an oldie from 1982 — Michael Jackson.',
      voice: 'chaotic',
      voiceLabel: 'Voice 4 · Drive Time',
      usedLlm: false,
      hasAudio: false,
      clipId: null,
      audioUrl: null,
    })
    vi.mocked(fetchRadioDjClipUrl).mockResolvedValue(null)

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)
    fireEvent.click(screen.getByRole('button', { name: 'Preview voice' }))

    await waitFor(() => {
      expect(previewRadioDjVoice).toHaveBeenCalledWith('test-token', expect.objectContaining({ voice: 'chaotic' }))
      expect(screen.getByText(/Here is an oldie from 1982/)).toBeTruthy()
    })
  })
})
