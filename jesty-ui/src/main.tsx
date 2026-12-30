import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './platform'
import './index.css'
import App from './App.tsx'
import MiniPlayer from './MiniPlayer.tsx'
import Overlay from './Overlay.tsx'
import { isMiniPlayerWindow } from './miniPlayerBridge'
import { isOverlayWindow, setOverlayVisible } from './overlayBridge'
import { readOverlayPreference } from './overlaySettings'
import { watchTextSuggestions } from './textSuggestions'

// The webview's own autocomplete, autocorrect and spell-check cards sit over the
// app while typing, so turn them off everywhere, including later dialogs.
watchTextSuggestions()

// Keep the webview's native right-click menu (Reload / Inspect in the desktop
// shell) from covering the app's own song menu. Text fields and lyrics keep it
// so copy and paste still work there.
window.addEventListener('contextmenu', (event) => {
  const target = event.target
  if (target instanceof Element
    && target.closest('input, textarea, select, [contenteditable="true"], .lyrics__scroll')) {
    return
  }
  event.preventDefault()
})

const miniWindow = isMiniPlayerWindow()
const overlayWindow = isOverlayWindow()
if (miniWindow || overlayWindow) {
  if (miniWindow) document.documentElement.dataset.mini = 'true'
  if (overlayWindow) document.documentElement.dataset.overlay = 'true'
  document.documentElement.dataset.desktop = 'true'
  try {
    document.documentElement.dataset.theme =
      localStorage.getItem('jesty-theme') === 'light' ? 'light' : 'dark'
  } catch {
    document.documentElement.dataset.theme = 'dark'
  }
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    {overlayWindow ? <Overlay /> : miniWindow ? <MiniPlayer /> : <App />}
  </StrictMode>,
)

// The desktop shell always serves its own UI; the browser build keeps the shell
// on the device so it can still open without a connection.
const desktopShell = (window as Window & { __JESTY_DESKTOP__?: boolean }).__JESTY_DESKTOP__ === true
  || '__TAURI_INTERNALS__' in window
if ('serviceWorker' in navigator && !desktopShell && !miniWindow && !overlayWindow && import.meta.env.PROD) {
  window.addEventListener('load', () => {
    navigator.serviceWorker.register('/sw.js').catch(() => undefined)
  })
}

// Reopen the floating HUD on launch when the listener enabled it in Profile.
if (desktopShell && !miniWindow && !overlayWindow && readOverlayPreference()) {
  window.setTimeout(() => {
    void setOverlayVisible(true)
  }, 700)
}
