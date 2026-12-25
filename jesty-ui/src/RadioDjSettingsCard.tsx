import { useEffect, useState } from 'react'
import { getRadioDjStatus, type RadioDjStatus, type WithAccessToken } from './api'
import { usePlaybackSettings } from './playbackSettings'

interface RadioDjSettingsCardProps {
  withAccessToken: WithAccessToken
}

/**
 * Simple on/off toggle for the AI Radio DJ. Off by default and disabled when
 * the server has no voice API key configured.
 */
export function RadioDjSettingsCard({ withAccessToken }: RadioDjSettingsCardProps) {
  const [settings, update] = usePlaybackSettings()
  const [status, setStatus] = useState<RadioDjStatus | null>(null)
  const [loaded, setLoaded] = useState(false)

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

  return (
    <section
      className="profile-card profile-form playback-settings radio-dj-settings"
      aria-labelledby="radio-dj-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="radio-dj-heading">Radio DJ</h2>
        <p>
          Optional radio host that drops in every 10–12 songs to talk about your
          music, eras, and upcoming tracks.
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

      {loaded && !available && (
        <p className="radio-dj-settings__hint">
          Unavailable until a server admin configures a Radio DJ API key.
        </p>
      )}
    </section>
  )
}
