const storageKey = 'jesty-server-url'
const serversKey = 'jesty-servers'
const serverNamesKey = 'jesty-server-names'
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

function isLocalHost(hostname: string): boolean {
  const host = hostname.toLowerCase().replace(/^\[|\]$/g, '').replace(/\.$/, '')
  if (!host) return true
  if (host === 'localhost' || host.endsWith('.localhost')) return true
  if (host.endsWith('.local') || host.endsWith('.lan') || host.endsWith('.home') || host.endsWith('.internal')) {
    return true
  }
  // A single-label name like `raspberrypi` lives on the local network.
  if (!host.includes('.') && !host.includes(':')) return true

  const ipv4 = host.match(/^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/)
  if (ipv4) {
    const first = Number(ipv4[1])
    const second = Number(ipv4[2])
    return first === 0
      || first === 10
      || first === 127
      || (first === 169 && second === 254)
      || (first === 172 && second >= 16 && second <= 31)
      || (first === 192 && second === 168)
      || (first === 100 && second >= 64 && second <= 127)
  }
  if (host.includes(':')) {
    const normalized = host.replace(/^\[|\]$/g, '')
    if (normalized === '::1' || normalized === '::' || normalized.startsWith('fe80:') || normalized.startsWith('fc') || normalized.startsWith('fd')) {
      return true
    }
  }
  return false
}

/**
 * Accepts things like `localhost:5080` or `http://192.168.1.10:5080/` and returns
 * a clean origin, or `null` when the value is not a usable http(s) address.
 * Public domains without an explicit port default to https://, even if http://
 * was typed by mistake (http://music.example.com -> https://music.example.com).
 */
export function normalizeServerUrl(value: string): string | null {
  const trimmed = value.trim()
  if (!trimmed) return ''

  const hasScheme = /^[a-z][a-z0-9+.-]*:\/\//i.test(trimmed)
  const authority = trimmed
    .replace(/^[a-z][a-z0-9+.-]*:\/\//i, '')
    .split(/[/?#]/, 1)[0]
    .split('@')
    .pop() ?? ''
  const hasExplicitPort = /:\d+$/.test(authority)
  try {
    const url = new URL(hasScheme ? trimmed : `http://${trimmed}`)
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return null
    if (!url.hostname) return null
    if (url.protocol === 'http:' && !hasExplicitPort && !isLocalHost(url.hostname)) {
      return new URL(`https://${url.host}`).origin
    }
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
  setServerName(origin, '')
}

function readServerNames(): Record<string, string> {
  try {
    const raw = localStorage.getItem(serverNamesKey)
    if (!raw) return {}
    const parsed: unknown = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {}
    return parsed as Record<string, string>
  } catch {
    return {}
  }
}

/** Optional custom label for a saved server (e.g. "Server acasă"). */
export function getServerName(origin: string): string {
  const value = readServerNames()[origin]
  return typeof value === 'string' ? value : ''
}

/** All saved custom labels, keyed by server origin. */
export function getServerNames(): Record<string, string> {
  return readServerNames()
}

/** Sets or clears the custom label. Pass an empty string to remove it. */
export function setServerName(origin: string, name: string): void {
  if (!origin) return
  try {
    const names = readServerNames()
    const trimmed = name.trim()
    if (trimmed) {
      names[origin] = trimmed
    } else {
      delete names[origin]
    }
    localStorage.setItem(serverNamesKey, JSON.stringify(names))
  } catch {
    // Storage can be unavailable; the label then lasts until reload.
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

/**
 * Checks that an origin is actually a reachable Jesty server before it is added
 * to the saved list. `aaa` is a syntactically valid hostname, so only the server's
 * /health answer can tell a real address from a typo.
 */
export async function checkServerReachable(origin: string): Promise<boolean> {
  if (!origin) return false
  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), 5000)
  try {
    const response = await fetch(`${origin}/health`, {
      headers: { Accept: 'application/json' },
      signal: controller.signal,
    })
    if (!response.ok) return false
    const data = (await response.json()) as { status?: string } | null
    return data?.status === 'ok'
  } catch {
    return false
  } finally {
    clearTimeout(timer)
  }
}
