import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Icon } from './Icon'

const menuWidth = 220

export interface AlbumMenuTarget {
  album: string
  artist: string | null
}

/**
 * Right-click menu for an album card. It mirrors the song menu's placement and
 * dismissal rules so a right click on a shelf behaves the same everywhere.
 */
export function AlbumContextMenu({
  album,
  x,
  y,
  onClose,
  onOpen,
  onShare,
}: {
  album: AlbumMenuTarget
  x: number
  y: number
  onClose: () => void
  onOpen: () => void
  onShare?: () => void
}) {
  const menuRef = useRef<HTMLDivElement>(null)
  const onCloseRef = useRef(onClose)
  useEffect(() => {
    onCloseRef.current = onClose
  })

  const rows = onShare ? 2 : 1
  const [measuredHeight, setMeasuredHeight] = useState<number | null>(null)
  useLayoutEffect(() => {
    const node = menuRef.current
    if (!node) return
    const height = node.getBoundingClientRect().height
    if (height > 0) setMeasuredHeight(height)
  }, [rows, album.album])
  const menuHeight = measuredHeight ?? 48 + rows * 32
  const left = Math.max(8, Math.min(x, window.innerWidth - menuWidth - 8))
  const top = Math.max(8, Math.min(y, window.innerHeight - menuHeight - 8))

  useEffect(() => {
    // The click that opens the menu (and the trackpad jitter around it) must not
    // close it. On macOS WebKit the contextmenu event can arrive around the same
    // press, so ignore secondary buttons and the first moments after opening.
    const openedAt = Date.now()
    const width = window.innerWidth
    const height = window.innerHeight
    const close = () => onCloseRef.current()
    const insideMenu = (target: EventTarget | null) =>
      target instanceof Node && menuRef.current?.contains(target) === true
    const closeOnPointer = (event: PointerEvent) => {
      if (event.button !== 0 && event.button !== 2) return
      if (Date.now() - openedAt < 350) return
      if (insideMenu(event.target)) return
      close()
    }
    const closeOnScroll = (event: Event) => {
      if (insideMenu(event.target)) return
      if (Date.now() - openedAt < 450) return
      close()
    }
    const closeOnResize = () => {
      if (Date.now() - openedAt < 400) return
      if (window.innerWidth === width && window.innerHeight === height) return
      close()
    }
    const handleKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close()
    }

    window.addEventListener('pointerdown', closeOnPointer, true)
    window.addEventListener('resize', closeOnResize)
    window.addEventListener('scroll', closeOnScroll, true)
    window.addEventListener('keydown', handleKey)
    return () => {
      window.removeEventListener('pointerdown', closeOnPointer, true)
      window.removeEventListener('resize', closeOnResize)
      window.removeEventListener('scroll', closeOnScroll, true)
      window.removeEventListener('keydown', handleKey)
    }
  }, [])

  return (
    <div
      className="song-context-menu"
      onMouseDown={(event) => event.stopPropagation()}
      onPointerDown={(event) => event.stopPropagation()}
      onClick={(event) => event.stopPropagation()}
      onContextMenu={(event) => event.preventDefault()}
      ref={menuRef}
      role="menu"
      aria-label={`Actions for ${album.album}`}
      style={{ left, top }}
    >
      <p className="song-context-menu__title" title={album.album}>
        {album.album}
      </p>
      <button
        className="song-context-menu__item"
        type="button"
        role="menuitem"
        onClick={() => {
          onOpen()
          onClose()
        }}
      >
        <Icon name="library" size={15} />
        <span className="song-context-menu__label">Open album</span>
      </button>
      {onShare && (
        <button
          className="song-context-menu__item"
          type="button"
          role="menuitem"
          onClick={() => {
            onShare()
            onClose()
          }}
        >
          <Icon name="share" size={15} />
          <span className="song-context-menu__label">Send to a friend</span>
        </button>
      )}
    </div>
  )
}
