import { useEffect, useState } from 'react'
import {
  defaultKeybindSettings,
  isModifierKeyCode,
  keybindActions,
  keybindLabel,
  recordableKeyCode,
  setDesktopKeybindsSuspended,
  useKeybindSettings,
  useKeybindSyncStatus,
  type KeybindAction,
} from './keybinds'

/**
 * Desktop-only keyboard shortcut preferences. Bindings are stored per device in
 * local storage, like the playback settings, because they belong to this
 * keyboard and not to the account.
 */
export function KeybindSettingsCard() {
  const [settings, update] = useKeybindSettings()
  const syncStatus = useKeybindSyncStatus()
  const [recording, setRecording] = useState<KeybindAction | null>(null)
  const [error, setError] = useState('')
  const syncErrorsByAction = new Map(
    (syncStatus?.errors ?? [])
      .filter((item): item is { action: KeybindAction; error: string } => Boolean(item.action))
      .map((item) => [item.action, item.error]),
  )
  const generalSyncErrors = (syncStatus?.errors ?? []).filter((item) => !item.action)

  useEffect(() => {
    if (!recording) return
    void setDesktopKeybindsSuspended(true)
    return () => {
      void setDesktopKeybindsSuspended(false)
    }
  }, [recording])

  useEffect(() => {
    if (!recording) return
    const activeRecording = recording

    function assign(code: string): boolean {
      const conflict = keybindActions.find((action) =>
        action.id !== activeRecording && settings[action.id] === code)
      if (conflict) {
        setError(`${keybindLabel(code)} is already used for “${conflict.label}”.`)
        return false
      }

      update({ [activeRecording]: code })
      setRecording(null)
      setError('')
      return true
    }

    function onKeyDown(event: KeyboardEvent) {
      // Keep the recording key from reaching playback shortcuts or the page.
      event.preventDefault()
      event.stopPropagation()
      if (event.repeat) return
      if (isModifierKeyCode(event.code)) return

      if (event.code === 'Escape') {
        setRecording(null)
        setError('')
        return
      }
      if (event.code === 'Backspace' || event.code === 'Delete') {
        update({ [activeRecording]: null })
        setRecording(null)
        setError('')
        return
      }

      const code = recordableKeyCode(event)
      if (!code) {
        setError('Use a key or combination such as Ctrl+Shift+P. Escape cancels and Backspace clears.')
        return
      }
      assign(code)
    }

    // Media keys on macOS/Windows arrive as playback commands instead of
    // keydown events; let the recorder claim them while it waits for a key.
    const target = window as Window & { __jestyKeybindCapture?: (code: string) => boolean }
    target.__jestyKeybindCapture = (code) => {
      assign(code)
      return true
    }

    window.addEventListener('keydown', onKeyDown, true)
    return () => {
      window.removeEventListener('keydown', onKeyDown, true)
      delete target.__jestyKeybindCapture
    }
  }, [recording, settings, update])

  return (
    <section
      className="profile-card profile-form playback-settings keybind-settings"
      aria-labelledby="keybind-settings-heading"
    >
      <div className="playback-settings__intro">
        <h2 id="keybind-settings-heading">Keyboard shortcuts</h2>
        <p>
          Control playback even when Jesty is in the background or minimized.
          Use a single key or a combination such as Cmd/Ctrl+Shift+P. These
          shortcuts work in the Jesty desktop app while it is running and are
          saved on this computer.
        </p>
      </div>
      <div className="keybind-list">
        {keybindActions.map((action) => {
          const active = recording === action.id
          const actionError = syncErrorsByAction.get(action.id)
          return (
            <div className="keybind-row" key={action.id}>
              <div className="keybind-row__meta">
                <span className="keybind-row__label">{action.label}</span>
                {actionError && (
                  <span className="keybind-row__error" role="status">
                    Could not register globally: {actionError}
                  </span>
                )}
              </div>
              <button
                className={`keybind-key${active ? ' keybind-key--recording' : ''}${actionError ? ' keybind-key--error' : ''}`}
                type="button"
                aria-label={`Change shortcut for ${action.label}`}
                aria-pressed={active}
                onClick={() => {
                  setError('')
                  setRecording(active ? null : action.id)
                }}
              >
                {active ? 'Press a key…' : keybindLabel(settings[action.id])}
              </button>
            </div>
          )
        })}
      </div>
      {recording && (
        <p className="keybind-hint" role="status">
          Press a key or combination to assign it. Escape cancels, Backspace clears the shortcut.
        </p>
      )}
      {error && <p className="form-error" role="alert">{error}</p>}
      {generalSyncErrors.map((item, index) => (
        <p className="form-error" key={index} role="status">{item.error}</p>
      ))}
      <div className="keybind-settings__footer">
        <button
          className="dialog-secondary"
          type="button"
          onClick={() => {
            update(defaultKeybindSettings)
            setRecording(null)
            setError('')
          }}
        >
          Reset to defaults
        </button>
        <span className="keybind-settings__defaults">
          Defaults: {keybindLabel(defaultKeybindSettings.previous)} previous,{' '}
          {keybindLabel(defaultKeybindSettings.playPause)} play/pause,{' '}
          {keybindLabel(defaultKeybindSettings.next)} next,{' '}
          {keybindLabel(defaultKeybindSettings.toggleMiniPlayer)} mini player,{' '}
          {keybindLabel(defaultKeybindSettings.volumeDown)}/{keybindLabel(defaultKeybindSettings.volumeUp)} volume
        </span>
      </div>
    </section>
  )
}
