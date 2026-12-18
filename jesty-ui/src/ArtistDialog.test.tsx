import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { blockArtist, getArtist, getBlockedArtists, unblockArtist } from './api'
import { ArtistDialog } from './ArtistDialog'

vi.mock('./api', () => ({
  getArtist: vi.fn(),
  getBlockedArtists: vi.fn(),
  blockArtist: vi.fn(),
  unblockArtist: vi.fn(),
}))

vi.mock('./CoverArt', () => ({
  CoverArt: () => null,
}))

const profile = {
  name: 'City Lights',
  pictureUrl: null,
  deezerUrl: null,
  fans: null,
  albums: [],
}

function renderDialog() {
  const withAccessToken = <T,>(run: (token: string) => Promise<T>) => run('token')
  render(
    <ArtistDialog
      artist="City Lights"
      songs={[]}
      accessToken="token"
      withAccessToken={withAccessToken}
      onOpenAlbum={vi.fn()}
      onClose={vi.fn()}
    />,
  )
}

describe('ArtistDialog', () => {
  afterEach(() => {
    cleanup()
    vi.clearAllMocks()
  })

  it('blocks the artist from recommendations and flips the toggle', async () => {
    vi.mocked(getArtist).mockResolvedValue(profile)
    vi.mocked(getBlockedArtists).mockResolvedValue([])
    vi.mocked(blockArtist).mockResolvedValue(undefined)
    renderDialog()

    const hide = await screen.findByRole('button', { name: /hide from recommendations/i })
    expect(hide.getAttribute('aria-pressed')).toBe('false')

    fireEvent.click(hide)

    expect(blockArtist).toHaveBeenCalledWith('token', 'City Lights')
    const show = await screen.findByRole('button', { name: /show in recommendations/i })
    expect(show.getAttribute('aria-pressed')).toBe('true')
  })

  it('shows a release Deezer lists with two dates only once', async () => {
    vi.mocked(getArtist).mockResolvedValue({
      ...profile,
      albums: [
        {
          title: 'Hold That Heat',
          coverUrl: null,
          releaseDate: '2022-04-22',
          recordType: 'single',
          link: null,
        },
        {
          title: 'Hold That Heat',
          coverUrl: null,
          releaseDate: '2022-04-20',
          recordType: 'single',
          link: null,
        },
      ],
    })
    vi.mocked(getBlockedArtists).mockResolvedValue([])
    renderDialog()

    const titles = await screen.findAllByText('Hold That Heat')
    expect(titles).toHaveLength(1)
  })

  it('offers to restore a blocked artist and calls unblock', async () => {
    vi.mocked(getArtist).mockResolvedValue(profile)
    vi.mocked(getBlockedArtists).mockResolvedValue(['city lights'])
    vi.mocked(unblockArtist).mockResolvedValue(undefined)
    renderDialog()

    const show = await screen.findByRole('button', { name: /show in recommendations/i })
    expect(show.getAttribute('aria-pressed')).toBe('true')

    fireEvent.click(show)

    expect(unblockArtist).toHaveBeenCalledWith('token', 'City Lights')
    await screen.findByRole('button', { name: /hide from recommendations/i })
  })
})
