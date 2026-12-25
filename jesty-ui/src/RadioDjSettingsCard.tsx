import { useEffect, useState, type CSSProperties } from 'react'
import {
  getRadioDjStatus,
  updatePersonalRadioDjKey,
  type RadioDjStatus,
  type WithAccessToken,
} from './api'
import { usePlaybackSettings } from './playbackSettings'

interface RadioDjSettingsCardProps {
  withAccessToken: WithAccessToken
}

const MIN_EVERY_SONGS = 3
const MAX_EVERY_SONGS = 15

/**
 * Hybrid Radio DJ settings: works with a server-configured Gemini API key or
 * the listener's own personal key. Off by default and disabled until a key is
 * available; reveals the frequency slider only when turned on.
 */
export function RadioDjSettingsCard({ withAccessToken }: RadioDjSettingsCardProps) {
  const [settings, update] = usePlaybackSettings()
  const [status, setStatus] = useState<RadioDjStatus | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [keyInput, setKeyInput] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    let cancelled = false
    void withAccessToken((token) => getRadioDjStatus(token))
      .then((next) => {
        if (cancelled) return
        setStatus(next)
        setLoaded(true)
        if ((!next.enabled || !next.ttsConfigured) && settings.radioDjEnabled) {
          update({ radioDjEnabled: false })
        }
      })
      .catch(() => {
        if (!cancelled) {
          setStatus(null)
          setLoaded(true)
        }
      })
    return () => {
      cancelled = true
    }
  }, [settings.radioDjEnabled, update, withAccessToken])

  const available = Boolean(status?.enabled && status?.ttsConfigured)
  const serverAllowed = status ? status.enabled : true

  // Slider runs left (Rare: every 15 songs) -> right (Frequent: every 3 songs).
  const sliderValue = MAX_EVERY_SONGS + MIN_EVERY_SONGS - settings.radioDjEverySongs
  const sliderFill = ((sliderValue - MIN_EVERY_SONGS) / (MAX_EVERY_SONGS - MIN_EVERY_SONGS)) * 100

  async function savePersonalKey(nextKey: string | null) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const updated = await withAccessToken((token) => updatePersonalRadioDjKey(token, nextKey))
      setStatus(updated)
      setKeyInput('')
      if (!updated.ttsConfigured && settings.radioDjEnabled) {
        update({ radioDjEnabled: false })
      }
      setNotice(updated.personalKeyConfigured
        ? 'Personal Gemini API key saved.'
        : 'Personal Gemini API key removed.')
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Could not save that API key.')
    } finally {
      setBusy(false)
    }
  }

  const keySummary = status?.personalKeyConfigured
    ? 'Using your personal Gemini API key for a dedicated daily quota.'
    : status?.serverKeyConfigured
      ? 'Ready using the server key. Optionally add your own Gemini API key for a dedicated daily quota.'
      : 'Add your free Google AI Studio (Gemini) API key to enable Radio DJ.'

  return (
    <section
      className="profile-card profile-form playback-settings radio-dj-settings"
      aria-labelledby="radio-dj-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="radio-dj-heading">Radio DJ</h2>
        <p>
          Optional radio host that drops in between tracks to talk about your music,
          eras, and upcoming songs. If daily credits run out, it pauses silently.
        </p>
      </div>

      <label
        className={`checkbox-row playback-settings__toggle${loaded && !available ? ' radio-dj-settings__toggle--disabled' : ''}`}
        htmlFor="radio-dj-enabled"
      >
        <input
          checked={available && settings.radioDjEnabled}
          disabled={!available}
          id="radio-dj-enabled"
          onChange={(event) => update({ radioDjEnabled: event.target.checked })}
          type="checkbox"
        />
        <span>Enable Radio DJ</span>
      </label>

      {available && settings.radioDjEnabled && (
        <div className="playback-settings__field">
          <div className="playback-settings__label-row">
            <label htmlFor="radio-dj-frequency">Frequency</label>
            <span className="playback-settings__value">
              Every {settings.radioDjEverySongs} songs
            </span>
          </div>
          <input
            className="range-slider playback-settings__slider"
            id="radio-dj-frequency"
            max={MAX_EVERY_SONGS}
            min={MIN_EVERY_SONGS}
            onChange={(event) => {
              const nextEvery = MAX_EVERY_SONGS + MIN_EVERY_SONGS - Number(event.target.value)
              update({ radioDjEverySongs: nextEvery })
            }}
            step="1"
            style={{ '--fill': `${sliderFill}%` } as CSSProperties}
            type="range"
            value={sliderValue}
          />
          <div className="playback-settings__scale" aria-hidden="true">
            <span>Rare ({MAX_EVERY_SONGS} songs)</span>
            <span>Frequent ({MIN_EVERY_SONGS} songs)</span>
          </div>
        </div>
      )}

      {loaded && serverAllowed && (
        <div className="playback-settings__field radio-dj-settings__key">
          <label htmlFor="radio-dj-personal-key">
            Personal Gemini API key{' '}
            <span className="playback-settings__value">
              {status?.personalKeyConfigured ? '(saved)' : '(optional)'}
            </span>
          </label>
          <p className="radio-dj-settings__hint">{keySummary}</p>
          <input
            autoComplete="off"
            id="radio-dj-personal-key"
            maxLength={256}
            onChange={(event) => setKeyInput(event.target.value)}
            placeholder={status?.personalKeyConfigured ? 'Saved — paste a new key to replace' : 'AIza…'}
            type="password"
            value={keyInput}
          />
          {error && <p className="form-error" role="alert">{error}</p>}
          {notice && <p className="profile-notice" role="status">{notice}</p>}
          <div className="profile-form__actions">
            <button
              className="primary-button"
              disabled={busy || keyInput.trim().length === 0}
              onClick={() => void savePersonalKey(keyInput.trim())}
              type="button"
            >
              {busy ? 'Saving…' : status?.personalKeyConfigured ? 'Update key' : 'Save key'}
            </button>
            {status?.personalKeyConfigured && (
              <button
                className="text-button"
                disabled={busy}
                onClick={() => void savePersonalKey(null)}
                type="button"
              >
                Remove key
              </button>
            )}
          </div>
        </div>
      )}

      {loaded && !serverAllowed && (
        <p className="radio-dj-settings__hint">
          Radio DJ is currently turned off in the server panel.
        </p>
      )}
    </section>
  )
}
