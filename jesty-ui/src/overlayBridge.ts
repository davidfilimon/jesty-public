import { desktopBridgeAvailable, desktopBridgeHeaders } from './desktopBridge'
import type { MiniPanelPlacement } from './miniPlayerBridge'

const overlayLockedKey = 'jesty-overlay-locked'

interface TauriBridgeWindow extends Window {
  __TAURI_INTERNALS__?: {
    invoke?: (command: string, args?: Record<string, unknown>) => Promise<unknown>
  }
}

export function isOverlayWindow(): boolean {
  if (typeof window === 'undefined') return false
  return new URLSearchParams(window.location.search).get('overlay') === '1'
}

async function postDesktopBridge(path: string): Promise<void> {
  if (!desktopBridgeAvailable()) return
  try {
    await fetch(path, {
      method: 'POST',
      headers: desktopBridgeHeaders(),
    })
  } catch {
    // The shell may be restarting; the next action can try again.
  }
}

export async function toggleOverlayWindow(): Promise<void> {
  await postDesktopBridge('/__overlay/toggle')
}

export async function setOverlayInteractive(interactive: boolean): Promise<void> {
  await postDesktopBridge(`/__overlay/mode?interactive=${interactive ? 1 : 0}`)
}

/** Windows only: lets the overlay take keyboard focus while typing in a field. */
export async function setOverlayFocusable(focusable: boolean): Promise<void> {
  await postDesktopBridge(`/__overlay/focusable?focusable=${focusable ? 1 : 0}`)
}

export async function setOverlayVisible(visible: boolean): Promise<boolean | null> {
  if (!desktopBridgeAvailable()) return null
  try {
    const response = await fetch(`/__overlay/visible?visible=${visible ? 1 : 0}`, {
      method: 'POST',
      headers: desktopBridgeHeaders(),
    })
    if (!response.ok) return null
    const payload = await response.json() as { visible?: unknown }
    return payload.visible === true
  } catch {
    return null
  }
}

export async function getOverlayStatus(): Promise<{ interactive: boolean; visible: boolean }> {
  if (!desktopBridgeAvailable()) return { interactive: false, visible: false }
  try {
    const response = await fetch('/__overlay/status', {
      method: 'GET',
      headers: desktopBridgeHeaders(),
    })
    if (!response.ok) return { interactive: false, visible: false }
    const payload = await response.json() as { interactive?: unknown; visible?: unknown }
    return {
      interactive: payload.interactive === true,
      visible: payload.visible === true,
    }
  } catch {
    return { interactive: false, visible: false }
  }
}

export async function getOverlayInteractive(): Promise<boolean> {
  return (await getOverlayStatus()).interactive
}

export async function startOverlayWindowDrag(): Promise<void> {
  if (!desktopBridgeAvailable()) return
  const internals = (window as TauriBridgeWindow).__TAURI_INTERNALS__
  try {
    await internals?.invoke?.('plugin:window|start_dragging', { label: 'overlay' })
  } catch {
    // Dragging is optional; a failed invoke must not break the HUD.
  }
}

/** Resizes the interactive overlay for its player panels. */
export async function resizeOverlay(
  width: number,
  height: number,
): Promise<MiniPanelPlacement> {
  if (!desktopBridgeAvailable()) return 'down'
  const params = new URLSearchParams({
    width: String(Math.round(width)),
    height: String(Math.round(height)),
  })
  try {
    const response = await fetch(`/__overlay/resize?${params.toString()}`, {
      method: 'POST',
      headers: desktopBridgeHeaders(),
    })
    if (!response.ok) return 'down'
    const payload = await response.json() as { placement?: unknown }
    return payload.placement === 'up' ? 'up' : 'down'
  } catch {
    // The shell may be restarting; keep the panel below the controls.
    return 'down'
  }
}

export function readOverlayLocked(): boolean {
  try {
    return localStorage.getItem(overlayLockedKey) === '1'
  } catch {
    return false
  }
}

export function writeOverlayLocked(locked: boolean): void {
  try {
    if (locked) localStorage.setItem(overlayLockedKey, '1')
    else localStorage.removeItem(overlayLockedKey)
  } catch {
    // Storage can be refused; the lock still works for this window session.
  }
}
