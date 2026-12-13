import { useEffect, useSyncExternalStore } from 'react'
import { getCachedAvatar, getSnapshot, loadAvatar, subscribe } from './avatarCache'

export function Avatar({
  userId,
  name,
  accessToken,
  hasAvatar,
  size = 30,
}: {
  userId: string
  name: string
  accessToken: string
  hasAvatar?: boolean
  size?: number
}) {
  const revision = useSyncExternalStore(subscribe, getSnapshot)

  useEffect(() => {
    if (hasAvatar === false) return
    void loadAvatar(accessToken, userId)
  }, [accessToken, userId, hasAvatar, revision])

  const url = hasAvatar === false ? null : getCachedAvatar(userId)

  if (url) {
    return <img className="avatar" src={url} alt="" style={{ width: size, height: size }} />
  }

  return (
    <span className="avatar avatar--initial" style={{ width: size, height: size }}>
      {name.slice(0, 1).toUpperCase()}
    </span>
  )
}
