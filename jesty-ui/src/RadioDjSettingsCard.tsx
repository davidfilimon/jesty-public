import { useEffect, useRef, useState, type CSSProperties, type FormEvent } from 'react'
import {
  deleteRadioDjVoice,
  fetchRadioDjClipUrl,
  getRadioDjStatus,
  getRadioDjVoice,
  previewRadioDjVoice,
  setRadioDjVoicePreference,
  uploadRadioDjVoice,
  type RadioDjStatus,
  type RadioDjUserVoiceStatus,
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
  const [statusBusy, setStatusBusy] = useState(false)
  const [previewBusy, setPreviewBusy] = useState(false)
  const [previewPlaying, setPreviewPlaying] = useState(false)
  const [previewError, setPreviewError] = useState('')
  const [voiceStatus, setVoiceStatus] = useState<RadioDjUserVoiceStatus | null>(null)
  const [voiceBusy, setVoiceBusy] = useState(false)
  const [voiceFile, setVoiceFile] = useState<File | null>(null)
  const [voiceRefText, setVoiceRefText] = useState('')
  const [voiceError, setVoiceError] = useState('')
  const [voiceNotice, setVoiceNotice] = useState('')
  const voiceFileRef = useRef<HTMLInputElement>(null)
  const previewPlaybackRef = useRef<ActiveDjPlayback | null>(null)
  const previewBlobUrlRef = useRef<string | null>(null)
  const previewSeqRef = useRef(0)

  const refreshStatus = async () => {
    setStatusBusy(true)
    try {
      const next = await withAccessToken((token) => getRadioDjStatus(token))
      setStatus(next)
      if ((!next.enabled || !next.ttsConfigured) && settings.radioDjEnabled) {
        update({ radioDjEnabled: false })
      }
    } catch {
      setStatus(null)
    } finally {
      setLoaded(true)
      setStatusBusy(false)
    }
  }

  useEffect(() => {
    let cancelled = false
    setStatusBusy(true)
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
      .finally(() => {
        if (!cancelled) setStatusBusy(false)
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

  const available = Boolean(status?.enabled && (status.ready ?? status.ttsConfigured))
  const useCustomVoice = Boolean(voiceStatus?.hasCustomVoice && voiceStatus.useCustomVoice)
  const sliderValue = MAX_EVERY_SONGS + MIN_EVERY_SONGS - settings.radioDjEverySongs

  useEffect(() => {
    if (!available) return
    let cancelled = false
    void withAccessToken((token) => getRadioDjVoice(token))
      .then((next) => {
        if (!cancelled) setVoiceStatus(next)
      })
      .catch(() => {
        if (!cancelled) setVoiceStatus(null)
      })
    return () => {
      cancelled = true
    }
  }, [available, withAccessToken])

  function errorMessage(cause: unknown, fallback: string) {
    return cause instanceof Error ? cause.message : fallback
  }

  async function chooseVoice(useCustom: boolean) {
    if (voiceBusy) return
    if (useCustom && !voiceStatus?.hasCustomVoice) return
    setVoiceBusy(true)
    setVoiceError('')
    setVoiceNotice('')
    try {
      const next = await withAccessToken((token) => setRadioDjVoicePreference(token, useCustom))
      setVoiceStatus(next)
      setVoiceNotice(useCustom ? 'Using your custom voice.' : 'Using the server default voice.')
    } catch (cause) {
      setVoiceError(errorMessage(cause, 'Could not change the Radio DJ voice.'))
    } finally {
      setVoiceBusy(false)
    }
  }

  async function saveVoice(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (voiceBusy || !voiceFile || voiceRefText.trim().length < 3) return
    setVoiceBusy(true)
    setVoiceError('')
    setVoiceNotice('')
    try {
      const next = await withAccessToken((token) =>
        uploadRadioDjVoice(token, voiceFile, voiceRefText.trim()))
      setVoiceStatus(next)
      setVoiceFile(null)
      setVoiceRefText('')
      if (voiceFileRef.current) voiceFileRef.current.value = ''
      setVoiceNotice('Custom voice saved and selected.')
    } catch (cause) {
      setVoiceError(errorMessage(cause, 'Could not save the custom voice.'))
    } finally {
      setVoiceBusy(false)
    }
  }

  async function removeVoice() {
    if (voiceBusy) return
    setVoiceBusy(true)
    setVoiceError('')
    setVoiceNotice('')
    try {
      const next = await withAccessToken((token) => deleteRadioDjVoice(token))
      setVoiceStatus(next)
      setVoiceNotice('Custom voice removed. Using the server default voice.')
    } catch (cause) {
      setVoiceError(errorMessage(cause, 'Could not remove the custom voice.'))
    } finally {
      setVoiceBusy(false)
    }
  }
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
          onChange={(event) => {
            if (!event.target.checked) stopPreview()
            update({ radioDjEnabled: event.target.checked })
          }}
          type="checkbox"
        />
        <span>Enable Radio DJ</span>
      </label>

      {available && settings.radioDjEnabled && (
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
        <div className="playback-settings__field radio-dj-voice">
          <div className="playback-settings__label-row">
            <span className="playback-settings__label">Voice</span>
            <span className="playback-settings__value">
              {useCustomVoice ? 'My custom voice' : 'Server default'}
            </span>
          </div>
          <div className="radio-dj-voice__choices" role="radiogroup" aria-label="Radio DJ voice">
            <label
              className={`radio-dj-voice__choice${!useCustomVoice ? ' radio-dj-voice__choice--active' : ''}${voiceBusy ? ' radio-dj-voice__choice--disabled' : ''}`}
            >
              <input
                checked={!useCustomVoice}
                disabled={voiceBusy}
                name="radio-dj-voice-source"
                onChange={() => void chooseVoice(false)}
                type="radio"
              />
              <span>Server default</span>
            </label>
            <label
              className={`radio-dj-voice__choice${useCustomVoice ? ' radio-dj-voice__choice--active' : ''}${voiceBusy || !voiceStatus?.hasCustomVoice ? ' radio-dj-voice__choice--disabled' : ''}`}
            >
              <input
                checked={useCustomVoice}
                disabled={voiceBusy || !voiceStatus?.hasCustomVoice}
                name="radio-dj-voice-source"
                onChange={() => void chooseVoice(true)}
                type="radio"
              />
              <span>My custom voice</span>
            </label>
          </div>
          {voiceStatus?.hasCustomVoice && (
            <div className="radio-dj-voice__saved">
              <p className="radio-dj-settings__hint">
                Custom voice saved
                {typeof voiceStatus.durationSeconds === 'number'
                  ? ` (${Math.round(voiceStatus.durationSeconds)}s)`
                  : ''}
                . Uploading another file replaces it.
              </p>
              <button
                className="text-button"
                disabled={voiceBusy}
                onClick={() => void removeVoice()}
                type="button"
              >
                Remove custom voice
              </button>
            </div>
          )}
          <form className="radio-dj-voice__form" onSubmit={(event) => void saveVoice(event)}>
            <p className="radio-dj-settings__hint">
              Upload 2–10 seconds of clean speech with no music. Longer recordings are trimmed at 10 seconds.
            </p>
            <div className="profile-field radio-dj-voice__field">
              <label htmlFor="radio-dj-voice-file">Audio file</label>
              <input
                accept=".wav,.mp3,.m4a,.aac,.flac,.ogg,.opus,.webm,audio/*"
                id="radio-dj-voice-file"
                onChange={(event) => setVoiceFile(event.currentTarget.files?.[0] ?? null)}
                ref={voiceFileRef}
                type="file"
              />
            </div>
            <div className="profile-field radio-dj-voice__field">
              <label htmlFor="radio-dj-voice-text">Transcript</label>
              <textarea
                id="radio-dj-voice-text"
                maxLength={800}
                onChange={(event) => setVoiceRefText(event.currentTarget.value)}
                placeholder="Type exactly what is said in the recording"
                rows={3}
                value={voiceRefText}
              />
            </div>
            <div className="radio-dj-voice__actions">
              <button
                className="text-button"
                disabled={voiceBusy || !voiceFile || voiceRefText.trim().length < 3}
                type="submit"
              >
                {voiceBusy ? 'Saving voice…' : 'Save custom voice'}
              </button>
              {voiceError && <span className="form-error" role="alert">{voiceError}</span>}
              {voiceNotice && <span className="radio-dj-settings__hint" role="status">{voiceNotice}</span>}
            </div>
          </form>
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
        <div className="radio-dj-settings__unavailable">
          <p className="radio-dj-settings__hint">
            {status?.enabled && status.ttsConfigured
              ? 'The Radio DJ voice server is not reachable right now.'
              : 'Radio DJ is not enabled on this server.'}
          </p>
          <button
            className="text-button"
            disabled={statusBusy}
            onClick={() => void refreshStatus()}
            type="button"
          >
            {statusBusy ? 'Checking…' : 'Check again'}
          </button>
        </div>
      )}
    </section>
  )
}
