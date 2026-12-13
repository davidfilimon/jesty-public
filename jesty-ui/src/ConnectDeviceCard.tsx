import { useEffect, useRef, useState } from 'react'
import {
  getServerConnectInfo,
  getServerConnectQr,
  type ServerConnectInfo,
  type WithAccessToken,
} from './api'

/**
 * Admin-only card: the address and invite code a phone needs, drawn as a QR.
 *
 * The code is only created when the admin asks for it, because it is not needed
 * on screen all the time. It is a `jesty://connect` link, so the app can fill in
 * the server and the invite itself.
 */
export function ConnectDeviceCard({
  withAccessToken,
  onCodeCreated,
}: {
  withAccessToken: WithAccessToken
  /** Fired after a code is created, so the invite list can pick up the reusable one. */
  onCodeCreated?: () => void
}) {
  const [open, setOpen] = useState(false)
  const [loading, setLoading] = useState(false)
  const [info, setInfo] = useState<ServerConnectInfo | null>(null)
  const [qr, setQr] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const qrRef = useRef('')

  useEffect(() => () => {
    if (qrRef.current) URL.revokeObjectURL(qrRef.current)
  }, [])

  async function show() {
    setLoading(true)
    setError('')
    setNotice('')
    try {
      const result = await withAccessToken((token) => getServerConnectInfo(token))
      setInfo(result)
      const blob = await withAccessToken((token) => getServerConnectQr(token))
      if (blob) {
        if (qrRef.current) URL.revokeObjectURL(qrRef.current)
        qrRef.current = URL.createObjectURL(blob)
        setQr(qrRef.current)
      }
      setOpen(true)
      // The server keeps a reusable "Phone connect" invite for the QR; the invite
      // list below was loaded before it existed, so it has to reload now.
      onCodeCreated?.()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not prepare the pairing code.')
    } finally {
      setLoading(false)
    }
  }

  function hide() {
    if (qrRef.current) {
      URL.revokeObjectURL(qrRef.current)
      qrRef.current = ''
    }
    setQr('')
    setInfo(null)
    setOpen(false)
  }

  async function copy(value: string, label: string) {
    try {
      await navigator.clipboard.writeText(value)
      setNotice(`${label} copied.`)
    } catch {
      setError('Could not copy to the clipboard. Select the text and copy it manually.')
    }
  }

  return (
    <section className="profile-card offline-card" aria-labelledby="connect-device-heading">
      <div>
        <h2 id="connect-device-heading">Connect a phone</h2>
        <p>
          Scan a code with the Jesty app on your phone. It fills in this server's
          address and the invite code, so nobody has to type them. The code is
          created only when you ask for it.
        </p>
      </div>

      <div className="offline-card__actions">
        {open ? (
          <button className="text-button" type="button" onClick={hide}>
            Hide code
          </button>
        ) : (
          <button
            className="primary-button"
            type="button"
            disabled={loading}
            onClick={() => void show()}
          >
            {loading ? 'Creating…' : 'Show pairing QR'}
          </button>
        )}
      </div>

      {open && qr && (
        <img className="connect-qr" src={qr} alt="QR code with the server address" />
      )}

      {open && info && (
        <div className="offline-card__field">
          <label htmlFor="connect-server-url">Server address</label>
          <input id="connect-server-url" readOnly spellCheck={false} value={info.url} />
          {info.inviteCode && (
            <>
              <label htmlFor="connect-invite-code">Invite code</label>
              <input id="connect-invite-code" readOnly spellCheck={false} value={info.inviteCode} />
            </>
          )}
          <div className="offline-card__actions">
            <button
              className="text-button"
              type="button"
              onClick={() => void copy(info.url, 'Address')}
            >
              Copy address
            </button>
            {info.inviteCode && (
              <button
                className="text-button"
                type="button"
                onClick={() => void copy(info.inviteCode ?? '', 'Invite code')}
              >
                Copy invite code
              </button>
            )}
          </div>
          <p className="offline-card__note">
            {info.requireInvite
              ? 'Accounts need an invite code. This code is reusable; revoke it from Invites when you no longer need it.'
              : 'Invitations are off, so the code only fills in the address.'}
            {' '}
            The address is the public tunnel host when one is running, otherwise
            this server's address on your network.
          </p>
        </div>
      )}

      {notice && <p className="offline-card__notice" role="status">{notice}</p>}
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
