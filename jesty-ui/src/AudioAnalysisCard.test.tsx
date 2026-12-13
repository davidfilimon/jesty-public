import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  getAudioAnalysis,
  getGenreLookup,
  startAudioAnalysis,
  type WithAccessToken,
} from './api'
import { AudioAnalysisCard } from './AudioAnalysisCard'

vi.mock('./api', () => ({
  cancelAudioAnalysis: vi.fn(),
  getAudioAnalysis: vi.fn(),
  getGenreLookup: vi.fn(),
  scanLibrary: vi.fn(),
  startAudioAnalysis: vi.fn(),
  startGenreLookup: vi.fn(),
}))

const withAccessToken: WithAccessToken = async (action) => action('token')

describe('AudioAnalysisCard', () => {
  afterEach(() => {
    cleanup()
    vi.useRealTimers()
    vi.mocked(getAudioAnalysis).mockReset()
    vi.mocked(getGenreLookup).mockReset()
  })

  it('retries a failed status poll without showing the raw error', async () => {
    vi.mocked(getGenreLookup).mockResolvedValue(null)
    vi.mocked(getAudioAnalysis)
      .mockRejectedValueOnce(new Error('The string did not match the expected pattern.'))
      .mockResolvedValue({
        running: true,
        processed: 1,
        total: 10,
        analyzed: 0,
        message: null,
        startedAt: '2026-12-09T10:00:00Z',
        finishedAt: null,
      })
    vi.useFakeTimers()

    render(<AudioAnalysisCard withAccessToken={withAccessToken} />)
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
    })

    expect(screen.queryByText(/did not match the expected pattern/)).toBeNull()

    await act(async () => {
      await vi.runOnlyPendingTimersAsync()
      await Promise.resolve()
    })

    expect(screen.getByText('Analyzing 1 / 10…')).toBeTruthy()
  })

  it('hides the counters until the lookup knows the total', async () => {
    vi.mocked(getAudioAnalysis).mockResolvedValue(null)
    vi.mocked(getGenreLookup).mockResolvedValue({
      running: true,
      processed: 0,
      total: 0,
      tagged: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    })

    render(<AudioAnalysisCard withAccessToken={withAccessToken} />)

    expect(await screen.findByText('Looking up genres…')).toBeTruthy()
    expect(screen.queryByText(/Looking up genres 0/)).toBeNull()
  })

  it('keeps working when only one status endpoint fails', async () => {
    vi.mocked(getGenreLookup).mockRejectedValue(new Error('The metadata status is unavailable.'))
    vi.mocked(getAudioAnalysis).mockResolvedValue({
      running: true,
      processed: 1,
      total: 10,
      analyzed: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    })
    vi.useFakeTimers()

    render(<AudioAnalysisCard withAccessToken={withAccessToken} />)
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
    })

    expect(screen.getByText('Analyzing 1 / 10…')).toBeTruthy()

    // Several polls later the half that answers is still enough: no scary notice.
    for (let index = 0; index < 3; index++) {
      await act(async () => {
        await vi.runOnlyPendingTimersAsync()
      })
    }

    expect(screen.queryByText(/Could not refresh the library tools status/)).toBeNull()
    expect(screen.getByText('Analyzing 1 / 10…')).toBeTruthy()
  })

  it('shows the running job when a second start is refused', async () => {
    vi.mocked(getGenreLookup).mockResolvedValue(null)
    let running = {
      running: true,
      processed: 54,
      total: 3722,
      analyzed: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    }
    let started = { value: false }
    vi.mocked(getAudioAnalysis).mockImplementation(async () => started.value ? running : null)
    vi.mocked(startAudioAnalysis).mockImplementation(async () => {
      started.value = true
      return running
    })
    const onAnalysisStatus = vi.fn()

    render(
      <AudioAnalysisCard
        withAccessToken={withAccessToken}
        onAnalysisStatus={onAnalysisStatus}
      />,
    )
    fireEvent.click(await screen.findByRole('button', { name: 'Analyze audio' }))

    expect(await screen.findByText('Analyzing 54 / 3722…')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Stop analysis' })).toBeTruthy()
    expect(onAnalysisStatus).toHaveBeenCalledWith(running)
  })
})
