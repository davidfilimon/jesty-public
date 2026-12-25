import { useEffect, useState, type CSSProperties } from 'react'
import { getRadioDjStatus, type RadioDjStatus, type WithAccessToken } from './api'
import { usePlaybackSettings } from './playbackSettings'

interface RadioDjSettingsCardProps {
  withAccessToken: WithAccessToken
}

const MIN_EVERY_SONGS = 3
const MAX_EVERY_SONGS = 15

/**
 * Clean Radio DJ toggle + frequency slider. Off by default and disabled when
 * the server has no local voice engine connected.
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
  const sliderValue = MAX_EVERY_SONGS + MIN_EVERY_SONGS - settings.radioDjEverySongs
  const sliderFill = ((sliderValue - MIN_EVERY_SONGS) / (MAX_EVERY_SONGS - MIN_EVERY_SONGS)) * 100

  return (
    <section
      className="profile-card profile-form playback-settings radio-dj-settings"
      aria-labelledby="radio-dj-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="radio-dj-heading">Radio DJ</h2>
        <p>
          Optional radio host that drops in between tracks to talk about your music,
          eras, and upcoming songs.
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

      {loaded && !available && (
        <p className="radio-dj-settings__hint">
          Radio DJ is not enabled on this server.
        </p>
      )}
    </section>
  )
}
