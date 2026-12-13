import { useEffect } from 'react'

const menuSelector = 'details[data-menu]'

/**
 * Turns the `<details>` popovers into real menus: one open at a time, dismissed
 * by an outside click, Escape, a resize or a scroll, and flipped above their
 * trigger when there is no room below. Without this a row near the bottom of the
 * window left its playlist picker clipped by the viewport, and a menu stayed
 * anchored to a row the listener had already scrolled away from.
 */
export function useDismissableMenus() {
  useEffect(() => {
    function openMenus(): HTMLDetailsElement[] {
      return Array.from(document.querySelectorAll<HTMLDetailsElement>(`${menuSelector}[open]`))
    }

    function reset(details: HTMLDetailsElement) {
      details.removeAttribute('data-open-up')
      const panel = details.lastElementChild
      if (panel instanceof HTMLElement) {
        panel.style.maxHeight = ''
        panel.style.overflowY = ''
      }
    }

    function place(details: HTMLDetailsElement) {
      const panel = details.lastElementChild
      if (!(panel instanceof HTMLElement)) return
      reset(details)

      const trigger = details.getBoundingClientRect()
      const natural = panel.scrollHeight || panel.getBoundingClientRect().height
      if (natural === 0) return

      const gap = 6
      const below = window.innerHeight - trigger.bottom - gap - 8
      const above = trigger.top - gap - 8
      const openUp = below < Math.min(natural, 240) && above > below
      if (openUp) details.setAttribute('data-open-up', 'true')

      // A menu taller than the space it has would still be clipped; let it scroll
      // inside instead of pushing its last items off the screen.
      const available = Math.max(120, openUp ? above : below)
      if (available < natural) {
        panel.style.maxHeight = `${available}px`
        panel.style.overflowY = 'auto'
      }
    }

    function onPointerDown(event: PointerEvent) {
      const target = event.target
      if (!(target instanceof Node)) return
      for (const details of openMenus()) {
        if (!details.contains(target)) details.open = false
      }
    }

    function onScroll(event: Event) {
      // Scrolling the option list itself must not close it.
      const target = event.target
      if (target instanceof Node && openMenus().some((details) => details.contains(target))) {
        return
      }
      for (const details of openMenus()) details.open = false
    }

    function onKeyDown(event: KeyboardEvent) {
      if (event.key !== 'Escape') return
      for (const details of openMenus()) details.open = false
    }

    function onResize() {
      for (const details of openMenus()) details.open = false
    }

    function onToggle(event: Event) {
      const details = event.target
      if (!(details instanceof HTMLDetailsElement) || !details.matches(menuSelector)) return
      if (!details.open) {
        reset(details)
        return
      }

      for (const other of openMenus()) {
        if (other !== details) other.open = false
      }
      place(details)
    }

    document.addEventListener('pointerdown', onPointerDown, true)
    window.addEventListener('scroll', onScroll, true)
    window.addEventListener('resize', onResize)
    document.addEventListener('keydown', onKeyDown)
    // `toggle` does not bubble, but a capture listener on the document still sees it.
    document.addEventListener('toggle', onToggle, true)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown, true)
      window.removeEventListener('scroll', onScroll, true)
      window.removeEventListener('resize', onResize)
      document.removeEventListener('keydown', onKeyDown)
      document.removeEventListener('toggle', onToggle, true)
    }
  }, [])
}
