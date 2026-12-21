import { beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen } from '@testing-library/react'
import { WhatsNewDialog } from './WhatsNewDialog'
import {
  markWhatsNewSeen,
  pendingWhatsNewVersion,
  resolveClientVersion,
} from './whatsNew'

describe('whats new', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('announces each client version only once', () => {
    expect(pendingWhatsNewVersion('1.0.5')).toBe('1.0.5')
    markWhatsNewSeen('1.0.5')
    expect(pendingWhatsNewVersion('1.0.5')).toBeNull()
    expect(pendingWhatsNewVersion('1.0.6')).toBe('1.0.6')
  })

  it('does not resolve a version for local dev builds', async () => {
    expect(await resolveClientVersion(false)).toBeNull()
  })

  it('renders the update highlights and closes from the primary action', () => {
    const onClose = vi.fn()
    render(<WhatsNewDialog version="1.0.5" onClose={onClose} />)

    expect(screen.getByRole('dialog', { name: 'Fresh in Jesty' })).toBeTruthy()
    expect(screen.getByText('v1.0.5')).toBeTruthy()
    expect(screen.getByText('Smart playlists that follow your rules')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Start listening' }))
    expect(onClose).toHaveBeenCalledTimes(1)
  })
})
