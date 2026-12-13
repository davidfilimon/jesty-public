import type { PlayResult, PlayStart } from './api'
import { createId } from './clientId'

/**
 * Listening-log writes the server has not accepted yet.
 *
 * A downloaded track plays without the server, so its play and the seconds
 * actually heard can be produced while the connection is gone. Dropping them
 * loses the listening history and the recommendations built from it, so each
 * failed write waits here, scoped to the account that made it, and is replayed
 * in order once the server answers again.
 *
 * The server treats a play replayed with the same session id as one play and
 * applies a listen result only once, so replaying is safe.
 */

const storageKey = 'jesty-pending-plays-v1'
/** A long offline stretch must not grow without bound; the oldest go first. */
const maxEntries = 500

export type PendingPlayEntry =
  | {
      id: string
      server: string
      userId: string
      kind: 'play'
      songId: string
      start?: PlayStart
      queuedAt: string
    }
  | {
      id: string
      server: string
      userId: string
      kind: 'listened'
      songId: string
      result: PlayResult
      queuedAt: string
    }

export type PendingPlay =
  | { kind: 'play'; songId: string; start?: PlayStart }
  | { kind: 'listened'; songId: string; result: PlayResult }

function read(): PendingPlayEntry[] {
  try {
    const raw = localStorage.getItem(storageKey)
    if (!raw) return []
    const parsed: unknown = JSON.parse(raw)
    return Array.isArray(parsed) ? (parsed as PendingPlayEntry[]) : []
  } catch {
    return []
  }
}

function write(entries: PendingPlayEntry[]): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify(entries))
  } catch {
    // Quota or private mode: the next attempt is lost, the app keeps working.
  }
}

/** Remembers a write the server did not accept, for the next time it answers. */
export function queuePendingPlay(
  server: string,
  userId: string,
  play: PendingPlay,
): void {
  const entries = read()
  entries.push({ ...play, id: createId(), server, userId, queuedAt: new Date().toISOString() })
  if (entries.length > maxEntries) entries.splice(0, entries.length - maxEntries)
  write(entries)
}

/** The writes queued by this account on this server, oldest first. */
export function pendingPlays(server: string, userId: string): PendingPlayEntry[] {
  return read().filter((entry) => entry.server === server && entry.userId === userId)
}

/** Drops the entries the server has accepted, or will never accept. */
export function forgetPendingPlays(ids: Iterable<string>): void {
  const removed = new Set(ids)
  if (removed.size === 0) return
  write(read().filter((entry) => !removed.has(entry.id)))
}

export function clearPendingPlays(): void {
  try {
    localStorage.removeItem(storageKey)
  } catch {
    // Nothing stored, nothing to clear.
  }
}
