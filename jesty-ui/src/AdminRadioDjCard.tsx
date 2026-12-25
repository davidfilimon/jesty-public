import { useEffect, useState, type FormEvent } from 'react'
import {
  getAdminRadioDjSettings,
  updateAdminRadioDjSettings,
  type AdminRadioDjSettings,
  type WithAccessToken,
} from './api'

interface AdminRadioDjCardProps {
  withAccessToken: WithAccessToken
}

/**
 * Admin-only server configuration for the AI Radio DJ. Stores the Gemini API
 * key on the server (never echoed back to the browser) so listeners can toggle
 * Radio DJ on without touching environment files.
 */
export function AdminRadioDjCard({ withAccessToken }: AdminRadioDjCardProps) {
  const [settings, setSettings] = useState<AdminRadioDjSettings | null>(null)
  const [enabled, setEnabled] = useState(true)
  const [stationName, setStationName] = useState('Jesty FM')
  const [geminiModel, setGeminiModel] = useState('gemini-2.5-flash-preview-tts')
  const [apiKeyInput, setApiKeyInput] = useState('')
  const [saving, setSaving] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    let cancelled = false
    void withAccessToken((token) => getAdminRadioDjSettings(token))
      .then((next) => {
        if (cancelled) return
        setSettings(next)
        setEnabled(next.enabled)
        setStationName(next.stationName)
        setGeminiModel(next.geminiModel)
      })
      .catch(() => {
        // Older server without admin Radio DJ settings.
      })
    return () => {
      cancelled = true
    }
  }, [withAccessToken])

  const save = async (event: FormEvent) => {
    event.preventDefault()
    setSaving(true)
    setNotice('')
    setError('')
    try {
      const next = await withAccessToken((token) =>
        updateAdminRadioDjSettings(token, {
          enabled,
          stationName,
          geminiModel,
          geminiApiKey: apiKeyInput.trim() || undefined,
        }),
      )
      setSettings(next)
      setStationName(next.stationName)
      setGeminiModel(next.geminiModel)
      setApiKeyInput('')
      setNotice('Radio DJ settings saved.')
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Could not save Radio DJ settings.')
    } finally {
      setSaving(false)
    }
  }

  const removeKey = async () => {
    setSaving(true)
    setNotice('')
    setError('')
    try {
      const next = await withAccessToken((token) =>
        updateAdminRadioDjSettings(token, { clearGeminiApiKey: true }),
      )
      setSettings(next)
      setApiKeyInput('')
      setNotice('Gemini API key removed.')
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Could not remove the API key.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <form className="profile-card profile-form" onSubmit={(event) => void save(event)}>
      <div className="profile-card__head">
        <h2>Radio DJ</h2>
        <p>
          Add a Google AI Studio (Gemini) API key to enable the optional Radio DJ
          for listeners on this server. When daily credits run out, the DJ pauses
          silently without interrupting playback.
        </p>
      </div>

      <label className="checkbox-row playback-settings__toggle" htmlFor="admin-radio-dj-enabled">
        <input
          checked={enabled}
          id="admin-radio-dj-enabled"
          onChange={(event) => setEnabled(event.target.checked)}
          type="checkbox"
        />
        <span>Allow Radio DJ on this server</span>
      </label>

      <div className="profile-fields">
        <div className="profile-field">
          <label htmlFor="admin-radio-dj-key">
            Gemini API key {settings?.geminiConfigured ? '(configured)' : '(not set)'}
          </label>
          <input
            autoComplete="off"
            id="admin-radio-dj-key"
            onChange={(event) => setApiKeyInput(event.target.value)}
            placeholder={settings?.geminiConfigured ? 'Leave blank to keep existing key' : 'AIza...'}
            type="password"
            value={apiKeyInput}
          />
        </div>
        <div className="profile-field">
          <label htmlFor="admin-radio-dj-station">Station name</label>
          <input
            id="admin-radio-dj-station"
            maxLength={48}
            onChange={(event) => setStationName(event.target.value)}
            type="text"
            value={stationName}
          />
        </div>
        <div className="profile-field">
          <label htmlFor="admin-radio-dj-model">Gemini TTS model</label>
          <input
            id="admin-radio-dj-model"
            maxLength={80}
            onChange={(event) => setGeminiModel(event.target.value)}
            type="text"
            value={geminiModel}
          />
        </div>
      </div>

      {error && <p className="form-error" role="alert">{error}</p>}
      {notice && <p className="profile-notice" role="status">{notice}</p>}

      <div className="profile-form__footer">
        <button className="primary-button" disabled={saving} type="submit">
          {saving ? 'Saving…' : 'Save Radio DJ'}
        </button>
        {settings?.geminiConfigured && (
          <button
            className="dialog-secondary"
            disabled={saving}
            onClick={() => void removeKey()}
            type="button"
          >
            Remove API key
          </button>
        )}
      </div>
    </form>
  )
}
