import { useCallback, useEffect, useId, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from 'react'
import { createPortal } from 'react-dom'
import { Icon } from './Icon'

export interface SelectOption {
  value: string
  label: string
}

const MENU_MAX_HEIGHT = 280
const MENU_GAP = 6

interface MenuLayout {
  left: number
  width: number
  top?: number
  bottom?: number
  maxHeight: number
}

/**
 * A themed replacement for the native `<select>`. The OS menu on Windows looks
 * nothing like the app and cannot be styled, so the list is rendered as a popover
 * instead. It is portaled to the body so dialogs with `overflow: hidden` (the
 * Home filter panel, for example) cannot clip it.
 */
export function Select({
  value,
  options,
  onChange,
  ariaLabel,
  className,
  disabled = false,
}: {
  value: string
  options: SelectOption[]
  onChange: (value: string) => void
  ariaLabel: string
  className?: string
  disabled?: boolean
}) {
  const [open, setOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(0)
  const [layout, setLayout] = useState<MenuLayout | null>(null)
  const wrapRef = useRef<HTMLDivElement | null>(null)
  const buttonRef = useRef<HTMLButtonElement | null>(null)
  const menuRef = useRef<HTMLDivElement | null>(null)
  const listId = useId()

  const selectedIndex = Math.max(0, options.findIndex((option) => option.value === value))
  const selectedLabel = options.find((option) => option.value === value)?.label ?? ''

  const placeMenu = useCallback(() => {
    const bounds = buttonRef.current?.getBoundingClientRect()
    if (!bounds) return
    const spaceBelow = window.innerHeight - bounds.bottom - MENU_GAP
    const spaceAbove = bounds.top - MENU_GAP
    const openAbove = spaceBelow < 200 && spaceAbove > spaceBelow
    setLayout({
      left: bounds.left,
      width: Math.max(bounds.width, 180),
      maxHeight: Math.max(120, Math.min(MENU_MAX_HEIGHT, openAbove ? spaceAbove : spaceBelow)),
      ...(openAbove
        ? { bottom: window.innerHeight - bounds.top + MENU_GAP }
        : { top: bounds.bottom + MENU_GAP }),
    })
  }, [])

  const close = useCallback((focusTrigger: boolean) => {
    setOpen(false)
    if (focusTrigger) buttonRef.current?.focus()
  }, [])

  useEffect(() => {
    if (!open) return

    function onPointerDown(event: PointerEvent) {
      const target = event.target as Node
      if (wrapRef.current?.contains(target) || menuRef.current?.contains(target)) return
      setOpen(false)
    }

    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setOpen(false)
        buttonRef.current?.focus()
      }
    }

    function onReflow(event: Event) {
      // Scrolling the option list itself must not reposition and re-render the
      // menu: that snapped the list back to the active row under the wheel.
      const target = event.target
      if (target instanceof Node && menuRef.current?.contains(target)) return
      placeMenu()
    }

    window.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('keydown', onKeyDown)
    window.addEventListener('scroll', onReflow, true)
    window.addEventListener('resize', onReflow)
    return () => {
      window.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('keydown', onKeyDown)
      window.removeEventListener('scroll', onReflow, true)
      window.removeEventListener('resize', onReflow)
    }
  }, [open, placeMenu])

  // Keep the keyboard-active row visible; pointer hovering styles the row itself
  // and must not move this, or the list jumps while the wheel scrolls it.
  useEffect(() => {
    if (!open) return
    const node = menuRef.current?.querySelector<HTMLElement>(`[data-index="${activeIndex}"]`)
    node?.scrollIntoView?.({ block: 'nearest' })
  }, [activeIndex, open])

  function openMenu() {
    if (disabled) return
    placeMenu()
    setActiveIndex(selectedIndex)
    setOpen(true)
  }

  function choose(index: number) {
    const option = options[index]
    if (!option) return
    onChange(option.value)
    close(true)
  }

  function onKeyDown(event: ReactKeyboardEvent<HTMLButtonElement>) {
    if (event.key === 'Escape' && open) {
      event.preventDefault()
      close(true)
      return
    }
    if (!open) {
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp' || event.key === 'Enter' || event.key === ' ') {
        event.preventDefault()
        openMenu()
      }
      return
    }

    if (options.length === 0) {
      setOpen(false)
      return
    }

    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault()
        setActiveIndex((index) => (index + 1) % options.length)
        break
      case 'ArrowUp':
        event.preventDefault()
        setActiveIndex((index) => (index - 1 + options.length) % options.length)
        break
      case 'Home':
        event.preventDefault()
        setActiveIndex(0)
        break
      case 'End':
        event.preventDefault()
        setActiveIndex(options.length - 1)
        break
      case 'Enter':
      case ' ':
        event.preventDefault()
        choose(activeIndex)
        break
      case 'Tab':
        setOpen(false)
        break
    }
  }

  const classes = ['select', className].filter(Boolean).join(' ')

  return (
    <div className={classes} ref={wrapRef}>
      <button
        ref={buttonRef}
        type="button"
        role="combobox"
        className="select__button"
        aria-label={ariaLabel}
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        aria-activedescendant={open ? `${listId}-${activeIndex}` : undefined}
        disabled={disabled}
        onClick={() => (open ? close(false) : openMenu())}
        onKeyDown={onKeyDown}
      >
        <span className="select__value">{selectedLabel}</span>
        <Icon name="chevronDown" size={14} />
      </button>
      {open && layout && createPortal(
        <div
          className="select__menu"
          id={listId}
          role="listbox"
          aria-label={ariaLabel}
          ref={menuRef}
          style={{
            left: layout.left,
            width: layout.width,
            top: layout.top,
            bottom: layout.bottom,
            maxHeight: layout.maxHeight,
          }}
        >
          {options.map((option, index) => {
            const isSelected = option.value === value
            return (
              <button
                key={option.value || `option-${index}`}
                type="button"
                role="option"
                id={`${listId}-${index}`}
                aria-selected={isSelected}
                data-index={index}
                tabIndex={-1}
                className={[
                  'select__option',
                  index === activeIndex ? 'select__option--active' : '',
                  isSelected ? 'select__option--selected' : '',
                ].filter(Boolean).join(' ')}
                onClick={() => choose(index)}
              >
                <span className="select__check" aria-hidden="true">
                  {isSelected && <Icon name="check" size={13} />}
                </span>
                <span className="select__option-label">{option.label}</span>
              </button>
            )
          })}
        </div>,
        document.body,
      )}
    </div>
  )
}
