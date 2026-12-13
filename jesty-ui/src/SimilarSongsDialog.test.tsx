import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { getSimilarSongs, type Song } from './api'
import { SimilarSongsDialog } from './SimilarSongsDialog'

vi.mock('./api', () => ({
  getSimilarSongs: vi.fn(),
}))

vi.mock('./CoverArt', () => ({
  CoverArt: () => null,
}))

const seed: Song = {
  id: 'song-1',
  title: 'First Train',
  artist: 'City Lights',
  album: 'Weekend Synth',
  filePath: '/music/Artist/Weekend Synth/first-train.m4a',
  format: 'm4a',
  durationSeconds: 75,
  sizeBytes: 1200,
  modifiedAt: '2026-12-01T12:00:00Z',
  indexedAt: '2026-12-02T12:00:00Z',
}

const similar: Song = {
  id: 'song-2',
  title: 'Quiet Orbit',
  artist: 'City Lights',
  album: 'Weekend Synth',
  filePath: '/music/Artist/Weekend Synth/quiet-orbit.m4a',
  format: 'm4a',
  durationSeconds: 90,
  sizeBytes: 1400,
  modifiedAt: '2026-12-01T12:00:00Z',
  indexedAt: '2026-12-02T12:00:00Z',
}

function renderDialog(onPlaySong = vi.fn()) {
  render(
    <SimilarSongsDialog
      seed={seed}
      accessToken="token"
      currentSongId={null}
      isPlaying={false}
      playbackBusy={false}
      onPlaySong={onPlaySong}
      onShufflePlay={vi.fn()}
      onAddToQueue={vi.fn()}
      onPlayNext={vi.fn()}
      onClose={vi.fn()}
    />,
  )
  return onPlaySong
}

describe('SimilarSongsDialog', () => {
  afterEach(() => {
    cleanup()
    vi.mocked(getSimilarSongs).mockReset()
  })

  it('shows the similar tracks and plays them as one queue', async () => {
    vi.mocked(getSimilarSongs).mockResolvedValue([
      { song: similar, reason: 'Same artist' },
    ])
    const onPlaySong = renderDialog()

    expect(await screen.findByText('Same artist')).toBeTruthy()
    expect(getSimilarSongs).toHaveBeenCalledWith('token', 'song-1', 20)

    fireEvent.click(screen.getByRole('button', { name: 'Play Quiet Orbit' }))
    expect(onPlaySong).toHaveBeenCalledWith(
      similar,
      [similar],
      'Similar to First Train',
      0,
    )
  })

  it('explains when there is nothing similar yet', async () => {
    vi.mocked(getSimilarSongs).mockResolvedValue([])
    renderDialog()

    expect(await screen.findByText(/No similar songs yet/)).toBeTruthy()
  })

  it('shows the server error instead of an empty shelf', async () => {
    vi.mocked(getSimilarSongs).mockRejectedValue(new Error('The server is unavailable.'))
    renderDialog()

    expect(await screen.findByText('The server is unavailable.')).toBeTruthy()
  })
})
