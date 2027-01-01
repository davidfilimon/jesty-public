import { useCallback, useEffect, useState } from 'react'
import {
  addServerPeer,
  cancelServerSync,
  getSyncConfig,
  getSyncPairing,
  getSyncStatus,
  pairServer,
  removeServerPeer,
  rotateSyncKey,
  runServerSync,
  type ServerPeerInfo,
  type SyncConfig,
  type SyncPairing,
  type SyncStatus,
  type WithAccessToken,
} from './api'

/**
 * Admin-only card for pulling another Jesty server's library.
 *
 * The easy path is a pairing code: this server makes one, the other server
 * pastes it and gets the address and key in one go. The manual fields stay under
 * "Add it manually" for anyone who prefers them.
 */
export function ServerSyncCard({ withAccessToken }: { withAccessToken: WithAccessToken }) {
  const [config, setConfig] = useState<SyncConfig | null>(null)
  const [status, setStatus] = useState<SyncStatus | null>(null)
  const [pairing, setPairing] = useState<SyncPairing | null>(null)
  const [pairCode, setPairCode] = useState('')
  const [name, setName] = useState('')
  const [url, setUrl] = useState('')
  const [key, setKey] = useState('')
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  const load = useCallback(async () => {
    try {
      const result = await withAccessToken((token) => getSyncConfig(token))
      setConfig(result)
      if (result.status) setStatus(result.status)
      setError('')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not load the sync settings.')
    }
  }, [withAccessToken])

  useEffect(() => {
    let active = true
    withAccessToken((token) => getSyncConfig(token))
      .then((result) => {
        if (!active) return
        setConfig(result)
        if (result.status) setStatus(result.status)
        setError('')
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : 'Could not load the sync settings.')
        }
      })
    return () => {
      active = false
    }
  }, [withAccessToken])

  // Follow a running sync until it reports the end, so the counts and the
  // current track stay live without a reload.
  useEffect(() => {
    if (!status?.running) return
    const timer = window.setTimeout(() => {
      void withAccessToken((token) => getSyncStatus(token))
        .then((next) => {
          if (next) setStatus(next)
        })
        .catch(() => undefined)
    }, 1500)
    return () => window.clearTimeout(timer)
  }, [status, withAccessToken])

  async function copy(value: string, label: string) {
    try {
      await navigator.clipboard.writeText(value)
      setNotice(`${label} copied.`)
    } catch {
      setError('Could not copy to the clipboard. Select the text and copy it manually.')
    }
  }

  async function showPairing() {
    setBusy('pairing')
    setError('')
    try {
      setPairing(await withAccessToken((token) => getSyncPairing(token)))
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not create a pairing code.')
    } finally {
      setBusy('')
    }
  }

  async function connectWithCode() {
    if (busy) return
    setBusy('pair')
    setError('')
    setNotice('')
    try {
      const peer = await withAccessToken((token) => pairServer(token, pairCode.trim()))
      setConfig((current) => current
        ? { ...current, peers: [...current.peers, peer] }
        : current)
      setPairCode('')
      setNotice('Server connected. Press Sync now to copy its library.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'That pairing code was not accepted.')
    } finally {
      setBusy('')
    }
  }

  async function rotate() {
    if (!window.confirm('Generate a new key? Servers that use the old key stop working until you update them.')) {
      return
    }
    setBusy('rotate')
    setError('')
    setNotice('')
    try {
      const result = await withAccessToken((token) => rotateSyncKey(token))
      setConfig((current) => (current ? { ...current, syncKey: result.syncKey } : current))
      setPairing(null)
      setNotice('New key generated. Update the other server with it.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not rotate the key.')
    } finally {
      setBusy('')
    }
  }

  async function addPeer() {
    if (busy) return
    setBusy('add')
    setError('')
    setNotice('')
    try {
      const peer = await withAccessToken((token) =>
        addServerPeer(token, name.trim(), url.trim(), key.trim()))
      setConfig((current) => current
        ? { ...current, peers: [...current.peers, peer] }
        : current)
      setName('')
      setUrl('')
      setKey('')
      setNotice('Server added. Press Sync now to copy its library.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not add that server.')
    } finally {
      setBusy('')
    }
  }

  async function remove(peer: ServerPeerInfo) {
    if (!window.confirm(`Remove ${peer.name}? Its songs stay in the library.`)) {
      return
    }
    setBusy(peer.id)
    setError('')
    setNotice('')
    try {
      await withAccessToken((token) => removeServerPeer(token, peer.id))
      setConfig((current) => current
        ? { ...current, peers: current.peers.filter((item) => item.id !== peer.id) }
        : current)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not remove that server.')
    } finally {
      setBusy('')
    }
  }

  async function startSync(peer: ServerPeerInfo) {
    if (status?.running) return
    setBusy(peer.id)
    setError('')
    setNotice('')
    try {
      const next = await withAccessToken((token) => runServerSync(token, peer.id))
      if (next) setStatus(next)
      void load()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not start the sync.')
    } finally {
      setBusy('')
    }
  }

  async function cancel() {
    try {
      const next = await withAccessToken((token) => cancelServerSync(token))
      if (next) setStatus(next)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not cancel the sync.')
    }
  }

  const running = status?.running === true
  const percent = running && status && status.total > 0
    ? Math.min(100, Math.round((status.processed / status.total) * 100))
    : 0

  return (
    <section className="profile-card offline-card" aria-labelledby="server-sync-heading">
      <div>
        <h2 id="server-sync-heading">Server sync</h2>
        <p>
          Pull the library of another Jesty server. Only songs are copied; the
          other server's playlists are not brought over. Songs already here are
          matched by title, artist and length and never downloaded twice; an empty
          library copies everything at once.
        </p>
      </div>

      <div className="offline-card__field">
        <label htmlFor="server-sync-pairing">Connect with a pairing code</label>
        <input
          id="server-sync-pairing"
          onChange={(event) => setPairCode(event.target.value)}
          placeholder="Paste the JST1. code from the other server"
          spellCheck={false}
          value={pairCode}
        />
        <div className="offline-card__actions">
          <button
            className="primary-button"
            type="button"
            disabled={busy === 'pair' || !pairCode.trim()}
            onClick={() => void connectWithCode()}
          >
            {busy === 'pair' ? 'Connecting…' : 'Connect'}
          </button>
        </div>
        <p className="offline-card__note">
          On the other server open Profile › Server › Sync and copy its pairing
          code. It carries the address and the key, so there is nothing else to
          type.
        </p>
      </div>

      <div className="offline-card__field">
        <span className="sync-label">Pair with another server</span>
        {pairing ? (
          <>
            <input
              aria-label="This server's pairing code"
              readOnly
              spellCheck={false}
              value={pairing.code}
            />
            <div className="offline-card__actions">
              <button
                className="text-button"
                type="button"
                onClick={() => void copy(pairing.code, 'Pairing code')}
              >
                Copy code
              </button>
              <button className="text-button" type="button" onClick={() => setPairing(null)}>
                Hide
              </button>
            </div>
            <p className="offline-card__note">
              Paste this on the other server so it can pull from here. The code is
              created only now and is not stored anywhere.
            </p>
          </>
        ) : (
          <>
            <p className="offline-card__note">
              Hand this server to another one, the way you would share a party
              code. It includes this server's address and key.
            </p>
            <div className="offline-card__actions">
              <button
                className="primary-button"
                type="button"
                disabled={busy === 'pairing'}
                onClick={() => void showPairing()}
              >
                {busy === 'pairing' ? 'Creating…' : 'Create pairing code'}
              </button>
            </div>
          </>
        )}
      </div>

      <details className="sync-advanced">
        <summary>Add it manually</summary>
        {config?.syncKey && (
          <div className="offline-card__field">
            <label htmlFor="server-sync-key">This server's key</label>
            <input id="server-sync-key" readOnly spellCheck={false} value={config.syncKey} />
            <div className="offline-card__actions">
              <button
                className="text-button"
                type="button"
                onClick={() => void copy(config.syncKey ?? '', 'Key')}
              >
                Copy key
              </button>
              <button
                className="text-button"
                type="button"
                disabled={busy === 'rotate'}
                onClick={() => void rotate()}
              >
                {busy === 'rotate' ? 'Generating…' : 'New key'}
              </button>
            </div>
          </div>
        )}
        <div className="offline-card__field">
          <label htmlFor="server-sync-url">Address</label>
          <input
            id="server-sync-url"
            onChange={(event) => setUrl(event.target.value)}
            placeholder="https://music.example.com"
            spellCheck={false}
            value={url}
          />
          <input
            aria-label="Server name"
            onChange={(event) => setName(event.target.value)}
            placeholder="Name (optional)"
            value={name}
          />
          <input
            aria-label="Sync key from that server"
            onChange={(event) => setKey(event.target.value)}
            placeholder="Sync key from that server"
            spellCheck={false}
            value={key}
          />
          <div className="offline-card__actions">
            <button
              className="text-button"
              type="button"
              disabled={busy === 'add' || !url.trim() || !key.trim()}
              onClick={() => void addPeer()}
            >
              {busy === 'add' ? 'Adding…' : 'Add server'}
            </button>
          </div>
        </div>
      </details>

      {config && config.peers.length > 0 && (
        <ul className="sync-peers">
          {config.peers.map((peer) => (
            <li key={peer.id} className="sync-peer">
              <div className="sync-peer__text">
                <strong>{peer.name}</strong>
                <span>{peer.baseUrl}</span>
                <span>
                  {peer.lastSyncAt
                    ? `Last sync ${new Date(peer.lastSyncAt).toLocaleString()}`
                    : 'Never synced'}
                </span>
                {peer.lastSyncError && (
                  <span className="sync-peer__error">{peer.lastSyncError}</span>
                )}
              </div>
              <div className="sync-peer__actions">
                <button
                  className="primary-button"
                  type="button"
                  disabled={running || busy === peer.id}
                  onClick={() => void startSync(peer)}
                >
                  {busy === peer.id ? 'Starting…' : 'Sync now'}
                </button>
                <button
                  className="text-button"
                  type="button"
                  disabled={running || busy === peer.id}
                  onClick={() => void remove(peer)}
                >
                  Remove
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}

      {running && status && (
        <div className="offline-card__field" role="status">
          <p className="offline-card__notice">
            Syncing {status.peerName || 'the server'}: {status.processed} / {status.total}
            {status.currentTitle ? ` · ${status.currentTitle}` : ''}
          </p>
          <div className="sync-progress" aria-hidden="true">
            <span style={{ width: `${percent}%` }} />
          </div>
          <div className="offline-card__actions">
            <button className="text-button" type="button" onClick={() => void cancel()}>
              Stop
            </button>
          </div>
        </div>
      )}

      {!running && status?.message && (
        <p className="offline-card__notice" role="status">{status.message}</p>
      )}
      {notice && <p className="offline-card__notice" role="status">{notice}</p>}
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
