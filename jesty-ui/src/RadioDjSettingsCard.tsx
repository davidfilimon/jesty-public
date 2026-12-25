import { useEffect, useRef, useState, type CSSProperties } from 'react'
import {
  fetchRadioDjClipUrl,
  getRadioDjStatus,
  previewRadioDjVoice,
  type RadioDjStatus,
  type WithAccessToken,
} from './api'
import { usePlaybackSettings, type RadioDjVoiceId } from './playbackSettings'
import {
  DEFAULT_RADIO_DJ_VOICES,
  describeDjFrequency,
  everySongsToFrequencyLevel,
  frequencyLevelToEverySongs,
  playRadioDjClip,
  type ActiveDjPlayback,
} from './radioDj'

interface RadioDjSettingsCardProps {
  withAccessToken: WithAccessToken
}

/**
 * Optional AI Radio DJ preferences. Everything stays hidden behind the master
 * toggle until the listener opts in.
 */
export function RadioDjSettingsCard({ withAccessToken }: RadioDjSettingsCardProps) {
  const [settings, update] = usePlaybackSettings()
  const [status, setStatus] = useState<RadioDjStatus | null>(null)
  const [previewing, setPreviewing] = useState(false)
  const [previewLine, setPreviewLine] = useState('')
  const [previewError, setPreviewError] = useState('')
  const activePreviewRef = useRef<ActiveDjPlayback | null>(null)
  const previewBlobUrlRef = useRef<string | null>(null)

  const stopPreview = () => {
    activePreviewRef.current?.stop()
    activePreviewRef.current = null
    if (previewBlobUrlRef.current) {
      URL.revokeObjectURL(previewBlobUrlRef.current)
      previewBlobUrlRef.current = null
    }
    setPreviewing(false)
  }

  useEffect(() => () => stopPreview(), [])

  useEffect(() => {
    if (!settings.radioDjEnabled) {
      stopPreview()
      return
    }
    let cancelled = false
    void withAccessToken((token) => getRadioDjStatus(token))
      .then((next) => {
        if (!cancelled) setStatus(next)
      })
      .catch(() => {
        // Older servers or transient errors: keep defaults cleanly.
      })
    return () => {
      cancelled = true
    }
  }, [settings.radioDjEnabled, withAccessToken])

  const voices = status?.voices?.length ? status.voices : DEFAULT_RADIO_DJ_VOICES
  const frequencyLevel = everySongsToFrequencyLevel(settings.radioDjEverySongs)

  const runPreview = async () => {
    if (previewing) {
      stopPreview()
      return
    }
    setPreviewError('')
    setPreviewing(true)
    try {
      const response = await withAccessToken((token) =>
        previewRadioDjVoice(token, {
          voice: settings.radioDjVoice,
          localHour: new Date().getHours(),
        }),
      )
      setPreviewLine(response.script)
      let blobUrl: string | null = null
      if (response.hasAudio && response.audioUrl) {
        blobUrl = await withAccessToken((token) => fetchRadioDjClipUrl(token, response.audioUrl!))
        previewBlobUrlRef.current = blobUrl
      } else if (status?.ttsConfigured) {
        setPreviewError('Kokoro voice engine did not return audio yet — playing browser fallback.')
      }
      activePreviewRef.current = playRadioDjClip({
        blobUrl,
        script: response.script,
        voice: settings.radioDjVoice,
        volume: 0.9,
        onDone: () => {
          activePreviewRef.current = null
          if (previewBlobUrlRef.current) {
            URL.revokeObjectURL(previewBlobUrlRef.current)
            previewBlobUrlRef.current = null
          }
          setPreviewing(false)
        },
      })
    } catch {
      setPreviewError('Could not generate a DJ preview right now.')
      setPreviewing(false)
    }
  }

  const engineLabel = status
    ? status.ttsConfigured && status.llmConfigured
      ? 'Studio voice (Kokoro) + Local AI'
      : status.ttsConfigured
        ? 'Studio voice (Kokoro) + Smart scripts'
        : status.llmConfigured
          ? 'Browser voice preview + Local AI (connect Kokoro for studio voice)'
          : 'Browser voice preview (connect Kokoro on server for studio voice)'
    : null

  return (
    <section
      className="profile-card profile-form playback-settings radio-dj-settings"
      aria-labelledby="radio-dj-heading"
    >
      <div className="playback-settings__intro">
        <div className="radio-dj-settings__head">
          <h2 id="radio-dj-heading">Radio DJ</h2>
          {settings.radioDjEnabled && engineLabel && (
            <span className="radio-dj-settings__badge">{engineLabel}</span>
          )}
        </div>
        <p>
          Optional radio host that talks briefly over the start of upcoming
          tracks using your library, eras, and listening history.
        </p>
      </div>

      <label className="checkbox-row playback-settings__toggle" htmlFor="radio-dj-enabled">
        <input
          checked={settings.radioDjEnabled}
          id="radio-dj-enabled"
          onChange={(event) => update({ radioDjEnabled: event.target.checked })}
          type="checkbox"
        />
        <span>Enable AI Radio DJ</span>
      </label>

      {settings.radioDjEnabled && (
        <div className="radio-dj-settings__controls">
          <div className="playback-settings__field">
            <div className="playback-settings__label-row">
              <span>DJ Voice</span>
              <span className="playback-settings__value">
                {voices.find((voice) => voice.id === settings.radioDjVoice)?.stationTag ?? 'Pop FM'}
              </span>
            </div>
            <div className="radio-dj-voices" role="group" aria-label="Radio DJ voice">
              {voices.map((voice) => {
                const selected = settings.radioDjVoice === voice.id
                return (
                  <button
                    key={voice.id}
                    type="button"
                    className={`radio-dj-voice${selected ? ' radio-dj-voice--active' : ''}`}
                    aria-pressed={selected}
                    onClick={() => {
                      stopPreview()
                      setPreviewLine('')
                      update({ radioDjVoice: voice.id as RadioDjVoiceId })
                    }}
                  >
                    <span className="radio-dj-voice__title">{voice.label}</span>
                    <span className="radio-dj-voice__desc">{voice.description}</span>
                  </button>
                )
              })}
            </div>
          </div>

          <div className="playback-settings__field">
            <div className="playback-settings__label-row">
              <label htmlFor="radio-dj-frequency">Frequency</label>
              <span className="playback-settings__value">
                {describeDjFrequency(settings.radioDjEverySongs)}
              </span>
            </div>
            <input
              className="range-slider playback-settings__slider"
              id="radio-dj-frequency"
              min="1"
              max="6"
              step="1"
              type="range"
              value={frequencyLevel}
              style={{ '--fill': `${((frequencyLevel - 1) / 5) * 100}%` } as CSSProperties}
              onChange={(event) => {
                const everySongs = frequencyLevelToEverySongs(Number(event.target.value))
                update({ radioDjEverySongs: everySongs })
              }}
            />
            <div className="playback-settings__scale" aria-hidden="true">
              <span>Rare (6 songs)</span>
              <span>Frequent (every song)</span>
            </div>
          </div>

          <div className="radio-dj-settings__preview">
            <button
              className="dialog-secondary"
              type="button"
              onClick={() => void runPreview()}
            >
              {previewing ? 'Stop preview' : 'Preview voice'}
            </button>
            {previewLine && (
              <p className="radio-dj-settings__quote" role="status">
                “{previewLine}”
              </p>
            )}
            {previewError && (
              <p className="form-error" role="alert">{previewError}</p>
            )}
          </div>
        </div>
      )}
    </section>
  )
}
