import { useEffect, useState } from 'react'
import { getScrobbling, updateScrobbling, type WithAccessToken } from './api'

/**
 * ListenBrainz scrobbling: the token belongs to the listener's own account, so
 * completed plays are submitted under their profile, not the server owner's.
 */
export function ScrobblingCard({ withAccessToken }: { withAccessToken: WithAccessToken }) {
  const [connected, setConnected] = useState(false)
  const [token, setToken] = useState('')
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    let active = true
    withAccessToken((access) => getScrobbling(access))
      .then((settings) => {
        if (!active) return
        setConnected(settings.listenBrainzConnected)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load scrobbling settings.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  async function save(nextToken: string | null) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const settings = await withAccessToken((access) => updateScrobbling(access, nextToken))
      setConnected(settings.listenBrainzConnected)
      setToken('')
      setNotice(settings.listenBrainzConnected
        ? 'ListenBrainz scrobbling is on.'
        : 'ListenBrainz scrobbling is off.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not save that ListenBrainz token.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="profile-card profile-form" aria-labelledby="scrobbling-heading">
      <div>
        <h2 id="scrobbling-heading">ListenBrainz</h2>
        <p>
          {connected
            ? 'Scrobbling is on. Completed plays are sent to ListenBrainz.'
            : 'Paste your ListenBrainz user token to scrobble completed plays.'}
        </p>
      </div>
      {error && <div className="notice notice--error" role="alert">{error}</div>}
      {notice && <div className="notice notice--success" role="status">{notice}</div>}
      {loading ? (
        <div className="library-state" role="status">Loading scrobbling settings…</div>
      ) : (
        <>
          <label htmlFor="listenbrainz-token">User token</label>
          <input
            autoComplete="off"
            id="listenbrainz-token"
            maxLength={200}
            onChange={(event) => setToken(event.target.value)}
            placeholder="Paste your ListenBrainz token"
            type="password"
            value={token}
          />
          <div className="profile-form__actions">
            <button
              className="primary-button"
              disabled={busy || token.trim().length === 0}
              type="button"
              onClick={() => void save(token.trim())}
            >
              {busy ? 'Saving…' : connected ? 'Update token' : 'Connect'}
            </button>
            {connected && (
              <button
                className="text-button"
                disabled={busy}
                type="button"
                onClick={() => void save(null)}
              >
                Disconnect
              </button>
            )}
          </div>
        </>
      )}
    </section>
  )
}
