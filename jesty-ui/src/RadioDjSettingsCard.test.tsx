import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { RadioDjSettingsCard } from './RadioDjSettingsCard'
import { defaultPlaybackSettings, readPlaybackSettings, writePlaybackSettings } from './playbackSettings'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    getRadioDjStatus: vi.fn(),
    updatePersonalRadioDjKey: vi.fn(),
  }
})

import { getRadioDjStatus, updatePersonalRadioDjKey } from './api'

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

  it('disables the toggle until either a personal or server key is configured', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      provider: null,
      ttsConfigured: false,
      personalKeyConfigured: false,
      serverKeyConfigured: false,
      llmConfigured: false,
      stationName: 'Jesty FM',
      voices: [],
    })
    vi.mocked(updatePersonalRadioDjKey).mockResolvedValue({
      enabled: true,
      provider: 'gemini',
      ttsConfigured: true,
      personalKeyConfigured: true,
      serverKeyConfigured: false,
      llmConfigured: false,
      stationName: 'Jesty FM',
      voices: [],
    })

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    const toggle = screen.getByLabelText('Enable Radio DJ') as HTMLInputElement
    await waitFor(() => {
      expect(screen.getByLabelText(/Personal Gemini API key/)).toBeTruthy()
    })
    expect(toggle.disabled).toBe(true)

    fireEvent.change(screen.getByLabelText(/Personal Gemini API key/), {
      target: { value: 'AIza-test-personal' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Save key' }))

    await waitFor(() => {
      expect(updatePersonalRadioDjKey).toHaveBeenCalledWith('test-token', 'AIza-test-personal')
      expect(toggle.disabled).toBe(false)
    })
  })

  it('reveals the frequency slider when enabled and persists changes', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      provider: 'gemini',
      ttsConfigured: true,
      personalKeyConfigured: false,
      serverKeyConfigured: true,
      llmConfigured: false,
      stationName: 'Jesty FM',
      voices: [],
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
    fireEvent.change(slider, { target: { value: '15' } })
    expect(screen.getByText('Every 3 songs')).toBeTruthy()
    expect(readPlaybackSettings().radioDjEverySongs).toBe(3)
  })
})
