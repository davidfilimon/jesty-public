const clientIdKey = 'jesty-client-id'
const partyClientIdKey = 'jesty-party-client-id'

let cachedClientId: string | null = null
let cachedPartyClientId: string | null = null

/**
 * A stable id for this browser or desktop webview. The server uses it to keep
 * one presence entry per client, so a tab that is not playing cannot overwrite
 * the song reported by the device that is.
 */
export function getClientId(): string {
  if (cachedClientId) return cachedClientId

  try {
    // A browser tab gets its own id so an idle second tab cannot clear the
    // playing tab's "Now Listening" state or receive its transfers. The desktop
    // shell is a single window, so it keeps one id across restarts.
    const desktop = (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
      || '__TAURI_INTERNALS__' in window
    const storage = desktop ? localStorage : sessionStorage
    const stored = storage.getItem(clientIdKey)
    if (stored) {
      cachedClientId = stored
      return stored
    }

    const generated = generateId()
    storage.setItem(clientIdKey, generated)
    cachedClientId = generated
    return generated
  } catch {
    // Private mode or blocked storage: stay stable for this page load.
    cachedClientId ??= generateId()
    return cachedClientId
  }
}

/**
 * A per-tab id used to decide who is hosting a listening party. Unlike the
 * shared browser client id, a second tab gets its own value, so two tabs of the
 * same account cannot both publish playback over each other.
 */
export function getPartyClientId(): string {
  if (cachedPartyClientId) return cachedPartyClientId

  try {
    // The desktop shell is a single window, so its host identity should survive
    // a restart. A browser tab uses sessionStorage instead, which gives every
    // tab its own identity while still surviving a reload.
    const desktop = (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
      || '__TAURI_INTERNALS__' in window
    const storage = desktop ? localStorage : sessionStorage
    const stored = storage.getItem(partyClientIdKey)
    if (stored) {
      cachedPartyClientId = stored
      return stored
    }

    const generated = generateId()
    storage.setItem(partyClientIdKey, generated)
    cachedPartyClientId = generated
    return generated
  } catch {
    // Private mode: stay stable for this page load only.
    cachedPartyClientId ??= generateId()
    return cachedPartyClientId
  }
}

function generateId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID()
  }

  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`
}

/** A fresh id, for things like one listening session that must not be reused. */
export function createId(): string {
  return generateId()
}
