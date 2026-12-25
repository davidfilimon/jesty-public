import { useEffect, useRef, useState, type CSSProperties } from 'react'
import {
  fetchRadioDjClipUrl,
  getRadioDjStatus,
  previewRadioDjVoice,
  type RadioDjStatus,
  type WithAccessToken,
} from './api'
import { usePlaybackSettings } from './playbackSettings'
import { playRadioDjClip, type ActiveDjPlayback } from './radioDj'

interface RadioDjSettingsCardProps {
  withAccessToken: WithAccessToken
}

const MIN_EVERY_SONGS = 1
const MAX_EVERY_SONGS = 15

/**
 * Clean Radio DJ toggle + frequency slider + voice preview. Off by default and
 * disabled when the server has no local voice engine connected.
 */
export function RadioDjSettingsCard({ withAccessToken }: RadioDjSettingsCardProps) {
  const [settings, update] = usePlaybackSettings()
  const [status, setStatus] = useState<RadioDjStatus | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [previewBusy, setPreviewBusy] = useState(false)
  const [previewPlaying, setPreviewPlaying] = useState(false)
  const [previewError, setPreviewError] = useState('')
  const previewPlaybackRef = useRef<ActiveDjPlayback | null>(null)
  const previewBlobUrlRef = useRef<string | null>(null)
  const previewSeqRef = useRef(0)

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

  useEffect(() => () => {
    previewSeqRef.current += 1
    const playback = previewPlaybackRef.current
    previewPlaybackRef.current = null
    playback?.stop()
    if (previewBlobUrlRef.current) {
      URL.revokeObjectURL(previewBlobUrlRef.current)
      previewBlobUrlRef.current = null
    }
  }, [])

  const available = Boolean(status?.enabled && status?.ttsConfigured)
  const sliderValue = MAX_EVERY_SONGS + MIN_EVERY_SONGS - settings.radioDjEverySongs
  const sliderFill = ((sliderValue - MIN_EVERY_SONGS) / (MAX_EVERY_SONGS - MIN_EVERY_SONGS)) * 100

  function stopPreview() {
    previewSeqRef.current += 1
    const playback = previewPlaybackRef.current
    previewPlaybackRef.current = null
    playback?.stop()
    if (previewBlobUrlRef.current) {
      URL.revokeObjectURL(previewBlobUrlRef.current)
      previewBlobUrlRef.current = null
    }
    setPreviewBusy(false)
    setPreviewPlaying(false)
  }

  async function handlePreview() {
    if (previewBusy) return
    if (previewPlaying) {
      stopPreview()
      return
    }

    const seq = ++previewSeqRef.current
    setPreviewError('')
    setPreviewBusy(true)
    try {
      const intro = await withAccessToken((token) =>
        previewRadioDjVoice(token, { localHour: new Date().getHours() }),
      )
      if (seq !== previewSeqRef.current) return
      if (!intro.hasAudio || !intro.audioUrl) {
        setPreviewError('No voice preview is available on this server.')
        setPreviewBusy(false)
        return
      }
      const blobUrl = await withAccessToken((token) =>
        fetchRadioDjClipUrl(token, intro.audioUrl!),
      )
      if (seq !== previewSeqRef.current) {
        if (blobUrl) URL.revokeObjectURL(blobUrl)
        return
      }
      if (!blobUrl) {
        setPreviewError('Could not load the voice preview.')
        setPreviewBusy(false)
        return
      }
      previewBlobUrlRef.current = blobUrl
      setPreviewBusy(false)
      setPreviewPlaying(true)
      let playback: ActiveDjPlayback | null = null
      playback = playRadioDjClip({
        blobUrl,
        volume: 0.9,
        onDone: () => {
          if (previewPlaybackRef.current !== playback) return
          previewPlaybackRef.current = null
          if (previewBlobUrlRef.current) {
            URL.revokeObjectURL(previewBlobUrlRef.current)
            previewBlobUrlRef.current = null
          }
          setPreviewPlaying(false)
        },
      })
      previewPlaybackRef.current = playback
    } catch {
      if (seq !== previewSeqRef.current) return
      setPreviewError('Could not generate a voice preview.')
      setPreviewBusy(false)
    }
  }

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

      {available && (
        <div className="radio-dj-settings__preview">
          <button
            className="text-button"
            type="button"
            disabled={previewBusy}
            onClick={() => void handlePreview()}
          >
            {previewBusy ? 'Loading voice…' : previewPlaying ? 'Stop preview' : 'Preview voice'}
          </button>
          {previewError && (
            <span className="radio-dj-settings__hint" role="alert">{previewError}</span>
          )}
        </div>
      )}

      {available && settings.radioDjEnabled && (
        <div className="playback-settings__field">
          <div className="playback-settings__label-row">
            <label htmlFor="radio-dj-frequency">Frequency</label>
            <span className="playback-settings__value">
              {settings.radioDjEverySongs <= 1
                ? 'After every song'
                : `Every ${settings.radioDjEverySongs} songs`}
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
            <span>Every song</span>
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
