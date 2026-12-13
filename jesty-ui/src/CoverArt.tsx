import { useEffect, useRef, useState } from 'react'
import type { Song } from './api'
import { coverKeys, getCachedCover, loadSongCover } from './coverCache'
import { Icon } from './Icon'

// One observer for every cover on screen: a queue with 100+ rows would otherwise
// register 100+ observers and fire 100+ cover requests the moment it opens.
type VisibilityListener = () => void
const visibilityListeners = new WeakMap<Element, VisibilityListener>()
let sharedObserver: IntersectionObserver | null = null

function observeVisibility(node: Element, onVisible: VisibilityListener): () => void {
  if (typeof IntersectionObserver === 'undefined') {
    onVisible()
    return () => {}
  }

  if (!sharedObserver) {
    sharedObserver = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue
        const listener = visibilityListeners.get(entry.target)
        if (!listener) continue
        visibilityListeners.delete(entry.target)
        sharedObserver?.unobserve(entry.target)
        listener()
      }
    }, { rootMargin: '240px' })
  }

  visibilityListeners.set(node, onVisible)
  sharedObserver.observe(node)

  return () => {
    visibilityListeners.delete(node)
    sharedObserver?.unobserve(node)
  }
}

export function CoverArt({
  song,
  accessToken,
  size = 'md',
  src,
  eager = false,
}: {
  song: Song
  accessToken: string
  size?: 'sm' | 'md' | 'lg'
  /** A ready image URL (a radio favicon) that replaces the server artwork lookup. */
  src?: string | null
  /** Paint immediately without IntersectionObserver / lazy decoding (player bar, Now Playing). */
  eager?: boolean
}) {
  const key = coverKeys.song(song.id)
  const [cover, setCover] = useState<{ key: string; url: string } | null>(() => {
    const url = getCachedCover(key)
    return url ? { key, url } : null
  })
  const [failedSrc, setFailedSrc] = useState<string | null>(null)
  const [failedCoverKey, setFailedCoverKey] = useState<string | null>(null)
  const hostRef = useRef<HTMLDivElement>(null)
  const [visible, setVisible] = useState(() => eager || typeof IntersectionObserver === 'undefined')
  const remoteUrl = src && failedSrc !== src ? src : null
  // Read the shared cache during render too: when the player moves to a song
  // whose cover an earlier row already loaded, the art must paint in the same
  // commit as the title instead of waiting for the effect below to resolve.
  const cachedUrl = cover?.key === key
    ? cover.url
    : failedCoverKey === key ? null : getCachedCover(key)
  const coverUrl = remoteUrl ?? cachedUrl

  useEffect(() => {
    if (visible) return
    const node = hostRef.current
    if (!node) return
    return observeVisibility(node, () => setVisible(true))
  }, [visible])

  useEffect(() => {
    if (src || !visible) return
    let active = true
    // The player bar and Now Playing must not settle for a recent miss: ask the
    // server once when the track starts so a freshly stored cover is picked up.
    void loadSongCover(accessToken, song.id, { force: eager }).then((url) => {
      if (active && url) setCover({ key, url })
    })
    return () => {
      active = false
    }
  }, [accessToken, eager, key, song.id, src, visible])

  return (
    <div ref={hostRef} className={`cover-art cover-art--${size}${coverUrl ? ' cover-art--loaded' : ''}`}>
      {coverUrl
        ? <img
            src={coverUrl}
            alt={`${song.title} cover art`}
            decoding={eager ? 'sync' : 'async'}
            loading={eager ? 'eager' : 'lazy'}
            draggable={false}
            referrerPolicy="no-referrer"
            onError={() => {
              if (src) setFailedSrc(src)
              else {
                setCover(null)
                setFailedCoverKey(key)
              }
            }}
          />
        : <Icon name="music" size={size === 'lg' ? 34 : 18} />}
    </div>
  )
}
