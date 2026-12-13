import { useEffect, useState, type FormEvent } from 'react'
import {
  createInvite,
  getInvites,
  getServerSettings,
  revokeInvite,
  updateServerSettings,
  type Invite,
  type ServerSettings,
  type WithAccessToken,
} from './api'

function inviteStatus(invite: Invite): { label: string; modifier: string } {
  if (invite.maxUses !== null && invite.useCount >= invite.maxUses) {
    return { label: 'Used up', modifier: 'used' }
  }
  if (invite.expiresAt && new Date(invite.expiresAt) <= new Date()) {
    return { label: 'Expired', modifier: 'expired' }
  }
  return { label: 'Active', modifier: 'active' }
}

export function InviteManager({ withAccessToken }: { withAccessToken: WithAccessToken }) {
  const [invites, setInvites] = useState<Invite[]>([])
  const [settings, setSettings] = useState<ServerSettings | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [note, setNote] = useState('')
  const [expiresInDays, setExpiresInDays] = useState('')
  const [maxUses, setMaxUses] = useState('')
  const [creating, setCreating] = useState(false)
  const [savingSettings, setSavingSettings] = useState(false)
  const [busyId, setBusyId] = useState<string | null>(null)
  const [copiedId, setCopiedId] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    Promise.all([
      withAccessToken((accessToken) => getInvites(accessToken)),
      withAccessToken((accessToken) => getServerSettings(accessToken)),
    ])
      .then(([inviteList, serverSettings]) => {
        if (!active) return
        setInvites(inviteList)
        setSettings(serverSettings)
      })
      .catch((loadError: unknown) => {
        if (active) {
          setError(loadError instanceof Error ? loadError.message : 'Could not load invites.')
        }
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  async function toggleRequireInvite(next: boolean) {
    setSavingSettings(true)
    setError('')
    setNotice('')
    try {
      const updated = await withAccessToken((accessToken) =>
        updateServerSettings(accessToken, next))
      setSettings(updated)
      setNotice(next
        ? 'Invite codes are now required for new accounts.'
        : 'Anyone can now create an account.')
    } catch (toggleError) {
      setError(toggleError instanceof Error ? toggleError.message : 'Could not save the setting.')
    } finally {
      setSavingSettings(false)
    }
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setCreating(true)
    setError('')
    setNotice('')
    try {
      const days = expiresInDays.trim() ? Number(expiresInDays) : null
      const uses = maxUses.trim() ? Number(maxUses) : null
      const invite = await withAccessToken((accessToken) =>
        createInvite(accessToken, note.trim() || null, days, uses))
      setInvites((current) => [invite, ...current])
      setNote('')
      setExpiresInDays('')
      setMaxUses('')
      setNotice('Invite created. Share the code with your friends.')
    } catch (createError) {
      setError(createError instanceof Error ? createError.message : 'Could not create the invite.')
    } finally {
      setCreating(false)
    }
  }

  async function revoke(invite: Invite) {
    setBusyId(invite.id)
    setError('')
    setNotice('')
    try {
      await withAccessToken((accessToken) => revokeInvite(accessToken, invite.id))
      setInvites((current) => current.filter((item) => item.id !== invite.id))
    } catch (revokeError) {
      setError(revokeError instanceof Error ? revokeError.message : 'Could not revoke the invite.')
    } finally {
      setBusyId(null)
    }
  }

  async function copy(invite: Invite) {
    try {
      await navigator.clipboard.writeText(invite.code)
      setCopiedId(invite.id)
      window.setTimeout(
        () => setCopiedId((current) => (current === invite.id ? null : current)),
        1500,
      )
    } catch {
      setError('Could not copy the code. Select it manually.')
    }
  }

  return (
    <section className="profile-card invite-manager" aria-labelledby="invites-heading">
      <div>
        <h2 id="invites-heading">Invites</h2>
        <p>Control who can create an account and share codes with your friends.</p>
      </div>

      <label className="settings-toggle">
        <input
          checked={settings?.requireInvite ?? false}
          disabled={savingSettings || !settings}
          onChange={(event) => void toggleRequireInvite(event.target.checked)}
          type="checkbox"
        />
        <span>Require an invite code to create an account</span>
      </label>

      <form className="invite-form" onSubmit={(event) => void submit(event)}>
        <div className="invite-form__field">
          <label htmlFor="invite-note">Note (optional)</label>
          <input
            id="invite-note"
            maxLength={200}
            onChange={(event) => setNote(event.target.value)}
            placeholder="Who is this for?"
            value={note}
          />
        </div>
        <div className="invite-form__field">
          <label htmlFor="invite-expiry">Expires in days (optional)</label>
          <input
            id="invite-expiry"
            inputMode="numeric"
            max={365}
            min={1}
            onChange={(event) => setExpiresInDays(event.target.value)}
            placeholder="Never"
            type="number"
            value={expiresInDays}
          />
        </div>
        <div className="invite-form__field">
          <label htmlFor="invite-max-uses">Max uses (optional)</label>
          <input
            id="invite-max-uses"
            inputMode="numeric"
            max={1000}
            min={1}
            onChange={(event) => setMaxUses(event.target.value)}
            placeholder="Unlimited"
            type="number"
            value={maxUses}
          />
        </div>
        <button className="primary-button" disabled={creating} type="submit">
          {creating ? 'Creating…' : 'Create invite'}
        </button>
      </form>

      {error && <div className="notice notice--error" role="alert">{error}</div>}
      {notice && <div className="notice notice--success" role="status">{notice}</div>}

      {loading ? (
        <div className="library-state" role="status">Loading invites…</div>
      ) : invites.length === 0 ? (
        <p className="invite-empty">No invites yet.</p>
      ) : (
        <ul className="invite-list">
          {invites.map((invite) => {
            const status = inviteStatus(invite)
            return (
              <li key={invite.id} className="invite-item">
                <div className="invite-item__code">
                  <code>{invite.code}</code>
                  <button className="text-button" type="button" onClick={() => void copy(invite)}>
                    {copiedId === invite.id ? 'Copied' : 'Copy'}
                  </button>
                </div>
                <div className="invite-item__meta">
                  {invite.note && <span className="invite-note">{invite.note}</span>}
                  <span className={`invite-badge invite-badge--${status.modifier}`}>
                    {status.label}
                  </span>
                  <span className="invite-uses">
                    {invite.useCount}
                    {invite.maxUses !== null ? ` / ${invite.maxUses}` : ''} used
                  </span>
                </div>
                <button
                  className="text-button"
                  disabled={busyId === invite.id}
                  type="button"
                  onClick={() => void revoke(invite)}
                >
                  {busyId === invite.id ? 'Removing…' : 'Revoke'}
                </button>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
