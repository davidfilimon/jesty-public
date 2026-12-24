import {
  useId,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type FormEvent,
  type PointerEvent as ReactPointerEvent,
} from 'react'
import { Select } from './Select'
import {
  EQ_BANDS,
  EQ_GAIN_LIMIT,
  EQ_PREAMP_MIN,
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

const GRAPH_WIDTH = 600
const GRAPH_HEIGHT = 216
const GRAPH_PAD_X = 30
const GRAPH_PAD_Y = 22
const GRAPH_GRID_DB = [EQ_GAIN_LIMIT, EQ_GAIN_LIMIT / 2, 0, -EQ_GAIN_LIMIT / 2, -EQ_GAIN_LIMIT]

function bandX(index: number): number {
  const count = EQ_BANDS.length
  if (count <= 1) return GRAPH_WIDTH / 2
  return GRAPH_PAD_X + (index / (count - 1)) * (GRAPH_WIDTH - GRAPH_PAD_X * 2)
}

function gainToY(gain: number): number {
  const clamped = Math.max(-EQ_GAIN_LIMIT, Math.min(EQ_GAIN_LIMIT, gain))
  const ratio = (EQ_GAIN_LIMIT - clamped) / (EQ_GAIN_LIMIT * 2)
  return GRAPH_PAD_Y + ratio * (GRAPH_HEIGHT - GRAPH_PAD_Y * 2)
}

function yRatioToGain(ratio: number): number {
  const clamped = Math.max(0, Math.min(1, ratio))
  const raw = EQ_GAIN_LIMIT - clamped * EQ_GAIN_LIMIT * 2
  const snapped = Math.round(raw * 2) / 2
  return Math.max(-EQ_GAIN_LIMIT, Math.min(EQ_GAIN_LIMIT, Object.is(snapped, -0) ? 0 : snapped))
}

function buildSmoothCurvePath(points: ReadonlyArray<{ x: number; y: number }>): string {
  if (points.length === 0) return ''
  if (points.length === 1) return `M ${points[0].x} ${points[0].y}`
  const minY = GRAPH_PAD_Y
  const maxY = GRAPH_HEIGHT - GRAPH_PAD_Y
  const clampY = (value: number) => Math.max(minY, Math.min(maxY, value))
  const parts: string[] = [`M ${points[0].x.toFixed(2)} ${points[0].y.toFixed(2)}`]
  for (let i = 0; i < points.length - 1; i += 1) {
    const p0 = points[Math.max(0, i - 1)]
    const p1 = points[i]
    const p2 = points[i + 1]
    const p3 = points[Math.min(points.length - 1, i + 2)]
    const cp1x = p1.x + (p2.x - p0.x) / 6
    const cp1y = clampY(p1.y + (p2.y - p0.y) / 6)
    const cp2x = p2.x - (p3.x - p1.x) / 6
    const cp2y = clampY(p2.y - (p3.y - p1.y) / 6)
    parts.push(
      `C ${cp1x.toFixed(2)} ${cp1y.toFixed(2)}, ${cp2x.toFixed(2)} ${cp2y.toFixed(2)}, ${p2.x.toFixed(2)} ${p2.y.toFixed(2)}`,
    )
  }
  return parts.join(' ')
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
  const [draggingBand, setDraggingBand] = useState<number | null>(null)
  const [hoveredBand, setHoveredBand] = useState<number | null>(null)
  const [focusedBand, setFocusedBand] = useState<number | null>(null)
  const graphCanvasRef = useRef<HTMLDivElement | null>(null)
  const gradientId = useId()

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

  const graphPoints = useMemo(
    () =>
      EQ_BANDS.map((band) => {
        const gain = activeGains[band.index] ?? 0
        return {
          band,
          gain,
          x: bandX(band.index),
          y: gainToY(gain),
        }
      }),
    [activeGains],
  )
  const curvePath = useMemo(() => buildSmoothCurvePath(graphPoints), [graphPoints])
  const areaPath = useMemo(() => {
    if (graphPoints.length === 0) return ''
    const bottomY = GRAPH_HEIGHT - GRAPH_PAD_Y
    const first = graphPoints[0]
    const last = graphPoints[graphPoints.length - 1]
    return `${curvePath} L ${last.x.toFixed(2)} ${bottomY.toFixed(2)} L ${first.x.toFixed(2)} ${bottomY.toFixed(2)} Z`
  }, [curvePath, graphPoints])
  const zeroY = gainToY(0)
  const activeBandIndex = draggingBand ?? hoveredBand ?? focusedBand

  function bandFromClientX(clientX: number, rect: DOMRect): number {
    if (rect.width <= 0) return 0
    const padRatio = GRAPH_PAD_X / GRAPH_WIDTH
    const usableStart = rect.left + rect.width * padRatio
    const usableWidth = Math.max(1, rect.width * (1 - padRatio * 2))
    const ratio = Math.max(0, Math.min(1, (clientX - usableStart) / usableWidth))
    return Math.round(ratio * (EQ_BANDS.length - 1))
  }

  function gainFromClientY(clientY: number, rect: DOMRect): number {
    if (rect.height <= 0) return 0
    const padRatio = GRAPH_PAD_Y / GRAPH_HEIGHT
    const usableTop = rect.top + rect.height * padRatio
    const usableHeight = Math.max(1, rect.height * (1 - padRatio * 2))
    return yRatioToGain((clientY - usableTop) / usableHeight)
  }

  function onGraphPointerDown(event: ReactPointerEvent<HTMLDivElement>) {
    if (controlsDisabled || event.button !== 0) return
    const rect = graphCanvasRef.current?.getBoundingClientRect()
    if (!rect) return
    const index = bandFromClientX(event.clientX, rect)
    setDraggingBand(index)
    setHoveredBand(index)
    changeBand(index, gainFromClientY(event.clientY, rect))
    if (typeof event.currentTarget.setPointerCapture === 'function') {
      try {
        event.currentTarget.setPointerCapture(event.pointerId)
      } catch {
        // Synthetic pointer events in tests may not have an active pointer id.
      }
    }
  }

  function onGraphPointerMove(event: ReactPointerEvent<HTMLDivElement>) {
    const rect = graphCanvasRef.current?.getBoundingClientRect()
    if (!rect) return
    if (draggingBand !== null) {
      if (controlsDisabled) {
        setDraggingBand(null)
        return
      }
      changeBand(draggingBand, gainFromClientY(event.clientY, rect))
      return
    }
    if (!controlsDisabled) {
      setHoveredBand(bandFromClientX(event.clientX, rect))
    }
  }

  function endGraphDrag(event: ReactPointerEvent<HTMLDivElement>) {
    if (draggingBand === null) return
    setDraggingBand(null)
    if (typeof event.currentTarget.releasePointerCapture === 'function') {
      try {
        if (event.currentTarget.hasPointerCapture?.(event.pointerId)) {
          event.currentTarget.releasePointerCapture(event.pointerId)
        }
      } catch {
        // Ignore release errors when capture was not active.
      }
    }
  }

  function onGraphDoubleClick(event: React.MouseEvent<HTMLDivElement>) {
    if (controlsDisabled) return
    const rect = graphCanvasRef.current?.getBoundingClientRect()
    if (!rect) return
    const index = bandFromClientX(event.clientX, rect)
    changeBand(index, 0)
  }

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

        <div
          className={`equalizer-graph${controlsDisabled ? ' equalizer-graph--disabled' : ''}${draggingBand !== null ? ' equalizer-graph--dragging' : ''}`}
          role="group"
          aria-label="Equalizer bands"
        >
          <div className="equalizer-graph__stage">
            <div className="equalizer-graph__axis" aria-hidden="true">
              <span>+{EQ_GAIN_LIMIT} dB</span>
              <span>0 dB</span>
              <span>-{EQ_GAIN_LIMIT} dB</span>
            </div>

            <div
              className="equalizer-graph__canvas"
              data-testid="equalizer-graph-canvas"
              onDoubleClick={onGraphDoubleClick}
              onPointerCancel={endGraphDrag}
              onPointerDown={onGraphPointerDown}
              onPointerLeave={() => {
                if (draggingBand === null) setHoveredBand(null)
              }}
              onPointerMove={onGraphPointerMove}
              onPointerUp={endGraphDrag}
              ref={graphCanvasRef}
            >
              <svg
                aria-hidden="true"
                className="equalizer-graph__svg"
                preserveAspectRatio="none"
                viewBox={`0 0 ${GRAPH_WIDTH} ${GRAPH_HEIGHT}`}
              >
                <defs>
                  <linearGradient id={gradientId} x1="0" x2="0" y1="0" y2="1">
                    <stop offset="0%" stopColor="var(--accent)" stopOpacity="0.34" />
                    <stop offset="100%" stopColor="var(--accent)" stopOpacity="0.02" />
                  </linearGradient>
                </defs>

                {GRAPH_GRID_DB.map((db) => {
                  const y = gainToY(db)
                  const isZero = db === 0
                  return (
                    <line
                      className={isZero ? 'equalizer-graph__zero' : 'equalizer-graph__grid'}
                      key={db}
                      x1={GRAPH_PAD_X}
                      x2={GRAPH_WIDTH - GRAPH_PAD_X}
                      y1={y}
                      y2={y}
                    />
                  )
                })}

                {graphPoints.map(({ band, x, y }) => {
                  const isActive = activeBandIndex === band.index
                  return (
                    <g key={band.frequency}>
                      <line
                        className={`equalizer-graph__guide${isActive ? ' equalizer-graph__guide--active' : ''}`}
                        x1={x}
                        x2={x}
                        y1={GRAPH_PAD_Y}
                        y2={GRAPH_HEIGHT - GRAPH_PAD_Y}
                      />
                      <line
                        className="equalizer-graph__stem"
                        x1={x}
                        x2={x}
                        y1={zeroY}
                        y2={y}
                      />
                    </g>
                  )
                })}

                <path className="equalizer-graph__area" d={areaPath} fill={`url(#${gradientId})`} />
                <path className="equalizer-graph__curve" d={curvePath} />
              </svg>

              {graphPoints.map(({ band, gain, x, y }) => {
                const isActive = activeBandIndex === band.index
                const leftPct = (x / GRAPH_WIDTH) * 100
                const topPct = (y / GRAPH_HEIGHT) * 100
                return (
                  <div
                    className={`equalizer-graph__node${isActive ? ' equalizer-graph__node--active' : ''}`}
                    key={band.frequency}
                    style={{ left: `${leftPct}%`, top: `${topPct}%` }}
                  >
                    {isActive && !controlsDisabled && (
                      <span className="equalizer-graph__tooltip" aria-hidden="true">
                        {formatEqualizerGain(gain)}
                      </span>
                    )}
                    <span className="equalizer-graph__dot" aria-hidden="true" />
                  </div>
                )
              })}

              <div className="equalizer-graph__inputs">
                {EQ_BANDS.map((band) => {
                  const gain = activeGains[band.index] ?? 0
                  return (
                    <div className="equalizer-graph__input-slot" key={band.frequency}>
                      <label className="sr-only" htmlFor={`equalizer-band-${band.index}`}>
                        {band.label} ({band.frequencyLabel})
                      </label>
                      <input
                        aria-valuetext={formatEqualizerGain(gain)}
                        className="equalizer-graph__range"
                        disabled={controlsDisabled}
                        id={`equalizer-band-${band.index}`}
                        max={EQ_GAIN_LIMIT}
                        min={-EQ_GAIN_LIMIT}
                        onBlur={() => setFocusedBand((cur) => (cur === band.index ? null : cur))}
                        onChange={(event) => changeBand(band.index, Number(event.target.value))}
                        onFocus={() => setFocusedBand(band.index)}
                        step="0.5"
                        type="range"
                        value={gain}
                      />
                    </div>
                  )
                })}
              </div>
            </div>
          </div>

          <div className="equalizer-graph__labels">
            {graphPoints.map(({ band, gain }) => {
              const isActive = activeBandIndex === band.index
              return (
                <div
                  className={`equalizer-graph__col${isActive ? ' equalizer-graph__col--active' : ''}`}
                  key={band.frequency}
                >
                  <span className="equalizer-graph__freq">{band.frequencyLabel}</span>
                  <span className="equalizer-graph__val">{formatEqualizerGain(gain)}</span>
                </div>
              )
            })}
          </div>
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
              : 'Drag points up or down (double-click to flatten a band). Adjusting a band switches the preset to Custom.'}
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
