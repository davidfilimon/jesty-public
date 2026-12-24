import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { TastePickerDialog } from './TastePicker'
import type { TasteProfile } from './api'

const sampleProfile: TasteProfile = {
  configured: false,
  genres: [],
  origins: [],
  artists: [],
  availableGenres: [{ id: 'rock', label: 'Rock', songCount: 12 }],
  availableOrigins: [{ id: 'RO', label: 'Romania', songCount: 8 }],
  availableArtists: [{ name: 'Smiley', songCount: 8 }],
}

afterEach(() => {
  cleanup()
  document.body.style.overflow = ''
})

describe('TastePickerDialog', () => {
  it('renders via a portal on document.body and closes on Escape', () => {
    const onClose = vi.fn()
    const { container } = render(
      <div className="profile-panel">
        <TastePickerDialog
          mode="profile"
          onClose={onClose}
          onSave={vi.fn()}
          profile={sampleProfile}
        />
      </div>,
    )

    const dialog = screen.getByRole('dialog', { name: 'Your taste' })
    expect(container.contains(dialog)).toBe(false)
    expect(document.body.contains(dialog)).toBe(true)
    expect(document.body.style.overflow).toBe('hidden')

    fireEvent.keyDown(window, { key: 'Escape' })
    expect(onClose).toHaveBeenCalledTimes(1)
  })
})
