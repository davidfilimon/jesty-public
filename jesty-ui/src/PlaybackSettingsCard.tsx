import { usePlaybackSettings } from './playbackSettings'

/**
 * Client-side playback preferences. They belong to this browser/device rather
 * than to the account, so they live in local storage and apply immediately.
 */
export function PlaybackSettingsCard() {
  const [settings, update] = usePlaybackSettings()

  return (
    <section className="profile-card profile-form" aria-labelledby="playback-settings-heading">
      <div>
        <h2 id="playback-settings-heading">Playback</h2>
        <p>
          Loudness normalisation uses the analysed loudness of each track so quiet
          and loud masters play at a similar level. Crossfade fades the end of one
          track into the start of the next.
        </p>
      </div>
      <label className="checkbox-row" htmlFor="normalize-loudness">
        <input
          checked={settings.normalizeLoudness}
          id="normalize-loudness"
          onChange={(event) => update({ normalizeLoudness: event.target.checked })}
          type="checkbox"
        />
        <span>Normalise loudness (ReplayGain)</span>
      </label>
      <label htmlFor="crossfade-seconds">
        Crossfade: {settings.crossfadeSeconds === 0
          ? 'Off'
          : `${settings.crossfadeSeconds} s`}
      </label>
      <input
        id="crossfade-seconds"
        max="12"
        min="0"
        onChange={(event) => update({ crossfadeSeconds: Number(event.target.value) })}
        step="1"
        type="range"
        value={settings.crossfadeSeconds}
      />
    </section>
  )
}
