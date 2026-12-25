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
    fireEvent.change(slider, { target: { value: '15' } })
    expect(screen.getByText('Every 3 songs')).toBeTruthy()
    expect(readPlaybackSettings().radioDjEverySongs).toBe(3)
  })
})
