import { useCallback, useEffect, useRef } from 'react'
import type { TouchEvent as ReactTouchEvent } from 'react'

/**
 * Opens a context menu after a long press, mirroring the right click on desktop.
 * The hook also swallows the click the browser emits when the finger lifts, so a
 * long press never starts playback as a side effect.
 */
export function useLongPress(
  onLongPress: (x: number, y: number) => void,
  delay = 450,
) {
  const timer = useRef<number | null>(null)
  const origin = useRef<{ x: number; y: number } | null>(null)
  const suppressClick = useRef(false)

  const clear = useCallback(() => {
    if (timer.current !== null) {
      window.clearTimeout(timer.current)
      timer.current = null
    }
  }, [])

  useEffect(() => clear, [clear])

  const onTouchStart = useCallback((event: ReactTouchEvent) => {
    const touch = event.touches[0]
    if (!touch) return
    clear()
    suppressClick.current = false
    origin.current = { x: touch.clientX, y: touch.clientY }
    timer.current = window.setTimeout(() => {
      timer.current = null
      suppressClick.current = true
      if (origin.current) onLongPress(origin.current.x, origin.current.y)
    }, delay)
  }, [clear, delay, onLongPress])

  const onTouchMove = useCallback((event: ReactTouchEvent) => {
    const touch = event.touches[0]
    const start = origin.current
    if (!touch || !start) return
    if (Math.hypot(touch.clientX - start.x, touch.clientY - start.y) > 10) clear()
  }, [clear])

  const onRelease = useCallback(() => {
    clear()
    if (!suppressClick.current) return
    // A long press outside the clickable area emits no click; clearing on the
    // next task keeps the flag from leaking into the following tap.
    window.setTimeout(() => {
      suppressClick.current = false
    }, 0)
  }, [clear])

  const consumeClick = useCallback(() => {
    if (!suppressClick.current) return false
    suppressClick.current = false
    return true
  }, [])

  return { onTouchStart, onTouchMove, onTouchEnd: onRelease, onTouchCancel: onRelease, consumeClick }
}
