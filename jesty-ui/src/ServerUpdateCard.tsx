import { useCallback, useEffect, useRef, useState } from 'react'
import {
  ApiError,
  getServerUpdate,
  getServerUpdateState,
  startServerUpdate,
  type ServerUpdateStatus,
  type WithAccessToken,
} from './api'

type Phase = 'loading' | 'idle' | 'available' | 'updating' | 'unsupported'

// The updater unit pulls, rebuilds and restarts the API (or, in Docker, asks
// Watchtower to pull and recreate the app container). The state endpoint is
// local-only (no remote fetch), so polling it every couple of seconds is cheap.
const POLL_INTERVAL_MS = 2_000
const UPDATE_TIMEOUT_MS = 12 * 60 * 1_000

/**
 * Admin-only card: checks the git checkout or the Docker image metadata and asks
 * the configured updater to rebuild/recreate the server. After the update
 * starts, the card keeps watching until the server is back, so it never sits on
 * "Updating…" until someone reloads the page.
 */
export function ServerUpdateCard({
  withAccessToken,
  onUpdateRunning,
}: {
  withAccessToken: WithAccessToken
  /** Lets the shell keep the activity pill up to date with the panel closed. */
  onUpdateRunning?: (running: boolean) => void
}) {
  const [status, setStatus] = useState<ServerUpdateStatus | null>(null)
  const [phase, setPhase] = useState<Phase>('loading')
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const pollTimer = useRef<number | null>(null)
  const mounted = useRef(true)

  const stopPolling = useCallback(() => {
    if (pollTimer.current) {
      window.clearTimeout(pollTimer.current)
      pollTimer.current = null
    }
  }, [])

  const apply = useCallback((next: ServerUpdateStatus) => {
    setStatus(next)
    setError('')
    if (!next.supported) {
      setPhase('unsupported')
      return
    }
    if (next.updateRunning) {
      setPhase('updating')
      setMessage((current) => current || 'Updating the server. It restarts on its own when ready.')
      return
    }
    setPhase(next.available ? 'available' : 'idle')
  }, [])

  const reportFailure = useCallback((failure: unknown) => {
    setStatus(null)
    if (failure instanceof ApiError && failure.status === 404) {
      setPhase('unsupported')
      setError('This server does not offer updates yet. Run scripts/update.sh on it once.')
      return
    }
    // A temporary network error must leave the check button usable.
    setPhase('idle')
    setError(failure instanceof Error ? failure.message : 'Could not check for server updates.')
  }, [])

  const pollUntilRestarted = useCallback(async function poll(startedAt: number) {
    pollTimer.current = null
    try {
      const state = await withAccessToken((token) => getServerUpdateState(token))
      if (!mounted.current) return
      if (state.updateRunning) {
        if (Date.now() - startedAt >= UPDATE_TIMEOUT_MS) {
          setMessage('The update is taking longer than usual. Check the server logs if it does not finish soon.')
          return
        }
        pollTimer.current = window.setTimeout(
          () => void poll(startedAt),
          POLL_INTERVAL_MS,
        )
        return
      }

      if (!state.supported) {
        setError('This server does not offer updates yet.')
        setPhase('unsupported')
        return
      }

      setStatus((current) => current
        ? {
            ...current,
            available: state.available,
            currentRevision: state.currentRevision,
            latestRevision: state.latestRevision,
            updateRunning: false,
          }
        : current)

      if (state.available) {
        setPhase('available')
        setError('The update did not apply. Check the server logs and try again.')
        return
      }

      setPhase('idle')
      setMessage(`Server updated${state.currentRevision ? ` to ${state.currentRevision}` : ''}.`)
    } catch {
      // The API goes away while the installer rebuilds and restarts it.
      if (!mounted.current) return
      if (Date.now() - startedAt >= UPDATE_TIMEOUT_MS) {
        setPhase('idle')
        setError('The server did not come back after the update. Check the server logs.')
        return
      }
      pollTimer.current = window.setTimeout(
        () => void poll(startedAt),
        POLL_INTERVAL_MS,
      )
    }
  }, [withAccessToken])

  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
      stopPolling()
    }
  }, [stopPolling])

  useEffect(() => {
    onUpdateRunning?.(phase === 'updating')
  }, [onUpdateRunning, phase])

  useEffect(() => {
    let active = true
    void withAccessToken((token) => getServerUpdate(token))
      .then((next) => {
        if (!active) return
        apply(next)
        if (next.updateRunning) {
          // A page opened while the installer is still working picks the watch up.
          void pollUntilRestarted(Date.now())
        }
      })
      .catch((failure: unknown) => {
        if (active) reportFailure(failure)
      })
    return () => {
      active = false
    }
  }, [apply, pollUntilRestarted, reportFailure, withAccessToken])

  // A party can end (or expire) while the card is open. Refresh the cheap local
  // state until it clears so the update button unlocks without a page reload.
  useEffect(() => {
    if (phase !== 'available' || status?.partyRunning !== true) return
    let active = true
    let timer: number | undefined
    const refresh = async () => {
      timer = undefined
      try {
        const state = await withAccessToken((token) => getServerUpdateState(token))
        if (!active) return
        setStatus((current) => current
          ? {
              ...current,
              available: state.available,
              currentRevision: state.currentRevision,
              latestRevision: state.latestRevision,
              updateRunning: state.updateRunning,
              partyRunning: state.partyRunning === true,
            }
          : current)
        if (state.partyRunning === true) {
          timer = window.setTimeout(() => void refresh(), POLL_INTERVAL_MS)
        }
      } catch {
        if (active) {
          timer = window.setTimeout(() => void refresh(), POLL_INTERVAL_MS)
        }
      }
    }
    timer = window.setTimeout(() => void refresh(), POLL_INTERVAL_MS)
    return () => {
      active = false
      if (timer) window.clearTimeout(timer)
    }
  }, [phase, status?.partyRunning, withAccessToken])

  async function check() {
    stopPolling()
    setPhase('loading')
    setError('')
    setMessage('')
    try {
      apply(await withAccessToken((token) => getServerUpdate(token)))
    } catch (failure) {
      reportFailure(failure)
    }
  }

  async function update() {
    if (status?.partyRunning === true) return
    setPhase('updating')
    setError('')
    setMessage('')
    try {
      const result = await withAccessToken((token) => startServerUpdate(token))
      setMessage(result?.message ?? 'Updating the server. It restarts on its own when ready.')
      void pollUntilRestarted(Date.now())
    } catch (failure) {
      setPhase(status?.available ? 'available' : 'idle')
      setError(failure instanceof Error ? failure.message : 'Could not start the server update.')
    }
  }

  const busy = phase === 'loading' || phase === 'updating'
  const available = phase === 'available'
  const blocked = status?.partyRunning === true
  const detail = status?.reason
    ?? (available
      ? `Update available: ${status?.latestRevision ?? 'a newer build'}${status?.branch ? ` on ${status.branch}` : ''}.`
      : status?.currentRevision
        ? `Running ${status.branch ? `${status.branch} at ` : ''}${status.currentRevision}.`
        : '')

  return (
    <section className="profile-card server-update" aria-labelledby="server-update-heading">
      <div className="server-update__text">
        <h2 id="server-update-heading">Server update</h2>
        {detail && <p>{detail}</p>}
        {blocked && (
          <p className="server-update__note">
            A listening party is running. Wait for it to end.
          </p>
        )}
        {message && <p className="server-update__note" role="status">{message}</p>}
        {error && <p className="form-error" role="alert">{error}</p>}
      </div>
      <div className="server-update__actions">
        <button
          className={available ? 'primary-button server-update__button' : 'dialog-secondary'}
          type="button"
          onClick={() => void (available ? update() : check())}
          disabled={busy || phase === 'unsupported' || (available && blocked)}
        >
          {phase === 'loading'
            ? 'Checking…'
            : phase === 'updating'
              ? 'Updating…'
              : available
                ? `Update to ${status?.latestRevision ?? 'the latest build'}`
                : 'Check for updates'}
        </button>
      </div>
    </section>
  )
}
