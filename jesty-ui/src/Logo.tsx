/**
 * Jesty logo: a red ribbon J with a little bell, drawn with a transparent
 * background so it sits directly on whatever surface it is placed on.
 */
export function JestyLogo({ size = 28 }: { size?: number }) {
  return (
    <svg
      aria-hidden="true"
      focusable="false"
      width={size}
      height={size}
      viewBox="0 0 1024 1024"
    >
      <g fill="#f0252f">
        <polygon points="445,190 694,190 570,370" />
        <polygon points="737,190 790,190 762,256" />
        <circle cx="256" cy="511" r="62" />
        <path d="M570,405 L722,190 L757,300 L757,660 C757,800 650,895 520,895 C420,895 340,850 300,790 C260,760 200,780 128,798 C180,750 220,690 257,592 L290,665 C330,710 390,748 460,748 C530,745 570,700 570,665 Z" />
        <path d="M330,610 C360,670 430,715 535,695 C510,715 470,722 440,720 C380,715 340,690 325,668 Z" />
      </g>
    </svg>
  )
}

/**
 * Full-screen mark shown while the app boots, so a cold start never flashes an
 * empty library or a half-drawn layout.
 */
export function JestySplash() {
  return (
    <div className="app-splash" aria-hidden="true">
      <span className="app-splash__mark">
        <JestyLogo size={104} />
      </span>
    </div>
  )
}
