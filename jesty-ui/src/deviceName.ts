/**
 * A readable name for the current device, shown in the same-account device menu.
 * The desktop shell and browsers would otherwise all look alike.
 */
export function getDeviceName(): string {
  const userAgent = navigator.userAgent
  const desktop =
    (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
    || '__TAURI_INTERNALS__' in window

  const platform = /Windows/i.test(userAgent)
    ? 'Windows'
    : /iPhone|iPod/i.test(userAgent)
      ? 'iPhone'
      : /iPad/i.test(userAgent)
        ? 'iPad'
        : /Android/i.test(userAgent)
          ? 'Android'
          : /Mac/i.test(userAgent)
            ? 'macOS'
            : /Linux/i.test(userAgent)
              ? 'Linux'
              : 'web'

  if (desktop) {
    return platform === 'web' ? 'Jesty desktop' : `Jesty for ${platform}`
  }

  if (platform === 'iPhone') return 'Safari on iPhone'
  if (platform === 'iPad') return 'Safari on iPad'
  if (platform === 'Android') return 'Browser on Android'

  const browser = /Edg\//.test(userAgent)
    ? 'Edge'
    : /Firefox\//.test(userAgent)
      ? 'Firefox'
      : /Chrome\//.test(userAgent)
        ? 'Chrome'
        : /Safari\//.test(userAgent)
          ? 'Safari'
          : 'Browser'

  return platform === 'web' ? browser : `${browser} on ${platform}`
}
