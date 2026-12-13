import { useEffect, useRef } from 'react'
import type { DeviceInfo } from './api'
import { Icon } from './Icon'

function isHandheld(name: string | null): boolean {
  return name !== null && /iphone|ipad|android|phone|pixel|galaxy/i.test(name)
}

function deviceSubtitle(device: DeviceInfo): string {
  if (device.songTitle) {
    const song = device.songArtist ? `${device.songTitle} · ${device.songArtist}` : device.songTitle
    return device.isPlaying ? song : `Paused · ${song}`
  }
  if (device.radioName) {
    return device.isPlaying ? `Radio · ${device.radioName}` : `Paused · Radio · ${device.radioName}`
  }
  return device.isPlaying ? 'Playing' : 'Idle'
}

/**
 * Lists the account's online clients. Selecting another one moves the current
 * track there; the server then makes that client the active one, which pauses
 * every other client of the account.
 */
export function DevicesMenu({
  devices,
  activeClientId,
  thisClientId,
  onSelect,
  onClose,
}: {
  devices: DeviceInfo[]
  activeClientId: string | null
  thisClientId: string
  onSelect: (device: DeviceInfo) => void
  onClose: () => void
}) {
  const menuRef = useRef<HTMLDivElement | null>(null)
  const closeRef = useRef(onClose)

  useEffect(() => {
    closeRef.current = onClose
  })

  useEffect(() => {
    function onPointerDown(event: PointerEvent) {
      if (menuRef.current?.contains(event.target as Node)) return
      closeRef.current()
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') closeRef.current()
    }
    // Scrolling the page leaves a fixed menu pointing at stale content; close it
    // unless the wheel is scrolling the device list itself.
    function onScroll(event: Event) {
      if (event.target instanceof Node && menuRef.current?.contains(event.target)) return
      closeRef.current()
    }
    window.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('keydown', onKeyDown)
    window.addEventListener('scroll', onScroll, true)
    return () => {
      window.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('keydown', onKeyDown)
      window.removeEventListener('scroll', onScroll, true)
    }
  }, [])

  const active = devices.find((device) => device.clientId === activeClientId) ?? null
  const hasBlockedDevices = devices.some(
    (device) => device.clientId !== thisClientId && !device.canTransfer,
  )

  return (
    <div className="devices-menu" role="menu" aria-label="Playback devices" ref={menuRef}>
      <header className="devices-menu__header">
        <span className="devices-menu__eyebrow">Playing on</span>
        <strong>{active?.name ?? 'Nothing right now'}</strong>
      </header>
      {devices.length === 0 ? (
        <p className="devices-menu__empty">No devices are online for this account.</p>
      ) : (
        <ul className="devices-menu__list">
          {devices.map((device) => {
            const isThis = device.clientId === thisClientId
            const isActive = device.clientId === activeClientId
            const canSelect = !isThis && device.canTransfer
            return (
              <li key={device.clientId}>
                <button
                  className={`devices-menu__item${isActive ? ' devices-menu__item--active' : ''}`}
                  type="button"
                  role="menuitem"
                  disabled={!canSelect}
                  aria-current={isThis ? 'true' : undefined}
                  title={canSelect ? `Play on ${device.name ?? 'this device'}` : undefined}
                  onClick={() => onSelect(device)}
                >
                  <span className="devices-menu__icon" aria-hidden="true">
                    <Icon name={isHandheld(device.name) ? 'phone' : 'monitor'} size={16} />
                  </span>
                  <span className="devices-menu__text">
                    <strong>
                      {device.name ?? 'Unknown device'}
                      {isThis ? ' · This device' : ''}
                    </strong>
                    <small>{deviceSubtitle(device)}</small>
                  </span>
                  {isActive && (
                    <span className="devices-menu__check" aria-hidden="true">
                      <Icon name="check" size={14} />
                    </span>
                  )}
                </button>
              </li>
            )
          })}
        </ul>
      )}
      {hasBlockedDevices && (
        <p className="devices-menu__hint">
          Devices from an older app version can see this list but cannot receive playback yet.
        </p>
      )}
    </div>
  )
}
