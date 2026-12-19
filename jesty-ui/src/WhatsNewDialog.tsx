import { useEffect } from 'react'
import { Icon } from './Icon'
import { JestyLogo } from './Logo'
import { whatsNewFeatures } from './whatsNew'

/**
 * A small welcome-back card shown once after a client update. It uses the same
 * flat dialog surface as the artist sheet so it belongs to both the light and
 * dark themes without decorative animations.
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
        className="dialog whats-new"
        role="dialog"
        aria-modal="true"
        aria-labelledby="whats-new-title"
      >
        <button
          className="icon-button whats-new__close"
          type="button"
          aria-label="Close what's new"
          title="Close"
          onClick={onClose}
        >
          <Icon name="close" size={16} />
        </button>

        <header className="whats-new__header">
          <span className="whats-new__mark" aria-hidden="true">
            <JestyLogo size={28} />
          </span>
          <div className="whats-new__heading">
            <h2 id="whats-new-title" className="whats-new__title">Fresh in Jesty</h2>
            <p className="whats-new__meta">
              A few new touches in this update
              <span className="whats-new__version">v{version}</span>
            </p>
          </div>
        </header>

        <ul className="whats-new__list">
          {whatsNewFeatures.map((feature) => (
            <li className="whats-new__item" key={feature.title}>
              <span className="whats-new__icon">
                <Icon name={feature.icon} size={16} />
              </span>
              <div>
                <strong>{feature.title}</strong>
                <p>{feature.detail}</p>
              </div>
            </li>
          ))}
        </ul>

        <footer className="whats-new__footer">
          <button
            className="hero-action hero-action--primary"
            type="button"
            onClick={onClose}
          >
            <span>Start listening</span>
            <Icon name="arrow" size={15} />
          </button>
        </footer>
      </section>
    </div>
  )
}
