import { useEffect, useState } from 'react'
import {
  getSessions,
  revokeSession,
  type SessionInfo,
  type WithAccessToken,
} from './api'

/**
 * The devices signed in to this account. Revoking another device signs it out
 * on its next request; revoking the current one signs this browser out too.
 */
export function SessionsCard({
  withAccessToken,
  onCurrentRevoked,
}: {
  withAccessToken: WithAccessToken
  onCurrentRevoked?: () => void
}) {
  const [sessions, setSessions] = useState<SessionInfo[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busyId, setBusyId] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    withAccessToken((token) => getSessions(token))
      .then((list) => {
        if (!active) return
        setSessions(list)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load the signed-in devices.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  async function signOut(session: SessionInfo) {
    setBusyId(session.id)
    setError('')
    try {
      await withAccessToken((token) => revokeSession(token, session.id))
      if (session.current) {
        onCurrentRevoked?.()
        return
      }
      setSessions((current) => current.filter((item) => item.id !== session.id))
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not sign that device out.')
    } finally {
      setBusyId(null)
    }
  }

  return (
    <section className="profile-card invite-manager" aria-labelledby="sessions-heading">
      <div>
        <h2 id="sessions-heading">Signed-in devices</h2>
        <p>Every device using your account. Sign out one you no longer use or lost.</p>
      </div>

      {error && <div className="notice notice--error" role="alert">{error}</div>}

      {loading ? (
        <div className="library-state" role="status">Loading devices…</div>
      ) : sessions.length === 0 ? (
        <p>No active sessions.</p>
      ) : (
        <ul className="invite-list">
          {sessions.map((session) => (
            <li key={session.id} className="invite-item">
              <div className="account-item__who">
                <strong>{session.deviceName || 'Unknown device'}</strong>
                <span className="invite-note">
                  Last seen {new Date(session.lastSeenAt).toLocaleString()}
                </span>
              </div>
              <div className="invite-item__meta">
                {session.current && <span className="invite-badge">This device</span>}
                <button
                  className="text-button"
                  disabled={busyId === session.id}
                  type="button"
                  onClick={() => void signOut(session)}
                >
                  {busyId === session.id ? 'Signing out…' : 'Sign out'}
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
