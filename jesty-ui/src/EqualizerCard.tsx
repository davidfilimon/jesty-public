import type { CSSProperties } from 'react'
import { Select } from './Select'
import {
  EQ_BANDS,
  EQ_GAIN_LIMIT,
  EQ_PREAMP_MIN,
  bandFillPercent,
  equalizerPresetById,
  equalizerPresets,
  formatEqualizerGain,
  preampFillPercent,
  useEqualizerSettings,
  type EqualizerStoredPresetId,
} from './equalizerSettings'

const presetOptions = equalizerPresets.map((preset) => ({
  value: preset.id,
  label: preset.label,
}))

function sliderStyle(start: number, end: number): CSSProperties {
  return {
    '--eq-start': `${start}%`,
    '--eq-end': `${end}%`,
  } as CSSProperties
}

export function EqualizerCard() {
  const [settings, update] = useEqualizerSettings()
  const enabled = settings.enabled
  const options = settings.preset === 'custom'
    ? [...presetOptions, { value: 'custom', label: 'Custom' }]
    : presetOptions

  function selectPreset(value: string) {
    const preset = equalizerPresetById(value)
    if (!preset) return
    update({
      preset: preset.id,
      gains: [...preset.gains],
      preampDb: preset.preampDb,
    })
  }

  function changeBand(index: number, value: number) {
    const gains = [...settings.gains]
    gains[index] = value
    update({ gains, preset: 'custom' })
  }

  function changePreamp(value: number) {
    update({ preampDb: value, preset: 'custom' })
  }

  function changeEnabled(nextEnabled: boolean) {
    // A stored "custom" curve with no manual edits still makes sense after
    // re-enabling; leave the curve untouched and only flip the switch.
    update({ enabled: nextEnabled })
  }

  function reset() {
    const flat = equalizerPresetById('flat')!
    update({
      enabled: settings.enabled,
      preset: 'flat',
      gains: [...flat.gains],
      preampDb: flat.preampDb,
    })
  }

  const presetValue: EqualizerStoredPresetId = settings.preset
  const alreadyFlat = settings.preset === 'flat' && settings.preampDb === 0

  return (
    <section
      className="profile-card profile-form playback-settings equalizer-card"
      aria-labelledby="equalizer-settings-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="equalizer-settings-heading">Equalizer</h2>
        <p>
          Shape the tone of library songs in the desktop app. The curve is saved on
          this computer and applied to playback in real time. Internet radio plays
          directly and is not affected.
        </p>
      </div>

      <label className="checkbox-row playback-settings__toggle" htmlFor="equalizer-enabled">
        <input
          checked={enabled}
          id="equalizer-enabled"
          onChange={(event) => changeEnabled(event.target.checked)}
          type="checkbox"
        />
        <span>Enable equalizer</span>
      </label>

      <div className="equalizer-card__controls">
        <div className="equalizer-card__preset">
          <span className="equalizer-card__label">Preset</span>
          <Select
            ariaLabel="Equalizer preset"
            disabled={!enabled}
            onChange={selectPreset}
            options={options}
            value={presetValue}
          />
        </div>

        <div className="playback-settings__field equalizer-card__preamp">
          <div className="playback-settings__label-row">
            <label htmlFor="equalizer-preamp">Preamp</label>
            <span className="playback-settings__value">{formatEqualizerGain(settings.preampDb)}</span>
          </div>
          <input
            className="range-slider playback-settings__slider"
            disabled={!enabled}
            id="equalizer-preamp"
            max="0"
            min={EQ_PREAMP_MIN}
            onChange={(event) => changePreamp(Number(event.target.value))}
            step="0.5"
            style={{ '--fill': `${preampFillPercent(settings.preampDb)}%` } as CSSProperties}
            type="range"
            value={settings.preampDb}
          />
          <div className="equalizer-card__hint">
            Lower the preamp if boosted bands distort on loud tracks.
          </div>
        </div>

        <div className="equalizer-bands" role="group" aria-label="Equalizer bands">
          {EQ_BANDS.map((band) => {
            const gain = settings.gains[band.index] ?? 0
            const fill = bandFillPercent(gain)
            return (
              <div className={`equalizer-band${enabled ? '' : ' equalizer-band--disabled'}`} key={band.frequency}>
                <label htmlFor={`equalizer-band-${band.index}`}>
                  <span className="equalizer-band__name">{band.label}</span>
                  <span className="equalizer-band__frequency">{band.frequencyLabel}</span>
                </label>
                <input
                  aria-valuetext={formatEqualizerGain(gain)}
                  className="equalizer-band__slider"
                  disabled={!enabled}
                  id={`equalizer-band-${band.index}`}
                  max={EQ_GAIN_LIMIT}
                  min={-EQ_GAIN_LIMIT}
                  onChange={(event) => changeBand(band.index, Number(event.target.value))}
                  step="0.5"
                  style={sliderStyle(fill.start, fill.end)}
                  type="range"
                  value={gain}
                />
                <span className="equalizer-band__value">{formatEqualizerGain(gain)}</span>
              </div>
            )
          })}
        </div>

        <div className="equalizer-card__footer">
          <button
            className="dialog-secondary"
            disabled={!enabled || alreadyFlat}
            onClick={reset}
            type="button"
          >
            Reset to flat
          </button>
          <span className="equalizer-card__note">
            Adjusting a band switches the preset to Custom.
          </span>
        </div>
      </div>
    </section>
  )
}
