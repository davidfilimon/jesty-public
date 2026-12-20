interface DesktopBridgeWindow extends Window {
  __JESTY_OFFLINE_TOKEN__?: string
  __JESTY_DESKTOP__?: boolean
  __TAURI_INTERNALS__?: unknown
}

/** True when the UI runs inside the native Tauri shell. */
export function desktopBridgeAvailable(): boolean {
  if (typeof window === 'undefined') return false
  const target = window as DesktopBridgeWindow
  return target.__JESTY_DESKTOP__ === true || '__TAURI_INTERNALS__' in window
}

/** The per-launch secret injected only into the Tauri webview. */
export function desktopBridgeToken(): string | null {
  if (typeof window === 'undefined') return null
  const token = (window as DesktopBridgeWindow).__JESTY_OFFLINE_TOKEN__
  return typeof token === 'string' && token.trim() ? token.trim() : null
}

export function desktopBridgeHeaders(
  headers: Record<string, string> = {},
): Record<string, string> {
  const token = desktopBridgeToken()
  return token ? { ...headers, 'X-Jesty-Offline-Token': token } : headers
}
