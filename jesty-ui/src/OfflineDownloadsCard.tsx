import { useCallback, useEffect, useState } from 'react'
import {
  clearOfflineDownloads,
  getOfflinePlaylists,
  getOfflineStorage,
  offlineDownloadsSupported,
  offlineUsageBytes,
  removeOfflinePlaylist,
  setOfflineStorage,
  type OfflinePlaylist,
  type OfflineStorageInfo,
} from './offline'

function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 MB'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit += 1
  }
  return `${value >= 10 || unit === 0 ? Math.round(value) : value.toFixed(1)} ${units[unit]}`
}

/**
 * Profile card for the downloads kept on this device. The desktop shell lets the
 * user choose a real folder; browsers, phones and the dev build hide the path and
 * explain that the device manages the files itself.
 */
export function OfflineDownloadsCard() {
  const supported = offlineDownloadsSupported()
  const [storage, setStorage] = useState<OfflineStorageInfo | null>(null)
  const [items, setItems] = useState<OfflinePlaylist[]>(() => getOfflinePlaylists())
  const [path, setPath] = useState('')
  const [bytes, setBytes] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  const load = useCallback(async () => {
    const [info, usage] = await Promise.all([getOfflineStorage(), offlineUsageBytes()])
    setStorage(info)
    setPath(info.location ?? '')
    setItems(getOfflinePlaylists())
    setBytes(usage)
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  async function saveLocation() {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      const info = await setOfflineStorage(path.trim())
      setStorage(info)
      setPath(info.location ?? '')
      setNotice('New downloads will be saved in that folder.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not change the download folder.')
    } finally {
      setBusy(false)
    }
  }

  async function applyDefault() {
    const fallback = storage?.defaultLocation
    if (!fallback) return
    setPath(fallback)
    setError('')
    setNotice('')
    setBusy(true)
    try {
      const info = await setOfflineStorage(fallback)
      setStorage(info)
      setPath(info.location ?? '')
      setNotice('New downloads will be saved in the default folder.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not change the download folder.')
    } finally {
      setBusy(false)
    }
  }

  async function removeOne(playlistId: string) {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      await removeOfflinePlaylist(playlistId)
      await load()
      setNotice('The downloaded copy was removed from this device.')
    } finally {
      setBusy(false)
    }
  }

  async function removeAll() {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      await clearOfflineDownloads()
      await load()
      setNotice('Downloaded playlists were removed from this device.')
    } finally {
      setBusy(false)
    }
  }

  // The web build no longer offers offline downloads. A visitor from an older
  // version can still see and remove what was kept here.
  if (!supported && items.length === 0) return null

  return (
    <section className="profile-card offline-card" aria-labelledby="offline-heading">
      <div>
        <h2 id="offline-heading">Offline downloads</h2>
        <p>
          Only playlists can be downloaded, and only when you choose them from a
          playlist page. Downloaded playlists keep working without a connection.
        </p>
      </div>

      <div className="offline-card__summary">
        <span>
          {items.length === 1 ? '1 playlist' : `${items.length} playlists`} · {formatBytes(bytes)}
        </span>
        {items.length > 0 && (
          <button
            className="text-button"
            type="button"
            disabled={busy}
            onClick={() => void removeAll()}
          >
            Remove all downloads
          </button>
        )}
      </div>

      {items.length > 0 && (
        <ul className="offline-card__list">
          {items.map((playlist) => (
            <li key={playlist.id}>
              <span title={playlist.name}>{playlist.name}</span>
              <button
                className="text-button"
                type="button"
                disabled={busy}
                onClick={() => void removeOne(playlist.id)}
              >
                Remove
              </button>
            </li>
          ))}
        </ul>
      )}

      {storage?.configurable ? (
        <div className="offline-card__field">
          <label htmlFor="offline-path">Download folder</label>
          <input
            id="offline-path"
            onChange={(event) => setPath(event.target.value)}
            placeholder={storage.defaultLocation ?? '/home/you/Music/Jesty'}
            spellCheck={false}
            value={path}
          />
          <div className="offline-card__actions">
            <button
              className="primary-button"
              type="button"
              disabled={busy || !path.trim()}
              onClick={() => void saveLocation()}
            >
              {busy ? 'Saving…' : 'Save folder'}
            </button>
            {storage.defaultLocation && (
              <button
                className="text-button"
                type="button"
                disabled={busy}
                onClick={() => void applyDefault()}
              >
                Use default
              </button>
            )}
          </div>
          <p className="offline-card__note">
            Changing the folder only affects new downloads. Tracks you already
            downloaded stay where they were saved.
          </p>
        </div>
      ) : (
        <p className="offline-card__note">
          This device stores downloads automatically, in the space Jesty is given
          for app data, so there is no folder to choose.
        </p>
      )}

      {!supported && (
        <p className="offline-card__note">
          New offline downloads are only available in the desktop app. These
          copies were made by an older version and can be removed here.
        </p>
      )}

      {notice && <p className="offline-card__notice" role="status">{notice}</p>}
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
