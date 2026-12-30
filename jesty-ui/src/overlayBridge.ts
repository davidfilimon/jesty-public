import { desktopBridgeAvailable, desktopBridgeHeaders } from './desktopBridge'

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
