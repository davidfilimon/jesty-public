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

vi.mock('./radioDj', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./radioDj')>()
  return {
    ...actual,
    playRadioDjClip: vi.fn(() => ({ stop: vi.fn() })),
  }
})

import { fetchRadioDjClipUrl, getRadioDjStatus, previewRadioDjVoice } from './api'
import { playRadioDjClip } from './radioDj'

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
  })

  it('disables the toggle when no local voice server is configured', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      ttsConfigured: false,
      llmConfigured: false,
      stationName: 'Jesty FM',
    })

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    await waitFor(() => {
      expect(screen.getByText('Radio DJ is not enabled on this server.')).toBeTruthy()
    })

    const toggle = screen.getByLabelText('Enable Radio DJ') as HTMLInputElement
    expect(toggle.disabled).toBe(true)
    expect(toggle.checked).toBe(false)
  })

  it('previews the current DJ voice', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      ttsConfigured: true,
      llmConfigured: false,
      stationName: 'Jesty FM',
    })
    vi.mocked(previewRadioDjVoice).mockResolvedValue({
      script: 'Hello from Jesty FM!',
      voice: 'jesty-dj.wav',
      voiceLabel: 'Jesty FM',
      usedLlm: false,
      hasAudio: true,
      clipId: 'clip-1',
      audioUrl: '/api/radio-dj/clips/clip-1',
    })
    vi.mocked(fetchRadioDjClipUrl).mockResolvedValue('blob:preview')

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    const button = await screen.findByRole('button', { name: 'Preview voice' })
    fireEvent.click(button)

    await waitFor(() => expect(previewRadioDjVoice).toHaveBeenCalledWith(
      'test-token',
      expect.objectContaining({ localHour: expect.any(Number) }),
    ))
    await waitFor(() => expect(playRadioDjClip).toHaveBeenCalledWith(
      expect.objectContaining({ blobUrl: 'blob:preview' }),
    ))
  })

  it('reveals the frequency slider when enabled and persists changes', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      ttsConfigured: true,
      llmConfigured: true,
      stationName: 'Jesty FM',
    })

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    const toggle = screen.getByLabelText('Enable Radio DJ') as HTMLInputElement
    await waitFor(() => {
      expect(toggle.disabled).toBe(false)
    })
    expect(screen.queryByLabelText('Frequency')).toBeNull()

    fireEvent.click(toggle)
    expect(readPlaybackSettings().radioDjEnabled).toBe(true)

    const slider = screen.getByLabelText('Frequency') as HTMLInputElement
    expect(screen.getByText('Every 10 songs')).toBeTruthy()
    expect(slider.min).toBe('1')
    fireEvent.change(slider, { target: { value: '15' } })
    expect(screen.getByText('After every song')).toBeTruthy()
    expect(readPlaybackSettings().radioDjEverySongs).toBe(1)
  })
})
