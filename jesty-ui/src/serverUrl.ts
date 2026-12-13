const storageKey = 'jesty-server-url'
const serversKey = 'jesty-servers'
const usernamesKey = 'jesty-usernames'

/** Empty string means "same origin" (the Vite proxy in dev, or whatever serves the UI). */
let currentBase = readStoredBase()

function readStoredBase(): string {
  try {
    const stored = localStorage.getItem(storageKey)
    if (!stored) return ''
    // Values written by older builds were not normalised, and a scheme-less
    // "host:port" makes every fetch an invalid URL in WebKit. Repair it here as
    // well, not only when the listener picks a server from the form.
    const normalized = normalizeServerUrl(stored)
    if (normalized === null) return ''
    if (normalized !== stored) {
      if (normalized) localStorage.setItem(storageKey, normalized)
      else localStorage.removeItem(storageKey)
    }
    return normalized
  } catch {
    return ''
  }
}

/**
 * Accepts things like `localhost:5080` or `http://192.168.1.10:5080/` and returns
 * a clean origin, or `null` when the value is not a usable http(s) address.
 */
export function normalizeServerUrl(value: string): string | null {
  const trimmed = value.trim()
  if (!trimmed) return ''

  const withScheme = /^[a-z][a-z0-9+.-]*:\/\//i.test(trimmed) ? trimmed : `http://${trimmed}`
  try {
    const url = new URL(withScheme)
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return null
    if (!url.hostname) return null
    return url.origin
  } catch {
    return null
  }
}

export function getServerUrl(): string {
  return currentBase
}

export function setServerUrl(origin: string): void {
  currentBase = origin
  try {
    if (origin) localStorage.setItem(storageKey, origin)
    else localStorage.removeItem(storageKey)
  } catch {
    // Storage can be unavailable (private mode); the choice then lasts until reload.
  }
  rememberServer(origin)
}

/** Origins the user has connected to before, most recent first. */
export function getSavedServers(): string[] {
  try {
    const raw = localStorage.getItem(serversKey)
    if (!raw) return []
    const parsed: unknown = JSON.parse(raw)
    if (!Array.isArray(parsed)) return []
    return parsed.filter(
      (item): item is string => typeof item === 'string' && item.length > 0,
    )
  } catch {
    return []
  }
}

/** Remembers an origin so it can be offered again at sign-in. Empty means "same origin". */
export function rememberServer(origin: string): void {
  if (!origin) return
  try {
    const servers = getSavedServers()
    if (servers.includes(origin)) return
    localStorage.setItem(serversKey, JSON.stringify([origin, ...servers]))
  } catch {
    // Storage can be unavailable; the list then lasts until reload.
  }
}

export function forgetServer(origin: string): void {
  try {
    const servers = getSavedServers().filter((item) => item !== origin)
    localStorage.setItem(serversKey, JSON.stringify(servers))
  } catch {
    // Storage can be unavailable; nothing to clean up.
  }
}

function readUsernames(): Record<string, string> {
  try {
    const raw = localStorage.getItem(usernamesKey)
    if (!raw) return {}
    const parsed: unknown = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {}
    return parsed as Record<string, string>
  } catch {
    return {}
  }
}

/** The last username used on a server, so the sign-in form can prefill it. */
export function getRememberedUsername(origin: string): string {
  const value = readUsernames()[origin]
  return typeof value === 'string' ? value : ''
}

export function rememberUsername(origin: string, username: string): void {
  if (!username) return
  try {
    const usernames = readUsernames()
    usernames[origin] = username
    localStorage.setItem(usernamesKey, JSON.stringify(usernames))
  } catch {
    // Storage can be unavailable; the name then lasts until reload.
  }
}

export function apiUrl(path: string): string {
  return `${currentBase}${path}`
}
