import { useCallback, useEffect, useRef, useState } from 'react'
import {
  cancelAudioAnalysis,
  getAudioAnalysis,
  getGenreLookup,
  scanLibrary,
  startAudioAnalysis,
  startGenreLookup,
  type AudioAnalysisStatus,
  type GenreLookupStatus,
  type WithAccessToken,
} from './api'

function progressOf(status: { processed: number; total: number } | null): number | null {
  return status && status.total > 0
    ? Math.round((status.processed / status.total) * 100)
    : null
}

/**
 * Admin card: rescans tags, runs the offline feature extractor for the whole
 * library, and fills in genres that the files do not carry. Mood controls need
 * the audio features; the genre filter needs the genre lookup.
 */
export function AudioAnalysisCard({
  withAccessToken,
  onRefresh,
  onLibraryChanged,
  onGenreLookupStatus,
  onAnalysisStatus,
}: {
  withAccessToken: WithAccessToken
  onRefresh?: () => void
  onLibraryChanged?: () => void
  /** Lets the shell show the lookup progress while this card is off screen. */
  onGenreLookupStatus?: (status: GenreLookupStatus | null) => void
  /** Keeps the activity bar in step when a start is refused or the card is closed. */
  onAnalysisStatus?: (status: AudioAnalysisStatus | null) => void
}) {
  const [analysis, setAnalysis] = useState<AudioAnalysisStatus | null>(null)
  const [genres, setGenres] = useState<GenreLookupStatus | null>(null)
  const [error, setError] = useState('')
  const [startingUpdate, setStartingUpdate] = useState(false)
  const [stoppingAnalysis, setStoppingAnalysis] = useState(false)
  const [scanBusy, setScanBusy] = useState(false)
  const [scanMessage, setScanMessage] = useState('')
  const [pollKey, setPollKey] = useState(0)
  const failuresRef = useRef(0)
  const finishedRef = useRef<{ analysis: string | null; genres: string | null }>({
    analysis: null,
    genres: null,
  })

  // Home caches its shelves (and the genre facet), so a finished job has to tell
  // it to reload; otherwise the genre menu still shows only "Any genre".
  const noteFinished = useCallback(
    (next: { running: boolean; finishedAt: string | null } | null, kind: 'analysis' | 'genres') => {
      if (!next || next.running || !next.finishedAt) return
      if (finishedRef.current[kind] === next.finishedAt) return
      finishedRef.current[kind] = next.finishedAt
      onLibraryChanged?.()
    },
    [onLibraryChanged],
  )

  useEffect(() => {
    let active = true
    let timer: number | undefined
    const tick = async () => {
      try {
        // Read the two statuses independently: one failing endpoint must not hide
        // a job that the other one reports, which is how a running analysis
        // disappeared from the loading bar after a client restart.
        const [genreRead, analysisRead] = await Promise.allSettled([
          withAccessToken((token) => getGenreLookup(token)),
          withAccessToken((token) => getAudioAnalysis(token)),
        ])
        if (!active) return
        const nextAnalysis = analysisRead.status === 'fulfilled' ? analysisRead.value : null
        const nextGenres = genreRead.status === 'fulfilled' ? genreRead.value : null
        if (analysisRead.status === 'fulfilled') {
          setAnalysis(nextAnalysis)
          onAnalysisStatus?.(nextAnalysis)
          noteFinished(nextAnalysis, 'analysis')
        }
        if (genreRead.status === 'fulfilled') {
          setGenres(nextGenres)
          noteFinished(nextGenres, 'genres')
          onGenreLookupStatus?.(nextGenres)
        }

        const failed = analysisRead.status === 'rejected' && genreRead.status === 'rejected'
        const partial = analysisRead.status === 'rejected' || genreRead.status === 'rejected'
        if (failed) {
          failuresRef.current += 1
          if (failuresRef.current >= 3) {
            setError('Could not refresh the library tools status. Retrying…')
          }
        } else {
          failuresRef.current = 0
          setError('')
        }

        if (nextAnalysis?.running || nextGenres?.running) {
          timer = window.setTimeout(() => void tick(), 1500)
        } else if (partial) {
          timer = window.setTimeout(() => void tick(), 5_000)
        }
      } catch {
        if (!active) return
        failuresRef.current += 1
        if (failuresRef.current >= 3) {
          setError('Could not refresh the library tools status. Retrying…')
        }
        timer = window.setTimeout(() => void tick(), 5_000)
      }
    }
    void tick()
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [noteFinished, onAnalysisStatus, onGenreLookupStatus, pollKey, withAccessToken])

  async function stopAnalysis() {
    setStoppingAnalysis(true)
    setError('')
    try {
      const next = await withAccessToken((token) => cancelAudioAnalysis(token))
      setAnalysis(next)
      onAnalysisStatus?.(next)
      setPollKey((key) => key + 1)
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'Could not stop the analysis.')
    } finally {
      setStoppingAnalysis(false)
    }
  }

  async function updateLibrary() {
    setStartingUpdate(true)
    setScanBusy(true)
    setScanMessage('')
    setError('')
    const errors: string[] = []
    try {
      const result = await withAccessToken((token) => scanLibrary(token))
      if (result) {
        setScanMessage(
          `Scan finished: ${result.addedCount} new, ${result.updatedCount} updated.`,
        )
      }
      onRefresh?.()
      onLibraryChanged?.()
    } catch (caught) {
      errors.push(caught instanceof Error ? caught.message : 'Could not rescan the library.')
    } finally {
      setScanBusy(false)
    }

    const [genreResult, analysisResult] = await Promise.allSettled([
      genres?.running
        ? Promise.resolve(genres)
        : withAccessToken((token) => startGenreLookup(token)),
      analysis?.running
        ? Promise.resolve(analysis)
        : withAccessToken((token) => startAudioAnalysis(token)),
    ])

    if (genreResult.status === 'fulfilled' && genreResult.value) {
      setGenres(genreResult.value)
      onGenreLookupStatus?.(genreResult.value)
    } else if (genreResult.status === 'rejected') {
      errors.push(
        genreResult.reason instanceof Error
          ? genreResult.reason.message
          : 'Could not start the genre lookup.',
      )
    }

    if (analysisResult.status === 'fulfilled' && analysisResult.value) {
      setAnalysis(analysisResult.value)
      onAnalysisStatus?.(analysisResult.value)
    } else if (analysisResult.status === 'rejected') {
      errors.push(
        analysisResult.reason instanceof Error
          ? analysisResult.reason.message
          : 'Could not start the analysis.',
      )
    }

    if (errors.length > 0) setError(errors[0])
    setPollKey((key) => key + 1)
    setStartingUpdate(false)
  }

  const analysisRunning = analysis?.running ?? false
  const genresRunning = genres?.running ?? false
  const anyRunning = scanBusy || genresRunning || analysisRunning
  const analysisProgress = progressOf(analysis)
  const genresProgress = progressOf(genres)

  return (
    <section className="profile-card audio-analysis-card" aria-labelledby="audio-analysis-heading">
      <div>
        <h2 id="audio-analysis-heading">Library tools</h2>
        <p>
          Rescans tags and folders on disk, fills in missing genres, album names and
          covers through Deezer, and analyses audio for tempo, energy and mood in
          one step.
        </p>
      </div>
      <div className="library-tools-row">
        <div className="library-tools-row__text">
          <strong>Update library</strong>
          <span>Runs tag rescan, metadata lookup, and audio analysis together.</span>
        </div>
        <div className="profile-form__actions">
          <button
            className="primary-button"
            type="button"
            disabled={startingUpdate || anyRunning}
            onClick={() => void updateLibrary()}
          >
            {scanBusy
              ? 'Scanning…'
              : anyRunning
                ? 'Updating…'
                : 'Update library'}
          </button>
          {analysisRunning && (
            <button
              className="danger-button"
              type="button"
              disabled={stoppingAnalysis}
              onClick={() => void stopAnalysis()}
            >
              {stoppingAnalysis ? 'Stopping…' : 'Stop analysis'}
            </button>
          )}
        </div>
      </div>
      {scanMessage && <p className="library-tools-row__message" role="status">{scanMessage}</p>}
      {genres && (
        <div className="audio-analysis-card__status">
          <strong>
            {genresRunning
              ? genres.total > 0
                ? `Looking up genres ${genres.processed} / ${genres.total}…`
                : 'Looking up genres…'
              : genres.message ?? `${genres.tagged} songs have a genre.`}
          </strong>
          {genresRunning && genresProgress !== null && (
            <div
              className="audio-analysis-card__progress"
              role="progressbar"
              aria-valuemin={0}
              aria-valuemax={100}
              aria-valuenow={genresProgress}
            >
              <span style={{ width: `${genresProgress}%` }} />
            </div>
          )}
        </div>
      )}
      <div className="audio-analysis-card__body">
        {analysis && (
          <div className="audio-analysis-card__status">
            <strong>
              {analysisRunning
                ? analysis.total > 0
                  ? `Analyzing ${analysis.processed} / ${analysis.total}…`
                  : 'Analyzing…'
                : analysis.message ?? `${analysis.analyzed} songs analyzed.`}
            </strong>
            {analysisRunning && analysisProgress !== null && (
              <div
                className="audio-analysis-card__progress"
                role="progressbar"
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={analysisProgress}
              >
                <span style={{ width: `${analysisProgress}%` }} />
              </div>
            )}
          </div>
        )}
      </div>
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
