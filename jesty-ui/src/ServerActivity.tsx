import { useEffect, useState } from 'react'
import { getActivity, getMessageThreads, type ActivityUser, type WithAccessToken } from './api'
import { refreshAvatars } from './avatarCache'
import { Avatar } from './Avatar'
import { Icon } from './Icon'
import { getClientVersion } from './desktopUpdate'

const refreshIntervalMs = 15000

export function ServerActivity({
  accessToken,
  currentUserId,
  withAccessToken,
  onClose,
  onSelectUser,
  onMessageUser,
  unreadVersion = 0,
}: {
  accessToken: string
  currentUserId: string
  withAccessToken: WithAccessToken
  onClose: () => void
  onSelectUser: (userId: string, username: string) => void
  onMessageUser: (user: ActivityUser) => void
  /** Bump to refetch unread counts right after a conversation is read. */
  unreadVersion?: number
}) {
  const [users, setUsers] = useState<ActivityUser[]>([])
  const [unreadByUser, setUnreadByUser] = useState<Record<string, number>>({})
  const [error, setError] = useState('')
  // Only the desktop shell reports a version; the web UI has no build number of
  // its own and leaves the label out.
  const [clientVersion, setClientVersion] = useState('')

  useEffect(() => {
    let active = true
    void getClientVersion().then((version) => {
      if (active && version) setClientVersion(version)
    })
    return () => {
      active = false
    }
  }, [])

  useEffect(() => {
    let active = true
    const load = () => {
      withAccessToken((token) => getActivity(token))
        .then((result) => {
          if (active) {
            // Avatars may have changed on another device; ask the loaders to
            // refetch (the cached image stays visible until the new one lands).
            refreshAvatars()
            setUsers(result)
            setError('')
          }
        })
        .catch((cause) => {
          if (!active) return
          setError(cause instanceof Error
            ? cause.message
            : 'Could not load who is online right now.')
        })
    }

    load()
    const interval = window.setInterval(load, refreshIntervalMs)
    return () => {
      active = false
      window.clearInterval(interval)
    }
  }, [withAccessToken])

  useEffect(() => {
    let active = true
    const load = () => {
      withAccessToken((token) => getMessageThreads(token))
        .then((threads) => {
          if (!active) return
          const next: Record<string, number> = {}
          for (const thread of threads) {
            if (thread.unreadCount > 0) next[thread.person.userId] = thread.unreadCount
          }
          setUnreadByUser(next)
        })
        .catch(() => undefined)
    }

    load()
    const interval = window.setInterval(load, refreshIntervalMs)
    return () => {
      active = false
      window.clearInterval(interval)
    }
  }, [withAccessToken, unreadVersion])

  return (
    <aside className="activity-panel" aria-label="Friends">
      <div className="activity-panel__inner">
        <div className="activity-panel__head">
          <h2 className="activity-panel__title">Friends</h2>
          <button
            className="icon-button activity-panel__close"
            type="button"
            onClick={onClose}
            aria-label="Close friends panel"
            title="Hide"
          >
            <Icon name="close" size={15} />
          </button>
        </div>
        {error ? (
          <p className="activity-panel__empty">{error}</p>
        ) : users.filter((user) => user.userId !== currentUserId).length === 0 ? (
          <p className="activity-panel__empty">No other accounts on this server yet.</p>
        ) : (
          <ul className="activity-list">
            {users
              .filter((user) => user.userId !== currentUserId)
              .map((user) => (
                <li key={user.userId}>
                  <div className={`friend-row${user.isOnline ? '' : ' friend-row--offline'}`}>
                    <button
                      className="friend-row__main"
                      type="button"
                      onClick={() => onMessageUser(user)}
                      aria-label={`Message ${user.username}`}
                    >
                      <Avatar
                        accessToken={accessToken}
                        hasAvatar={user.hasAvatar}
                        name={user.username}
                        size={28}
                        userId={user.userId}
                      />
                      <div className="activity-item__body">
                        <span className="activity-item__name">
                          {user.username}
                          {user.isOnline && <span className="friend-row__online" aria-label="Online" />}
                          {unreadByUser[user.userId] > 0 && (
                            <span className="friend-row__unread" aria-label="Unread messages" />
                          )}
                        </span>
                        <span className="activity-item__song">
                          {!user.isOnline
                            ? 'Offline'
                            : user.songTitle
                              ? `${user.songTitle}${user.songArtist ? ` · ${user.songArtist}` : ''}`
                              : 'Idle'}
                        </span>
                      </div>
                      <span className="friend-row__chevron" aria-hidden="true">
                        <Icon name="message" size={14} />
                      </span>
                    </button>
                    <button
                      className="icon-button friend-row__profile"
                      type="button"
                      onClick={() => onSelectUser(user.userId, user.username)}
                      aria-label={`View ${user.username}'s profile`}
                      title="View profile"
                    >
                      <Icon name="users" size={15} />
                    </button>
                  </div>
                </li>
              ))}
          </ul>
        )}
      </div>
      {clientVersion && (
        <span className="activity-panel__version" title="Jesty client version">
          v{clientVersion}
        </span>
      )}
    </aside>
  )
}
