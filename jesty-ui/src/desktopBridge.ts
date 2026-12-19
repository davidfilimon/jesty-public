interface DesktopBridgeWindow extends Window {
  __JESTY_OFFLINE_TOKEN__?: string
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
