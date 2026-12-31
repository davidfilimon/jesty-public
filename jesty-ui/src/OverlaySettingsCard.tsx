import { useEffect, useState } from 'react'
import { desktopShellAvailable } from './nativeMedia'
import { getOverlayStatus, setOverlayVisible } from './overlayBridge'
import { readOverlayPreference, writeOverlayPreference } from './overlaySettings'

/**
 * Desktop-only switch for the click-through HUD. The preference is stored per
 * device and the desktop shell reopens the overlay on the next launch when it
 * is on.
 */
export function OverlaySettingsCard() {
  const isDesktop = desktopShellAvailable()
  const [enabled, setEnabled] = useState(readOverlayPreference)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!isDesktop) return
    let active = true
    const refresh = () => {
      void getOverlayStatus().then((status) => {
        if (active) setEnabled(status.visible)
      })
    }
    refresh()
    const timer = window.setInterval(refresh, 2_500)
    window.addEventListener('focus', refresh)
    return () => {
      active = false
      window.clearInterval(timer)
      window.removeEventListener('focus', refresh)
    }
  }, [isDesktop])

  if (!isDesktop) return null

  async function change(next: boolean) {
    setBusy(true)
    setError('')
    const result = await setOverlayVisible(next)
    if (result === null) {
      setError('Could not update the overlay. Try again.')
    } else {
      setEnabled(result)
      writeOverlayPreference(result)
    }
    setBusy(false)
  }

  return (
    <section
      className="profile-card profile-form playback-settings"
      aria-labelledby="overlay-settings-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="overlay-settings-heading">Overlay HUD</h2>
        <p>
          Shows a small always-on-top card over games and apps. It stays
          click-through until you press the Show / hide overlay shortcut
          (configurable in Profile → Keybinds); Esc locks it back. The passive
          card shows only cover, title and progress, while the interactive card
          unlocks every control and lyrics.
        </p>
      </div>
      <label className="checkbox-row playback-settings__toggle" htmlFor="desktop-overlay-enabled">
        <input
          checked={enabled}
          disabled={busy}
          id="desktop-overlay-enabled"
          onChange={(event) => void change(event.target.checked)}
          type="checkbox"
        />
        <span>Show overlay HUD</span>
      </label>
      {error && <p className="form-error" role="alert">{error}</p>}
    </section>
  )
}
