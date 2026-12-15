import { useEffect, useState } from 'react'
import {
  getAdminUsers,
  resetUserPassword,
  type AdminPasswordReset,
  type AdminUserSummary,
  type WithAccessToken,
} from './api'

/**
 * Admin-only account list. Its one job is helping a listener who forgot their
 * password: the server generates a one-time password, signs that account out on
 * every device, and shows the password here once to pass along.
 */
export function AccountManagerCard({
  withAccessToken,
  currentUserId,
}: {
  withAccessToken: WithAccessToken
  currentUserId: string
}) {
  const [users, setUsers] = useState<AdminUserSummary[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busyId, setBusyId] = useState<string | null>(null)
  const [reset, setReset] = useState<AdminPasswordReset | null>(null)
  const [copied, setCopied] = useState(false)

  useEffect(() => {
    let active = true
    withAccessToken((token) => getAdminUsers(token))
      .then((list) => {
        if (!active) return
        setUsers(list)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load the accounts.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  async function resetPassword(user: AdminUserSummary) {
    setBusyId(user.id)
    setError('')
    setReset(null)
    setCopied(false)
    try {
      const result = await withAccessToken((token) => resetUserPassword(token, user.id))
      setReset(result)
      // A reset also clears the account's login lockout.
      setUsers((current) => current.map((item) =>
        item.id === user.id ? { ...item, locked: false } : item))
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not reset that password.')
    } finally {
      setBusyId(null)
    }
  }

  async function copy() {
    if (!reset) return
    try {
      await navigator.clipboard.writeText(reset.password)
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1500)
    } catch {
      setError('Could not copy the password. Select it manually.')
    }
  }

  return (
    <section className="profile-card invite-manager" aria-labelledby="accounts-heading">
      <div>
        <h2 id="accounts-heading">Accounts</h2>
        <p>
          Reset a password for someone who forgot theirs. Their devices are signed out
          and the new password is shown once for you to pass along.
        </p>
      </div>

      {error && <div className="notice notice--error" role="alert">{error}</div>}

      {reset && (
        <div className="notice notice--success account-reset" role="status">
          <span>
            New password for <strong>{reset.username}</strong>:{' '}
            <code>{reset.password}</code>
          </span>
          <button className="text-button" type="button" onClick={() => void copy()}>
            {copied ? 'Copied' : 'Copy'}
          </button>
        </div>
      )}

      {loading ? (
        <div className="library-state" role="status">Loading accounts…</div>
      ) : (
        <ul className="invite-list">
          {users.map((user) => (
            <li key={user.id} className="invite-item">
              <div className="account-item__who">
                <strong>{user.username}</strong>
                <span className="invite-note">
                  {user.email ?? 'No email'} · {user.role === 'admin' ? 'Administrator' : 'User'}
                </span>
              </div>
              <div className="invite-item__meta">
                {user.locked && (
                  <span className="invite-badge invite-badge--expired">Locked</span>
                )}
                {user.id === currentUserId
                  ? <span className="invite-uses">That is you</span>
                  : (
                    <button
                      className="text-button"
                      disabled={busyId === user.id}
                      type="button"
                      onClick={() => void resetPassword(user)}
                    >
                      {busyId === user.id ? 'Resetting…' : 'Reset password'}
                    </button>
                  )}
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
