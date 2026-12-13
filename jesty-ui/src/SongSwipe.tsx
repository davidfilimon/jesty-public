import { useRef, useState, type CSSProperties, type MouseEvent as ReactMouseEvent, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react'
import { Icon } from './Icon'

/** Past this distance the action fires; below it the row snaps back. */
const triggerDistance = 76
const maxOffset = 136

type Side = 'queue' | 'next'

interface DragState {
  pointerId: number
  startX: number
  startY: number
  /** Decided on the first movement so a vertical drag stays with the list. */
  axis: 'pending' | 'horizontal' | 'vertical'
}

/**
 * Swipes a track row right to add it to the queue (green) or left to play it
 * next (violet), matching the iPhone app. Only a clearly horizontal drag moves
 * the row; a vertical drag is left to the page, and the click/double-click the
 * row uses to play is suppressed for the gesture that swiped, so a drag never
 * starts a track by accident.
 */
export function SwipeableSongRow({
  onQueue,
  onNext,
  children,
}: {
  onQueue: () => void
  onNext: () => void
  children: ReactNode
}) {
  const [offset, setOffset] = useState(0)
  const [dragging, setDragging] = useState(false)
  const drag = useRef<DragState | null>(null)
  const armed = useRef<Side | null>(null)
  // A swipe ends with pointerup followed by click; both belong to the gesture.
  const suppressClicksUntil = useRef(0)

  function resetGesture() {
    drag.current = null
    armed.current = null
    setDragging(false)
    setOffset(0)
  }

  function handlePointerDown(event: ReactPointerEvent<HTMLDivElement>) {
    if (event.pointerType === 'mouse' && event.button !== 0) return
    // Pressing a button or a link belongs to it: a few pixels of mouse movement
    // while clicking the heart, the menu or the playlist picker must not turn
    // into a swipe that swallows the click.
    const target = event.target as HTMLElement | null
    if (target?.closest('button, a, input, summary')) return
    drag.current = {
      pointerId: event.pointerId,
      startX: event.clientX,
      startY: event.clientY,
      axis: 'pending',
    }
  }

  function handlePointerMove(event: ReactPointerEvent<HTMLDivElement>) {
    const state = drag.current
    if (!state || state.pointerId !== event.pointerId) return
    const dx = event.clientX - state.startX
    const dy = event.clientY - state.startY

    if (state.axis === 'pending') {
      if (Math.abs(dx) < 6 && Math.abs(dy) < 6) return
      state.axis = Math.abs(dx) > Math.abs(dy) * 1.3 ? 'horizontal' : 'vertical'
      if (state.axis === 'horizontal') {
        setDragging(true)
        try {
          event.currentTarget.setPointerCapture(event.pointerId)
        } catch {
          // Pointer capture is unavailable in older webviews; the gesture still
          // works while the pointer stays over the row.
        }
      }
    }

    if (state.axis !== 'horizontal') return

    event.preventDefault()
    const next = Math.max(-maxOffset, Math.min(maxOffset, dx))
    setOffset(next)
    const side: Side | null = next >= triggerDistance
      ? 'queue'
      : next <= -triggerDistance
        ? 'next'
        : null
    if (side !== armed.current) {
      armed.current = side
      if (side) navigator.vibrate?.(8)
    }
  }

  function handlePointerUp(event: ReactPointerEvent<HTMLDivElement>) {
    const state = drag.current
    if (!state || state.pointerId !== event.pointerId) return
    const dx = event.clientX - state.startX
    const horizontal = state.axis === 'horizontal'
    drag.current = null
    armed.current = null

    if (horizontal) {
      suppressClicksUntil.current = Date.now() + 400
      if (dx >= triggerDistance) onQueue()
      else if (dx <= -triggerDistance) onNext()
    }

    setDragging(false)
    setOffset(0)
  }

  function blockSwipeClick(event: ReactMouseEvent<HTMLDivElement>) {
    if (Date.now() < suppressClicksUntil.current) {
      event.preventDefault()
      event.stopPropagation()
    }
  }

  const side: Side | null = offset >= 2 ? 'queue' : offset <= -2 ? 'next' : null
  const surfaceStyle: CSSProperties | undefined = offset
    ? { transform: `translateX(${offset}px)` }
    : undefined

  return (
    <div
      className={`swipe-row${dragging ? ' swipe-row--dragging' : ''}`}
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={handlePointerUp}
      onPointerCancel={resetGesture}
      onDragStart={(event) => event.preventDefault()}
      onClickCapture={blockSwipeClick}
      onDoubleClickCapture={blockSwipeClick}
    >
      {side && (
        <span
          className={`swipe-row__action swipe-row__action--${side}`}
          style={{ opacity: Math.min(1, Math.abs(offset) / triggerDistance) }}
          aria-hidden="true"
        >
          <Icon name={side === 'queue' ? 'plus' : 'skipNext'} size={18} />
        </span>
      )}
      <div className="swipe-row__surface" style={surfaceStyle}>
        {children}
      </div>
    </div>
  )
}
