import type { CSSProperties } from 'react'
import { desktopShellAvailable } from './nativeMedia'
import { usePlaybackSettings } from './playbackSettings'

/**
 * Client-side playback preferences. They belong to this browser/device rather
 * than to the account, so they live in local storage and apply immediately.
 */
export function PlaybackSettingsCard() {
  const [settings, update] = usePlaybackSettings()
  const isDesktop = desktopShellAvailable()

  return (
    <section className="profile-card profile-form playback-settings" aria-labelledby="playback-settings-heading">
      <div className="playback-settings__intro">
        <h2 id="playback-settings-heading">Playback</h2>
        <p>
          Loudness normalisation uses the analysed loudness of each track so quiet
          and loud masters play at a similar level. Crossfade fades the end of one
          track into the start of the next.
        </p>
      </div>
      <label className="checkbox-row playback-settings__toggle" htmlFor="normalize-loudness">
        <input
          checked={settings.normalizeLoudness}
          id="normalize-loudness"
          onChange={(event) => update({ normalizeLoudness: event.target.checked })}
          type="checkbox"
        />
        <span>Normalise loudness (ReplayGain)</span>
      </label>
      <div className="playback-settings__field">
        <div className="playback-settings__label-row">
          <label htmlFor="crossfade-seconds">Crossfade</label>
          <span className="playback-settings__value">
            {settings.crossfadeSeconds === 0 ? 'Off' : `${settings.crossfadeSeconds} s`}
          </span>
        </div>
        <input
          className="range-slider playback-settings__slider"
          id="crossfade-seconds"
          max="12"
          min="0"
          onChange={(event) => update({ crossfadeSeconds: Number(event.target.value) })}
          step="1"
          style={{ '--fill': `${(settings.crossfadeSeconds / 12) * 100}%` } as CSSProperties}
          type="range"
          value={settings.crossfadeSeconds}
        />
        <div className="playback-settings__scale" aria-hidden="true">
          <span>Off</span>
          <span>12 s</span>
        </div>
      </div>
      {isDesktop && (
        <label className="checkbox-row playback-settings__toggle" htmlFor="discord-rich-presence">
          <input
            checked={settings.discordRichPresence}
            id="discord-rich-presence"
            onChange={(event) => update({ discordRichPresence: event.target.checked })}
            type="checkbox"
          />
          <span>Show what I'm listening to on Discord</span>
        </label>
      )}
    </section>
  )
}
