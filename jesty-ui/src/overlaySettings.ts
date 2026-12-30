const overlayPreferenceKey = 'jesty-overlay-enabled'

/** Whether the overlay HUD should be shown when the desktop app starts. */
export function readOverlayPreference(): boolean {
  try {
    return localStorage.getItem(overlayPreferenceKey) === '1'
  } catch {
    return false
  }
}

export function writeOverlayPreference(enabled: boolean): void {
  try {
    localStorage.setItem(overlayPreferenceKey, enabled ? '1' : '0')
  } catch {
    // Storage can be refused in private mode; the toggle still works this session.
  }
}
