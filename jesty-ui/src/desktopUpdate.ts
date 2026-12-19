/**
 * Client updates for the desktop shell.
 *
 * The Tauri window loads this UI from a tiny loopback HTTP server, so the shell
 * exposes its updater on the same origin (`/__update/*`). That keeps the browser
 * build honest: outside the desktop shell those paths do not exist, so the update
 * button hides itself.
 */

import { desktopBridgeHeaders } from './desktopBridge'

export interface DesktopUpdateCheck {
  supported: boolean
  available: boolean
  version?: string
  error?: string
}

export interface DesktopUpdateInstall {
  installed: boolean
  version?: string
  error?: string
}

const CHECK_PATH = '/__update/check'
const INSTALL_PATH = '/__update/install'
const VERSION_PATH = '/__update/version'

async function requestUpdate<T>(
  path: string,
  init: RequestInit,
  timeoutMs: number,
): Promise<T | null> {
  const controller = new AbortController()
  const timer = window.setTimeout(() => controller.abort(), timeoutMs)
  try {
    const response = await fetch(path, {
      ...init,
      signal: controller.signal,
      headers: desktopBridgeHeaders({ Accept: 'application/json' }),
    })
    if (!response.ok) return null

    const text = await response.text()
    // Dev builds are served by Vite, which answers unknown paths with index.html.
    if (!text.trimStart().startsWith('{')) return null
    return JSON.parse(text) as T
  } catch {
    return null
  } finally {
    window.clearTimeout(timer)
  }
}

export function checkDesktopUpdate(): Promise<DesktopUpdateCheck | null> {
  return requestUpdate(CHECK_PATH, { method: 'GET' }, 30_000)
}

/**
 * The version of the running desktop shell. Returns null outside the desktop
 * shell (the web UI has no build number of its own) and on dev builds that do
 * not answer the loopback route.
 */
export async function getClientVersion(): Promise<string | null> {
  const result = await requestUpdate<{ version?: string }>(
    VERSION_PATH,
    { method: 'GET' },
    3_000,
  )
  const version = result?.version?.trim()
  return version ? version : null
}

/** Downloads and installs the update. The shell restarts right after answering. */
export function installDesktopUpdate(): Promise<DesktopUpdateInstall | null> {
  return requestUpdate(INSTALL_PATH, { method: 'POST' }, 10 * 60_000)
}
