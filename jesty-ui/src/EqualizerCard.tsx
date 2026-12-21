import { useMemo, useState, type CSSProperties, type FormEvent } from 'react'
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
  type EqualizerStoredPresetId,
} from './equalizerSettings'
import { filterHeadphoneProfiles } from './headphoneCorrection'
import { useEqualizerProfile } from './deviceEqualizer'
import {
  customPresetIdFromValue,
  customPresetValue,
  isBuiltInPresetName,
  useCustomEqualizerPresets,
} from './customEqualizerPresets'
import {
  headphoneProfiles,
  type HeadphoneProfile,
  type HeadphoneType,
} from './headphoneProfiles'

const presetOptions = equalizerPresets.map((preset) => ({
  value: preset.id,
  label: preset.label,
}))

const headphoneResultLimit = 60
const headphoneTypeLabels: Record<HeadphoneType, string> = {
  'over-ear': 'Over-ear',
  'in-ear': 'In-ear',
  earbud: 'Earbud',
}

function sliderStyle(start: number, end: number): CSSProperties {
  return {
    '--eq-start': `${start}%`,
    '--eq-end': `${end}%`,
  } as CSSProperties
}

export function EqualizerCard() {
  const {
    equalizer: settings,
    updateEqualizer: update,
    headphone: headphoneSettings,
    updateHeadphone,
    profile: headphoneProfile,
    detectedDevice,
    detectedProfile,
    detectedCandidates,
  } = useEqualizerProfile()
  const [customPresets, { savePreset, deletePreset }] = useCustomEqualizerPresets()
  const [headphoneQuery, setHeadphoneQuery] = useState('')
  const [presetFormOpen, setPresetFormOpen] = useState(false)
  const [presetName, setPresetName] = useState('')
  const [presetError, setPresetError] = useState('')

  const headphoneActive = headphoneSettings.enabled && headphoneProfile !== null
  const enabled = settings.enabled || headphoneActive
  const controlsDisabled = !enabled || headphoneActive
  const activeGains = headphoneActive ? headphoneProfile.gains : settings.gains
  const activePreamp = headphoneActive ? headphoneProfile.preampDb : settings.preampDb
  const canToggleHeadphone = headphoneProfile !== null || headphoneSettings.enabled
  const headphoneMatches = useMemo(
    () => filterHeadphoneProfiles(headphoneQuery),
    [headphoneQuery],
  )
  const visibleHeadphones = headphoneMatches.slice(0, headphoneResultLimit)

  const selectedCustomPreset = customPresets.find(
    (preset) => customPresetValue(preset.id) === settings.preset,
  ) ?? null
  const staleCustomPreset = customPresetIdFromValue(settings.preset) !== null
    && selectedCustomPreset === null
  const graphicPresetValue: EqualizerStoredPresetId = staleCustomPreset
    ? 'custom'
    : settings.preset
  const customOptions = customPresets.map((preset) => ({
    value: customPresetValue(preset.id),
    label: preset.name,
  }))
  const options = headphoneActive && headphoneProfile
    ? [{ value: 'headphone', label: `Headphone: ${headphoneProfile.name}` }]
    : [
        ...presetOptions,
        ...customOptions,
        ...(graphicPresetValue === 'custom' ? [{ value: 'custom', label: 'Custom' }] : []),
      ]
  const presetValue: EqualizerStoredPresetId | 'headphone' = headphoneActive
    ? 'headphone'
    : graphicPresetValue

  function selectPreset(value: string) {
    if (headphoneActive) return
    const customId = customPresetIdFromValue(value)
    if (customId !== null) {
      const preset = customPresets.find((item) => item.id === customId)
      if (!preset) return
      update({
        preset: customPresetValue(preset.id),
        gains: [...preset.gains],
        preampDb: preset.preampDb,
      })
      return
    }
    const preset = equalizerPresetById(value)
    if (!preset) return
    update({
      preset: preset.id,
      gains: [...preset.gains],
      preampDb: preset.preampDb,
    })
  }

  function openPresetForm() {
    if (headphoneActive) return
    setPresetName(selectedCustomPreset?.name ?? '')
    setPresetError('')
    setPresetFormOpen(true)
  }

  function submitPresetForm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const name = presetName.trim()
    if (!name) {
      setPresetError('Give the preset a name.')
      return
    }
    if (isBuiltInPresetName(name)) {
      setPresetError('That name is used by a built-in preset.')
      return
    }
    const id = savePreset(name, settings.gains, settings.preampDb)
    if (!id) {
      setPresetError('Could not save this preset.')
      return
    }
    update({ preset: customPresetValue(id) })
    setPresetFormOpen(false)
    setPresetName('')
    setPresetError('')
  }

  function removeSelectedCustomPreset() {
    if (!selectedCustomPreset) return
    deletePreset(selectedCustomPreset.id)
    update({ preset: 'custom' })
  }

  function changeBand(index: number, value: number) {
    if (controlsDisabled) return
    const gains = [...settings.gains]
    gains[index] = value
    update({ gains, preset: 'custom' })
  }

  function changePreamp(value: number) {
    if (controlsDisabled) return
    update({ preampDb: value, preset: 'custom' })
  }

  function changeEnabled(nextEnabled: boolean) {
    if (headphoneActive) return
    update({ enabled: nextEnabled })
  }

  function changeHeadphoneEnabled(nextEnabled: boolean) {
    if (nextEnabled && !headphoneProfile) return
    updateHeadphone({ enabled: nextEnabled })
    if (nextEnabled) update({ enabled: true })
  }

  function chooseHeadphone(profile: HeadphoneProfile) {
    updateHeadphone({ profileId: profile.id, profileSource: 'manual' })
  }

  function applyDetectedHeadphone(profile: HeadphoneProfile) {
    updateHeadphone({ profileId: profile.id, profileSource: 'auto' })
  }

  function reset() {
    if (controlsDisabled) return
    const flat = equalizerPresetById('flat')!
    update({
      enabled: settings.enabled,
      preset: 'flat',
      gains: [...flat.gains],
      preampDb: flat.preampDb,
    })
  }

  const alreadyFlat = !headphoneActive && settings.preset === 'flat' && settings.preampDb === 0

  return (
    <section
      className="profile-card profile-form playback-settings equalizer-card"
      aria-labelledby="equalizer-settings-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="equalizer-settings-heading">Equalizer</h2>
        <p>
          Shape the tone of library songs in the desktop app. Each output device
          keeps its own curve and headphone profile on this computer. Internet
          radio plays directly and is not affected.
        </p>
      </div>

      <label className="checkbox-row playback-settings__toggle" htmlFor="equalizer-enabled">
        <input
          checked={enabled}
          disabled={headphoneActive}
          id="equalizer-enabled"
          onChange={(event) => changeEnabled(event.target.checked)}
          type="checkbox"
        />
        <span>Enable equalizer</span>
      </label>

      {headphoneActive && headphoneProfile && (
        <p className="equalizer-card__override" role="status">
          Headphone correction is active — showing the measured curve for{' '}
          <strong>{headphoneProfile.name}</strong>. Turn it off to use the graphic
          equalizer.
        </p>
      )}

      <div className="headphone-correction">
        <div className="equalizer-card__section-head">
          <h3>Headphone correction</h3>
          <p>
            Use a measured correction curve for your headphones instead of the
            graphic equalizer. Profiles come from AutoEq (oratory1990 and Rtings
            measurements).
          </p>
        </div>

        <label
          className="checkbox-row playback-settings__toggle"
          htmlFor="headphone-correction-enabled"
        >
          <input
            checked={headphoneSettings.enabled}
            disabled={!canToggleHeadphone}
            id="headphone-correction-enabled"
            onChange={(event) => changeHeadphoneEnabled(event.target.checked)}
            type="checkbox"
          />
          <span>Use headphone correction</span>
        </label>

        {!canToggleHeadphone && (
          <p className="equalizer-card__hint">
            {detectedDevice && !detectedProfile
              ? 'The current output name did not uniquely match a profile. Choose your headphones below, then flip this switch to compare.'
              : 'Choose your headphones below, or connect them so they can be detected automatically, then flip this switch to compare.'}
          </p>
        )}

        <div className="headphone-correction__detected">
          <span className="headphone-correction__output">
            Current output:{' '}
            {detectedDevice ? <strong>{detectedDevice}</strong> : <span>not detected</span>}
          </span>
          {detectedProfile && detectedProfile.id !== headphoneSettings.profileId && (
            <button
              className="text-button"
              type="button"
              onClick={() => applyDetectedHeadphone(detectedProfile)}
            >
              Use {detectedProfile.name}
            </button>
          )}
        </div>

        {detectedCandidates.length > 0 && (
          <div className="headphone-correction__suggestions">
            <span>Possible matches for this output:</span>
            <div className="headphone-correction__suggestion-list">
              {detectedCandidates.slice(0, 8).map((profile) => (
                <button
                  className="headphone-correction__suggestion"
                  key={profile.id}
                  onClick={() => chooseHeadphone(profile)}
                  type="button"
                >
                  {profile.name}
                </button>
              ))}
            </div>
          </div>
        )}

        <div className="headphone-picker">
          <label htmlFor="headphone-search">Search headphones</label>
          <input
            autoComplete="off"
            className="headphone-picker__search"
            id="headphone-search"
            onChange={(event) => setHeadphoneQuery(event.target.value)}
            placeholder={`Search ${headphoneProfiles.length} models…`}
            type="search"
            value={headphoneQuery}
          />
          {headphoneProfile && (
            <div className="headphone-picker__selected">
              <span>
                Selected: <strong>{headphoneProfile.name}</strong>
              </span>
              <span className="headphone-picker__type">
                {headphoneTypeLabels[headphoneProfile.type]}
              </span>
            </div>
          )}
          <div className="headphone-picker__list" role="list" aria-label="Headphone models">
            {visibleHeadphones.map((profile) => {
              const selected = profile.id === headphoneSettings.profileId
              return (
                <button
                  aria-pressed={selected}
                  className={`headphone-picker__option${selected ? ' headphone-picker__option--selected' : ''}`}
                  key={profile.id}
                  onClick={() => chooseHeadphone(profile)}
                  type="button"
                >
                  <span>{profile.name}</span>
                  <span className="headphone-picker__type">
                    {headphoneTypeLabels[profile.type]}
                  </span>
                </button>
              )
            })}
          </div>
          <div className="headphone-picker__count">
            {headphoneMatches.length === 0
              ? 'No headphones match that search.'
              : headphoneMatches.length > visibleHeadphones.length
                ? `Showing ${visibleHeadphones.length} of ${headphoneMatches.length} — keep typing to narrow the list.`
                : `${headphoneMatches.length} model${headphoneMatches.length === 1 ? '' : 's'}`}
          </div>
        </div>
      </div>

      <div className="equalizer-card__controls">
        <div className="equalizer-card__preset">
          <span className="equalizer-card__label">Preset</span>
          <Select
            ariaLabel="Equalizer preset"
            disabled={controlsDisabled}
            onChange={selectPreset}
            options={options}
            value={presetValue}
          />
          {selectedCustomPreset && !headphoneActive && (
            <button
              className="text-button"
              type="button"
              onClick={removeSelectedCustomPreset}
            >
              Delete preset
            </button>
          )}
        </div>

        <div className="playback-settings__field equalizer-card__preamp">
          <div className="playback-settings__label-row">
            <label htmlFor="equalizer-preamp">Preamp</label>
            <span className="playback-settings__value">{formatEqualizerGain(activePreamp)}</span>
          </div>
          <input
            className="range-slider playback-settings__slider"
            disabled={controlsDisabled}
            id="equalizer-preamp"
            max="0"
            min={EQ_PREAMP_MIN}
            onChange={(event) => changePreamp(Number(event.target.value))}
            step="0.5"
            style={{ '--fill': `${preampFillPercent(activePreamp)}%` } as CSSProperties}
            type="range"
            value={Math.max(EQ_PREAMP_MIN, activePreamp)}
          />
          <div className="equalizer-card__hint">
            Lower the preamp if boosted bands distort on loud tracks.
          </div>
        </div>

        <div className="equalizer-bands" role="group" aria-label="Equalizer bands">
          {EQ_BANDS.map((band) => {
            const gain = activeGains[band.index] ?? 0
            const fill = bandFillPercent(gain)
            return (
              <div
                className={`equalizer-band${controlsDisabled ? ' equalizer-band--disabled' : ''}`}
                key={band.frequency}
              >
                <label htmlFor={`equalizer-band-${band.index}`}>
                  <span className="equalizer-band__name">{band.label}</span>
                  <span className="equalizer-band__frequency">{band.frequencyLabel}</span>
                </label>
                <input
                  aria-valuetext={formatEqualizerGain(gain)}
                  className="equalizer-band__slider"
                  disabled={controlsDisabled}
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
            disabled={controlsDisabled || alreadyFlat}
            onClick={reset}
            type="button"
          >
            Reset to flat
          </button>
          {!headphoneActive && (
            <button
              className="dialog-secondary"
              onClick={openPresetForm}
              type="button"
            >
              {selectedCustomPreset ? 'Save preset' : 'Save as preset'}
            </button>
          )}
          <span className="equalizer-card__note">
            {headphoneActive
              ? 'Headphone correction replaces the graphic curve while it is enabled.'
              : 'Adjusting a band switches the preset to Custom.'}
          </span>
        </div>

        {presetFormOpen && !headphoneActive && (
          <form className="equalizer-card__preset-form" onSubmit={submitPresetForm}>
            <label htmlFor="equalizer-preset-name">Preset name</label>
            <input
              id="equalizer-preset-name"
              maxLength={40}
              onChange={(event) => {
                setPresetName(event.target.value)
                setPresetError('')
              }}
              placeholder="Preset name"
              type="text"
              value={presetName}
            />
            <button
              className="dialog-secondary"
              disabled={!presetName.trim()}
              type="submit"
            >
              Save
            </button>
            <button
              className="dialog-secondary"
              onClick={() => {
                setPresetFormOpen(false)
                setPresetError('')
              }}
              type="button"
            >
              Cancel
            </button>
            {presetError && (
              <p className="form-error" role="alert">{presetError}</p>
            )}
          </form>
        )}
      </div>
    </section>
  )
}
