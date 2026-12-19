import { useEffect } from 'react'
import { Icon } from './Icon'
import { JestyLogo } from './Logo'
import { whatsNewFeatures } from './whatsNew'

/**
 * A small welcome-back card shown once after a client update. It uses the same
 * surface, accent and spacing primitives as the rest of the app so it belongs
 * to both the light and dark themes.
 */
export function WhatsNewDialog({
  version,
  onClose,
}: {
  version: string
  onClose: () => void
}) {
  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  return (
    <div
      className="dialog-scrim whats-new-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="whats-new"
        role="dialog"
        aria-modal="true"
        aria-labelledby="whats-new-title"
      >
        <div className="whats-new__glow" aria-hidden="true" />
        <button
          className="icon-button whats-new__close"
          type="button"
          aria-label="Close what's new"
          title="Close"
          onClick={onClose}
        >
          <Icon name="close" size={15} />
        </button>

        <header className="whats-new__hero">
          <span className="whats-new__mark">
            <JestyLogo size={38} />
          </span>
          <span className="whats-new__eyebrow">What&apos;s new</span>
          <h2 id="whats-new-title">Fresh in Jesty</h2>
          <p>
            A few new touches in this update
            <span className="whats-new__version">v{version}</span>
          </p>
        </header>

        <ul className="whats-new__list">
          {whatsNewFeatures.map((feature) => (
            <li className="whats-new__item" key={feature.title}>
              <span className="whats-new__icon">
                <Icon name={feature.icon} size={17} />
              </span>
              <div>
                <strong>{feature.title}</strong>
                <p>{feature.detail}</p>
              </div>
            </li>
          ))}
        </ul>

        <footer className="whats-new__footer">
          <button className="whats-new__cta" type="button" onClick={onClose}>
            <span>Start listening</span>
            <Icon name="arrow" size={16} />
          </button>
        </footer>
      </section>
    </div>
  )
}
