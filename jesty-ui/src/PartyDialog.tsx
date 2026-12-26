import { useEffect, useRef, useState } from 'react'
import type { PartyState, Song } from './api'
import { Avatar } from './Avatar'
import { Icon } from './Icon'

/**
 * Host or join a listening party. While a party is active this becomes the
 * status sheet: the code to share, who is listening, and the songs guests asked
 * the host to add.
 */
export function PartyDialog({
  party,
  isHost,
  busy,
  error,
  notice,
  currentUserId,
  accessToken,
  songs,
  onHost,
  onHostOnlyAudio,
  onJoin,
  onLeave,
  onClose,
  onClearError,
}: {
  party: PartyState | null
  isHost: boolean
  busy: boolean
  error: string
  notice: string
  currentUserId: string
  accessToken: string
  songs: Song[]
  onHost: () => void
  onHostOnlyAudio: (enabled: boolean) => void
  onJoin: (code: string) => void
  onLeave: () => void
  onClose: () => void
  onClearError: () => void
}) {
  const [code, setCode] = useState('')
  const [copied, setCopied] = useState(false)
  const [now, setNow] = useState(0)
  const copyTimer = useRef<number | null>(null)
  const partyId = party?.id

  useEffect(() => {
    if (!partyId || isHost) return
    const timer = window.setInterval(() => setNow(Date.now()), 5_000)
    return () => window.clearInterval(timer)
  }, [partyId, isHost])

  useEffect(() => () => {
    if (copyTimer.current) window.clearTimeout(copyTimer.current)
  }, [])

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  async function copyCode() {
    if (!party) return
    try {
      await navigator.clipboard.writeText(party.code)
      setCopied(true)
      if (copyTimer.current) window.clearTimeout(copyTimer.current)
      copyTimer.current = window.setTimeout(() => setCopied(false), 2_000)
    } catch {
      setCopied(false)
    }
  }

  function submitJoin() {
    const normalized = code.trim().toUpperCase()
    if (normalized.length < 4 || busy) return
    onClearError()
    onJoin(normalized)
  }

  const hostStale = party !== null
    && !isHost
    && now - Date.parse(party.updatedAt) > 15_000

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog party-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="party-dialog-title"
      >
        <header className="dialog__header">
          <div>
            <h2 id="party-dialog-title">Listening party</h2>
            <p className="party-subtitle">
              {party
                ? isHost
                  ? 'You choose the music; everyone follows your player.'
                  : `Following ${party.hostUsername}.`
                : 'Two or more people, one queue, the same moment.'}
            </p>
          </div>
          <button
            className="icon-button"
            type="button"
            onClick={onClose}
            aria-label="Close"
          >
            <Icon name="close" size={15} />
          </button>
        </header>

        {party ? (
          <>
            <div className="party-code-row">
              <div>
                <span className="party-code-label">Party code</span>
                <strong className="party-code">{party.code}</strong>
              </div>
              <button className="text-button" type="button" onClick={() => void copyCode()}>
                {copied ? 'Copied' : 'Copy code'}
              </button>
            </div>

            <section className="party-section" aria-labelledby="party-members-heading">
              <h3 id="party-members-heading" className="party-section__title">
                In the party
              </h3>
              <ul className="party-members">
                {party.members.map((member) => (
                  <li key={member.userId} className="party-member">
                    <Avatar
                      accessToken={accessToken}
                      hasAvatar={member.hasAvatar}
                      name={member.username}
                      size={28}
                      userId={member.userId}
                    />
                    <span className="party-member__name">{member.username}</span>
                    {member.isHost && <span className="party-badge">Host</span>}
                    {member.userId === currentUserId && (
                      <span className="party-badge party-badge--you">You</span>
                    )}
                  </li>
                ))}
              </ul>
            </section>

            {isHost && (
              <section className="party-section" aria-labelledby="party-audio-heading">
                <h3 id="party-audio-heading" className="party-section__title">
                  Audio
                </h3>
                <label className="filter-switch party-audio-toggle">
                  <input
                    checked={party.hostOnlyAudio === true}
                    type="checkbox"
                    onChange={(event) => onHostOnlyAudio(event.target.checked)}
                  />
                  <span className="filter-switch__track" aria-hidden="true">
                    <span className="filter-switch__thumb" />
                  </span>
                  <span className="party-audio-toggle__text">
                    <strong>Play audio only on this device</strong>
                    <span>
                      Guests keep control of the queue and playback but stay silent,
                      for example when this device drives a speaker.
                    </span>
                  </span>
                </label>
              </section>
            )}

            {!isHost && party.hostOnlyAudio && (
              <p className="party-note">
                Audio is playing only on {party.hostUsername}'s device. You can still
                pause, skip and change the queue.
              </p>
            )}

            {party.requests.length > 0 && (
              <section className="party-section" aria-labelledby="party-requests-heading">
                <h3 id="party-requests-heading" className="party-section__title">
                  Songs from guests
                </h3>
                <ul className="party-requests">
                  {party.requests.map((request) => {
                    const song = songs.find((candidate) => candidate.id === request.songId)
                    return (
                      <li key={request.id}>
                        <span className="party-requests__who">
                          {request.requestedByUsername}
                        </span>
                        <span>
                          {request.mode === 'next' ? ' added to play next: ' : ' added: '}
                          <strong>{song?.title ?? 'a song'}</strong>
                        </span>
                      </li>
                    )
                  })}
                </ul>
              </section>
            )}

            <p className="party-note">
              {isHost
                ? 'Anyone in the party can skip, pause or add songs to the queue; the change applies to everyone.'
                : 'You can skip, pause and add songs to the queue yourself; everyone follows the same queue.'}
            </p>
            {hostStale && (
              <p className="party-note party-note--warning">
                The host has not updated the party in a while. You can keep listening
                from the shared queue, or leave the party.
              </p>
            )}

            {notice && <p className="party-notice" role="status">{notice}</p>}
            {error && <p className="form-error" role="alert">{error}</p>}

            <footer className="party-actions">
              <button className="dialog-secondary" type="button" onClick={onClose}>
                Close
              </button>
              <button
                className="danger-button"
                type="button"
                disabled={busy}
                onClick={onLeave}
              >
                {isHost ? 'End party' : 'Leave party'}
              </button>
            </footer>
          </>
        ) : (
          <>
            <div className="party-options">
              <section className="party-option">
                <span className="party-option__icon" aria-hidden="true">
                  <Icon name="party" size={22} />
                </span>
                <h3>Host a party</h3>
                <p>You pick the songs. Friends join with a code and follow your player.</p>
                <button
                  className="primary-button"
                  type="button"
                  disabled={busy}
                  onClick={onHost}
                >
                  {busy ? 'Starting…' : 'Start a party'}
                </button>
              </section>

              <section className="party-option">
                <span className="party-option__icon party-option__icon--join" aria-hidden="true">
                  <Icon name="users" size={22} />
                </span>
                <h3>Join a party</h3>
                <p>Enter the code a friend shared with you.</p>
                <label className="party-code-input">
                  <span className="sr-only">Party code</span>
                  <input
                    autoComplete="off"
                    maxLength={12}
                    onChange={(event) => {
                      setCode(event.target.value
                        .toUpperCase()
                        .replace(/[^A-Z0-9]/g, '')
                        .slice(0, 12))
                      onClearError()
                    }}
                    onKeyDown={(event) => {
                      if (event.key === 'Enter') submitJoin()
                    }}
                    placeholder="ABC123"
                    spellCheck={false}
                    value={code}
                  />
                </label>
                <button
                  className="dialog-secondary"
                  type="button"
                  disabled={busy || code.trim().length < 4}
                  onClick={submitJoin}
                >
                  {busy ? 'Joining…' : 'Join party'}
                </button>
              </section>
            </div>

            {notice && <p className="party-notice" role="status">{notice}</p>}
            {error && <p className="form-error" role="alert">{error}</p>}

            <footer className="party-actions">
              <button className="dialog-secondary" type="button" onClick={onClose}>
                Close
              </button>
            </footer>
          </>
        )}
      </section>
    </div>
  )
}
