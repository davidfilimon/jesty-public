import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { RadioDjSettingsCard } from './RadioDjSettingsCard'
import { defaultPlaybackSettings, readPlaybackSettings, writePlaybackSettings } from './playbackSettings'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    getRadioDjStatus: vi.fn(),
  }
})

import { getRadioDjStatus } from './api'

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

  it('disables the toggle when no voice API key is configured on the server', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      provider: null,
      ttsConfigured: false,
      llmConfigured: false,
      stationName: 'Jesty FM',
      voices: [],
    })

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    await waitFor(() => {
      expect(screen.getByText(/Unavailable until a server admin configures/)).toBeTruthy()
    })

    const toggle = screen.getByLabelText('Enable Radio DJ') as HTMLInputElement
    expect(toggle.disabled).toBe(true)
    expect(toggle.checked).toBe(false)
  })

  it('lets the listener toggle Radio DJ on when the server has a key configured', async () => {
    vi.mocked(getRadioDjStatus).mockResolvedValue({
      enabled: true,
      provider: 'gemini',
      ttsConfigured: true,
      llmConfigured: false,
      stationName: 'Jesty FM',
      voices: [],
    })

    render(<RadioDjSettingsCard withAccessToken={withAccessToken} />)

    const toggle = screen.getByLabelText('Enable Radio DJ') as HTMLInputElement
    await waitFor(() => {
      expect(toggle.disabled).toBe(false)
    })

    expect(toggle.checked).toBe(false)
    fireEvent.click(toggle)
    expect(toggle.checked).toBe(true)
    expect(readPlaybackSettings().radioDjEnabled).toBe(true)
  })
})
