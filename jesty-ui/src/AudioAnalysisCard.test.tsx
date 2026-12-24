import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  getAudioAnalysis,
  getGenreLookup,
  scanLibrary,
  startAudioAnalysis,
  startGenreLookup,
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
    vi.mocked(scanLibrary).mockReset()
    vi.mocked(startAudioAnalysis).mockReset()
    vi.mocked(startGenreLookup).mockReset()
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

  it('runs scan, genre lookup and audio analysis from one button', async () => {
    vi.mocked(scanLibrary).mockResolvedValue({
      discoveredCount: 10,
      addedCount: 2,
      updatedCount: 1,
      removedCount: 0,
    })
    const runningGenres = {
      running: true,
      processed: 1,
      total: 10,
      tagged: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    }
    const running = {
      running: true,
      processed: 54,
      total: 3722,
      analyzed: 0,
      message: null,
      startedAt: '2026-12-09T10:00:00Z',
      finishedAt: null,
    }
    let started = { value: false }
    vi.mocked(getGenreLookup).mockImplementation(async () => started.value ? runningGenres : null)
    vi.mocked(getAudioAnalysis).mockImplementation(async () => started.value ? running : null)
    vi.mocked(startGenreLookup).mockImplementation(async () => runningGenres)
    vi.mocked(startAudioAnalysis).mockImplementation(async () => {
      started.value = true
      return running
    })
    const onAnalysisStatus = vi.fn()
    const onGenreLookupStatus = vi.fn()

    render(
      <AudioAnalysisCard
        withAccessToken={withAccessToken}
        onAnalysisStatus={onAnalysisStatus}
        onGenreLookupStatus={onGenreLookupStatus}
      />,
    )
    fireEvent.click(await screen.findByRole('button', { name: 'Update library' }))

    expect(await screen.findByText('Scan finished: 2 new, 1 updated.')).toBeTruthy()
    expect(await screen.findByText('Looking up genres 1 / 10…')).toBeTruthy()
    expect(await screen.findByText('Analyzing 54 / 3722…')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Stop analysis' })).toBeTruthy()
    expect(scanLibrary).toHaveBeenCalledWith('token')
    expect(startGenreLookup).toHaveBeenCalledWith('token')
    expect(startAudioAnalysis).toHaveBeenCalledWith('token')
    expect(onGenreLookupStatus).toHaveBeenCalledWith(runningGenres)
    expect(onAnalysisStatus).toHaveBeenCalledWith(running)
  })
})
