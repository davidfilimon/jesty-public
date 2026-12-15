import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { getAdminUsers, resetUserPassword, type WithAccessToken } from './api'
import { AccountManagerCard } from './AccountManagerCard'

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual,
    getAdminUsers: vi.fn(),
    resetUserPassword: vi.fn(),
  }
})

describe('AccountManagerCard', () => {
  afterEach(() => {
    cleanup()
    vi.clearAllMocks()
  })

  it('resets another account and shows the one-time password once', async () => {
    vi.mocked(getAdminUsers).mockResolvedValue([
      {
        id: 'me',
        username: 'owner',
        email: 'owner@example.com',
        role: 'admin',
        createdAt: '2026-12-01T12:00:00Z',
        locked: false,
      },
      {
        id: 'friend',
        username: 'listener',
        email: null,
        role: 'user',
        createdAt: '2026-12-01T12:00:00Z',
        locked: true,
      },
    ])
    vi.mocked(resetUserPassword).mockResolvedValue({
      userId: 'friend',
      username: 'listener',
      password: 'OneTimePassword123',
    })
    const withAccessToken: WithAccessToken = (action) => action('token')

    render(<AccountManagerCard withAccessToken={withAccessToken} currentUserId="me" />)

    expect(await screen.findByText('listener')).toBeTruthy()
    expect(screen.getByText('Locked')).toBeTruthy()
    // An admin does not reset their own password from this list.
    expect(screen.getAllByRole('button', { name: 'Reset password' })).toHaveLength(1)
    expect(screen.getByText('That is you')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))

    expect(await screen.findByText('OneTimePassword123')).toBeTruthy()
    expect(resetUserPassword).toHaveBeenCalledWith('token', 'friend')
    // A reset clears the lockout shown next to the account.
    await waitFor(() => expect(screen.queryByText('Locked')).toBeNull())
  })
})
