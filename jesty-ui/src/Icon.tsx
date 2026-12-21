import type { ReactNode } from 'react'

export type IconName = 'arrow' | 'bell' | 'check' | 'chevronDown' | 'chevronUp' | 'clock' | 'close' | 'recap'  | 'devices' | 'download' | 'dragHandle' | 'equalizer' | 'eye' | 'eyeOff' | 'filter' | 'globe' | 'heart' | 'home' | 'keyboard' | 'library' | 'lock' | 'lyrics' | 'message' | 'monitor' | 'more' | 'moon' | 'music' | 'next' | 'party' | 'pause' | 'pencil' | 'phone' | 'play' | 'plus' | 'previous' | 'queue' | 'radio' | 'refresh' | 'repeat' | 'search' | 'share' | 'shuffle' | 'sidebar' | 'skipNext' | 'skipPrevious' | 'sparkles' | 'star' | 'sun' | 'signout' | 'trash' | 'update' | 'upload' | 'users' | 'volume' | 'volumeMute'

export function Icon({ name, size = 18 }: { name: IconName; size?: number }) {
  const paths: Record<IconName, ReactNode> = {
    arrow: <path d="M5 12h14m-6-6 6 6-6 6" />,
    bell: <><path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" /><path d="M13.7 21a2 2 0 0 1-3.4 0" /></>,
    check: <path d="m5 12.5 4.4 4.4L19 7" />,
    clock: <><circle cx="12" cy="12" r="8.5" /><path d="M12 7.5V12l2.8 1.8" /></>,
    repeat: <><path d="m17 3 3 3-3 3" /><path d="M4 12V9a3 3 0 0 1 3-3h13" /><path d="m7 21-3-3 3-3" /><path d="M20 12v3a3 3 0 0 1-3 3H4" /></>,
    recap: <><path d="M5 20V11" /><path d="M10 20V5" /><path d="M15 20v-6" /><path d="M20 20V9" /></>,
    sparkles: <><path d="m12 3.5 1.7 4.8 4.8 1.7-4.8 1.7L12 16.5l-1.7-4.8L5.5 10l4.8-1.7L12 3.5Z" /><path d="m18.5 15.5.7 2 2 .7-2 .7-.7 2-.7-2-2-.7 2-.7.7-2Z" /></>,
    star: <path d="m12 3.5 2.6 5.3 5.9.8-4.3 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.3-4.1 5.9-.8L12 3.5Z" />,
    devices: <><rect x="2.5" y="5" width="12" height="9" rx="1.6" /><path d="M6 17.5h6" /><rect x="16.5" y="9.5" width="5" height="10.5" rx="1.4" /></>,
    equalizer: <><path d="M6 4v5m0 4v7M12 4v8m0 4v4M18 4v11m0 4v1" /><circle cx="6" cy="11" r="2" /><circle cx="12" cy="14" r="2" /><circle cx="18" cy="17" r="2" /></>,
    monitor: <><rect x="3" y="4.5" width="18" height="12" rx="2" /><path d="M9 20h6M12 16.5V20" /></>,
    phone: <><rect x="7" y="2.5" width="10" height="19" rx="2.2" /><path d="M11 18.5h2" /></>,
    chevronDown: <path d="m6 9 6 6 6-6" />,
    chevronUp: <path d="m6 15 6-6 6 6" />,
    close: <path d="m6 6 12 12M18 6 6 18" />,
    download: <><path d="M12 4v11m0 0-4.5-4.5M12 15l4.5-4.5" /><path d="M5 19.5h14" /></>,
    eye: <><path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12Z" /><circle cx="12" cy="12" r="3" /></>,
    eyeOff: <><path d="M4 4l16 16" /><path d="M9.9 5.8A9.6 9.6 0 0 1 12 5.5c6 0 9.5 6.5 9.5 6.5a17 17 0 0 1-3.6 4.4" /><path d="M6.6 7.3A17 17 0 0 0 2.5 12S6 18.5 12 18.5a9.6 9.6 0 0 0 3.3-.6" /><path d="M9.9 9.9a3 3 0 0 0 4.2 4.2" /></>,
    dragHandle: <><circle cx="9" cy="6" r="1.4" fill="currentColor" /><circle cx="9" cy="12" r="1.4" fill="currentColor" /><circle cx="9" cy="18" r="1.4" fill="currentColor" /><circle cx="15" cy="6" r="1.4" fill="currentColor" /><circle cx="15" cy="12" r="1.4" fill="currentColor" /><circle cx="15" cy="18" r="1.4" fill="currentColor" /></>,
    filter: <path d="M4 5h16l-6.3 7.4V19l-3.4 1.6v-8.2L4 5Z" />,
    globe: <><circle cx="12" cy="12" r="9" /><path d="M3 12h18" /><path d="M12 3a15 15 0 0 1 0 18a15 15 0 0 1 0-18Z" /></>,
    lock: <><rect x="5" y="11" width="14" height="9" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></>,
    heart: <path d="M20.8 8.7c0 5.2-8.8 10-8.8 10s-8.8-4.8-8.8-10A4.7 4.7 0 0 1 12 6.5a4.7 4.7 0 0 1 8.8 2.2Z" />,
    home: <><path d="M4 11.5 12 4l8 7.5" /><path d="M6 10v10h12V10" /><path d="M10 20v-5h4v5" /></>,
    pencil: <><path d="M4 20h4L19 9a2.8 2.8 0 0 0-4-4L4 16v4Z" /><path d="m13.5 6.5 4 4" /></>,
    library: <><path d="M4 5.5A1.5 1.5 0 0 1 5.5 4H20" /><path d="M4 5.5v13A1.5 1.5 0 0 0 5.5 20H20V6H5.5A1.5 1.5 0 0 0 4 7.5" /><path d="M8 9h8M8 12h6" /></>,
    keyboard: <><rect x="2.5" y="6" width="19" height="12" rx="2" /><path d="M6 10h.01M9 10h.01M12 10h.01M15 10h.01M18 10h.01M7 14h10" /></>,
    lyrics: <><path d="M4 6h12M4 11h9M4 16h6" /><path d="M18 5v8a2 2 0 1 1-2-2" /></>,
    moon: <path d="M20.5 15.5A8.5 8.5 0 0 1 8.5 3.5a8.6 8.6 0 1 0 12 12Z" />,
    more: <><circle cx="5" cy="12" r="1.6" fill="currentColor" /><circle cx="12" cy="12" r="1.6" fill="currentColor" /><circle cx="19" cy="12" r="1.6" fill="currentColor" /></>,
    music: <><path d="M9 18V5l12-2v13" /><circle cx="6" cy="18" r="3" /><circle cx="18" cy="16" r="3" /></>,
    message: <><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2Z" /><path d="M8 9h8M8 12.5h5" /></>,
    share: <><circle cx="18" cy="5" r="3" /><circle cx="6" cy="12" r="3" /><circle cx="18" cy="19" r="3" /><path d="m8.6 10.5 6.8-4M8.6 13.5l6.8 4" /></>,
    next: <path d="m9 18 6-6-6-6" />,
    party: <><circle cx="12" cy="12" r="2.4" /><path d="M8.6 8.6a4.8 4.8 0 0 0 0 6.8M15.4 15.4a4.8 4.8 0 0 0 0-6.8" /><path d="M5.4 5.4a9.4 9.4 0 0 0 0 13.2M18.6 18.6a9.4 9.4 0 0 0 0-13.2" /></>,
    pause: <><path d="M8 5v14" /><path d="M16 5v14" /></>,
    play: <path d="m8 5 11 7-11 7V5Z" />,
    plus: <path d="M12 5v14m-7-7h14" />,
    previous: <path d="m15 18-6-6 6-6" />,
    queue: <><path d="M4 6h12M4 12h12M4 18h7" /><path d="m16 14 4 3-4 3v-6Z" /></>,
    radio: <><rect x="3" y="8" width="18" height="12" rx="2" /><path d="m7 8 10-5" /><circle cx="8" cy="14" r="2" /><path d="M14 12h4M14 16h4" /></>,
    refresh: <><path d="M20 7v5h-5" /><path d="M4 17v-5h5" /><path d="M5.5 9A7 7 0 0 1 17 6l3 6M4 12l3 6a7 7 0 0 0 11.5-3" /></>,
    search: <><circle cx="11" cy="11" r="7" /><path d="m20 20-4-4" /></>,
    sidebar: <><rect x="3" y="4.5" width="18" height="15" rx="2.5" /><path d="M9.5 4.5v15" /></>,
    shuffle: <><path d="m18 14 4 4-4 4" /><path d="M2 18h2.5a6 6 0 0 0 4.2-1.7L17 8a6 6 0 0 1 4.2-1.7H22" /><path d="m18 2 4 4-4 4" /><path d="M2 6h2.5a6 6 0 0 1 4.2 1.7" /><path d="M14.5 15.5 17 18a6 6 0 0 0 4.2 1.7H22" /></>,
    skipNext: <><path d="M18 5v14" /><path d="m5 5 9 7-9 7V5Z" /></>,
    skipPrevious: <><path d="M6 5v14" /><path d="m19 5-9 7 9 7V5Z" /></>,
    sun: <><circle cx="12" cy="12" r="4" /><path d="M12 2v2m0 16v2M4.93 4.93l1.42 1.42m11.3 11.3 1.42 1.42M2 12h2m16 0h2M4.93 19.07l1.42-1.42m11.3-11.3 1.42-1.42" /></>,
    signout: <><path d="M10 17l5-5-5-5" /><path d="M15 12H3" /><path d="M12 3h6a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-6" /></>,
    trash: <><path d="M3 6h18m-2 0-.9 14H5.9L5 6m4 0V4h6v2" /><path d="M10 11v5m4-5v5" /></>,
    update: <><path d="M12 4v10" /><path d="m7.5 9.5 4.5 4.5 4.5-4.5" /><path d="M5 19.5h14" /></>,
    upload: <><path d="M12 15V4m0 0-4 4m4-4 4 4" /><path d="M4 16.5v1.5A2 2 0 0 0 6 20h12a2 2 0 0 0 2-2v-1.5" /></>,
    users: <><circle cx="9" cy="8" r="3.2" /><path d="M3.5 19.5a5.5 5.5 0 0 1 11 0" /><path d="M16 5.4a3 3 0 0 1 0 5.4" /><path d="M17.6 14.4a5.5 5.5 0 0 1 2.9 5.1" /></>,
    volume: <><path d="M11 5 6 9H3v6h3l5 4V5Z" /><path d="M15 9a5 5 0 0 1 0 6" /><path d="M18 5.5a9 9 0 0 1 0 13" /></>,
    volumeMute: <><path d="M11 5 6 9H3v6h3l5 4V5Z" /><path d="m16 9 5 6m0-6-5 6" /></>,
  }

  return (
    <svg
      aria-hidden="true"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.7"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      {paths[name]}
    </svg>
  )
}
