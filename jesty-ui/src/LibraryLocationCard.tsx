import { useCallback, useEffect, useState } from 'react'
import {
  getLibraryLocation,
  updateLibraryLocation,
  type LibraryLocation,
  type WithAccessToken,
} from './api'

/**
 * Admin-only card: where the server saves imported songs and downloads. The
 * value is stored next to the setup file and applies to new imports immediately;
 * existing files are never moved.
 */
export function LibraryLocationCard({ withAccessToken }: { withAccessToken: WithAccessToken }) {
  const [location, setLocation] = useState<LibraryLocation | null>(null)
  const [path, setPath] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  const load = useCallback(async () => {
    try {
      const result = await withAccessToken((token) => getLibraryLocation(token))
      setLocation(result)
      setPath(result.path)
      setError('')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not load the library folder.')
    }
  }, [withAccessToken])

  useEffect(() => {
    void load()
  }, [load])

  async function save() {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      const result = await withAccessToken((token) => updateLibraryLocation(token, path.trim()))
      setLocation(result)
      setPath(result.path)
      setNotice('New imports will be saved in that folder.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not change the library folder.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="profile-card offline-card" aria-labelledby="library-location-heading">
      <div>
        <h2 id="library-location-heading">Server library folder</h2>
        <p>
          Where this server writes imported songs and playlists. Every client sees
          the music from here, so this is not the folder used for offline downloads.
        </p>
      </div>

      <div className="offline-card__field">
        <label htmlFor="library-location-path">Folder on the server</label>
        <input
          id="library-location-path"
          onChange={(event) => setPath(event.target.value)}
          placeholder={location?.defaultPath ?? 'music'}
          spellCheck={false}
          value={path}
        />
        <div className="offline-card__actions">
          <button
            className="primary-button"
            type="button"
            disabled={busy || !path.trim() || path.trim() === location?.path}
            onClick={() => void save()}
          >
            {busy ? 'Saving…' : 'Save folder'}
          </button>
          {location?.defaultPath && (
            <button
              className="text-button"
              type="button"
              disabled={busy || location.path === location.defaultPath}
              onClick={() => setPath(location.defaultPath)}
            >
              Use default
            </button>
          )}
        </div>
        <p className="offline-card__note">
          The folder is created if it does not exist. Changing it does not move
          existing files, and the next scan only looks at the new folder — move
          your music there first, or the library will look empty until you point
          this back at the old folder.
        </p>
      </div>

      {notice && <p className="offline-card__notice" role="status">{notice}</p>}
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
