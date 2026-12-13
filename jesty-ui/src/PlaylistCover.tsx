import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import type { CollectionCoverScope, Song } from './api'
import { CoverArt } from './CoverArt'
import {
  coverKeys,
  getCachedCover,
  loadCollectionCover,
  loadPlaylistCover,
} from './coverCache'
import { Icon } from './Icon'

/**
 * Shows a playlist's custom cover when one is set, otherwise falls back to the
 * first song's artwork (or a music placeholder when the playlist is empty).
 */
export function PlaylistCover({
  playlistId,
  hasCover,
  accessToken,
  fallbackSong,
  ownerUserId,
  revision = 0,
  size = 'lg',
}: {
  playlistId: string
  hasCover: boolean
  accessToken: string
  fallbackSong?: Song
  ownerUserId?: string
  revision?: number
  size?: 'sm' | 'md' | 'lg'
}) {
  const key = coverKeys.playlist(playlistId, revision, ownerUserId)
  const [cover, setCover] = useState<{ key: string; url: string } | null>(() => {
    if (!hasCover) return null
    const url = getCachedCover(key)
    return url ? { key, url } : null
  })
  const coverUrl = hasCover && cover?.key === key ? cover.url : null

  useEffect(() => {
    if (!hasCover) return

    let active = true
    void loadPlaylistCover(accessToken, playlistId, revision, ownerUserId).then((url) => {
      if (active && url) setCover({ key, url })
    })
    return () => {
      active = false
    }
  }, [accessToken, hasCover, key, ownerUserId, playlistId, revision])

  if (coverUrl) {
    return (
      <div className={`cover-art cover-art--${size} cover-art--loaded`}>
        <img src={coverUrl} alt="" onError={() => setCover(null)} />
      </div>
    )
  }

  if (fallbackSong) {
    return <CoverArt song={fallbackSong} accessToken={accessToken} size={size} />
  }

  return (
    <div className={`cover-art cover-art--${size}`}>
      <Icon name="music" size={size === 'lg' ? 34 : 18} />
    </div>
  )
}

/**
 * Shows a custom cover for one of the fixed collections (the shared library or
 * the listener's liked songs) and falls back to the usual themed tile.
 */
export function CollectionCover({
  scope,
  hasCover,
  accessToken,
  revision = 0,
  fallback,
}: {
  scope: CollectionCoverScope
  hasCover: boolean
  accessToken: string
  revision?: number
  fallback: ReactNode
}) {
  const key = coverKeys.collection(scope, revision)
  const [cover, setCover] = useState<{ key: string; url: string } | null>(() => {
    if (!hasCover) return null
    const url = getCachedCover(key)
    return url ? { key, url } : null
  })
  const coverUrl = hasCover && cover?.key === key ? cover.url : null

  useEffect(() => {
    if (!hasCover) return

    let active = true
    void loadCollectionCover(accessToken, scope, revision).then((url) => {
      if (active && url) setCover({ key, url })
    })
    return () => {
      active = false
    }
  }, [accessToken, hasCover, key, revision, scope])

  if (coverUrl) {
    return (
      <div className="cover-art cover-art--lg cover-art--loaded">
        <img src={coverUrl} alt="" onError={() => setCover(null)} />
      </div>
    )
  }

  return <>{fallback}</>
}
