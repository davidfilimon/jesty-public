import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import {
  copyMessagePlaylist,
  getArtist,
  getConversation,
  getMessagePlaylist,
  getMessageThreads,
  markMessagesRead,
  searchUsers,
  sendChatMessage,
  type ChatMessage,
  type MessagePerson,
  type MessageThread,
  type UserSearchResult,
  type WithAccessToken,
} from './api'
import type { PlaylistSummary, Song } from './api'
import { Avatar } from './Avatar'
import { CoverArt } from './CoverArt'
import { loadMessagePlaylistCover } from './coverCache'
import { Icon } from './Icon'

function timeLabel(value: string): string {
  const date = new Date(value)
  return Number.isNaN(date.getTime())
    ? ''
    : date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
}

function dayLabel(value: string): string {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return ''
  const today = new Date()
  const sameDay = date.toDateString() === today.toDateString()
  return sameDay
    ? timeLabel(value)
    : date.toLocaleDateString([], { day: 'numeric', month: 'short' })
}

function preview(message: ChatMessage | null): string {
  if (!message) return 'No messages yet'
  if (message.kind === 'song') return `🎵 ${message.song?.title ?? 'A song'}`
  if (message.kind === 'album') return `💿 ${message.album ?? 'An album'}`
  if (message.kind === 'artist') return `🎤 ${message.artist ?? 'An artist'}`
  if (message.kind === 'playlist') return `📃 ${message.playlistName ?? 'A playlist'}`
  return message.text ?? 'Message'
}

export function MessagesView({
  accessToken,
  withAccessToken,
  currentUserId,
  onPlaySong,
  onOpenArtist,
  onOpenAlbum,
  onConversationRead,
  initialPerson,
  onOpenUser,
  onPlaylistCopied,
  compact = false,
  onClose,
  revision = 0,
  onMessageSent,
}: {
  accessToken: string
  /** Re-runs requests with a refreshed token after a 401. */
  withAccessToken?: WithAccessToken
  currentUserId: string
  onPlaySong: (song: Song, queue: Song[], queueName: string, index: number) => void
  onOpenArtist: (name: string) => void
  onOpenAlbum: (song: Song) => void
  onConversationRead?: () => void
  /** A friend picked in the Friends bar: open that conversation directly. */
  initialPerson?: MessagePerson | null
  /** Open the chat partner's profile from the conversation header. */
  onOpenUser?: (person: MessagePerson) => void
  /** Keep the sidebar in sync after a shared playlist is copied into the library. */
  onPlaylistCopied?: (playlist: PlaylistSummary) => void
  /** Single-conversation dialog: hide the thread list and show a close control. */
  compact?: boolean
  onClose?: () => void
  /** Bumped by a sibling chat after it sends, so both views reload at once. */
  revision?: number
  onMessageSent?: () => void
}) {
  const [threads, setThreads] = useState<MessageThread[]>([])
  const [threadsLoading, setThreadsLoading] = useState(true)
  const [error, setError] = useState('')
  const [selected, setSelected] = useState<MessagePerson | null>(initialPerson ?? null)
  const [messages, setMessages] = useState<ChatMessage[]>([])
  const [messagesLoading, setMessagesLoading] = useState(false)
  const [composer, setComposer] = useState('')
  const [sending, setSending] = useState(false)
  const [notice, setNotice] = useState('')
  const [search, setSearch] = useState('')
  const [people, setPeople] = useState<UserSearchResult[]>([])
  const [searchingPeople, setSearchingPeople] = useState(false)
  const bottomRef = useRef<HTMLDivElement | null>(null)
  // Set just before we ask a sibling view to refresh, so this instance keeps the
  // message it just appended instead of replacing it with a stale poll reply.
  const skipReloadRef = useRef(false)
  const selectedId = selected?.userId ?? null
  const authorized = useMemo<WithAccessToken>(
    () => withAccessToken ?? ((action) => action(accessToken)),
    [accessToken, withAccessToken],
  )
  const onConversationReadRef = useRef(onConversationRead)
  useEffect(() => {
    onConversationReadRef.current = onConversationRead
  })

  useEffect(() => {
    let active = true
    const load = async () => {
      if (skipReloadRef.current) {
        skipReloadRef.current = false
        return
      }
      if (selectedId) {
        setMessagesLoading(true)
      }
      // Load the thread list and the open conversation together so the sidebar
      // preview and the chat never disagree about the newest message.
      const [threadsResult, conversationResult] = await Promise.allSettled([
        authorized((token) => getMessageThreads(token)),
        selectedId ? authorized((token) => getConversation(token, selectedId)) : Promise.resolve([] as ChatMessage[]),
      ])
      if (!active) return

      if (threadsResult.status === 'fulfilled') {
        setThreads(threadsResult.value)
      } else {
        setError(threadsResult.reason instanceof Error
          ? threadsResult.reason.message
          : 'Could not load messages.')
      }
      setThreadsLoading(false)

      if (selectedId && conversationResult.status === 'fulfilled') {
        const rows = conversationResult.value
        setMessages(rows)
        setError('')
        setMessagesLoading(false)
        if (rows.some((message) => message.recipient.userId === currentUserId && !message.isRead)) {
          await authorized((token) => markMessagesRead(token, selectedId)).catch(() => undefined)
          if (active) {
            setThreads((current) => current.map((thread) =>
              thread.person.userId === selectedId ? { ...thread, unreadCount: 0 } : thread))
            onConversationReadRef.current?.()
          }
        }
      } else if (selectedId && conversationResult.status === 'rejected') {
        setError(conversationResult.reason instanceof Error
          ? conversationResult.reason.message
          : 'Could not load this chat.')
        setMessagesLoading(false)
      }
    }

    void load()
    const timer = window.setInterval(() => void load(), 8_000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [authorized, currentUserId, selectedId, revision])

  useEffect(() => {
    // jsdom and some embedded webviews do not implement scrollIntoView.
    bottomRef.current?.scrollIntoView?.({ block: 'end' })
  }, [messages.length, selectedId])

  useEffect(() => {
    if (!notice) return
    const timer = window.setTimeout(() => setNotice(''), 2_600)
    return () => window.clearTimeout(timer)
  }, [notice])

  useEffect(() => {
    const term = search.trim()
    if (term.length < 2) return

    let active = true
    const timer = window.setTimeout(async () => {
      setSearchingPeople(true)
      try {
        const rows = await authorized((token) => searchUsers(token, term))
        if (active) setPeople(rows.filter((row) => row.userId !== currentUserId))
      } catch {
        if (active) setPeople([])
      } finally {
        if (active) setSearchingPeople(false)
      }
    }, 220)

    return () => {
      active = false
      window.clearTimeout(timer)
    }
  }, [authorized, currentUserId, search])

  const searchTerm = search.trim().toLowerCase()
  const visibleThreads = searchTerm
    ? threads.filter((thread) => thread.person.username.toLowerCase().includes(searchTerm))
    : threads

  const selectedThread = useMemo(
    () => threads.find((thread) => thread.person.userId === selectedId) ?? null,
    [threads, selectedId],
  )

  async function sendText(event: FormEvent) {
    event.preventDefault()
    const text = composer.trim()
    if (!selected || !text || sending) return
    setSending(true)
    try {
      const message = await authorized((token) => sendChatMessage(token, {
        recipientUserId: selected.userId,
        kind: 'text',
        text,
      }))
      setMessages((current) => [...current, message])
      setComposer('')
      setThreads((current) => {
        const rest = current.filter((thread) => thread.person.userId !== selected.userId)
        return [{
          person: selected,
          lastMessage: message,
          unreadCount: 0,
          updatedAt: message.createdAt,
        }, ...rest]
      })
      skipReloadRef.current = true
      onMessageSent?.()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Could not send that message.')
    } finally {
      setSending(false)
    }
  }

  async function playSharedPlaylist(message: ChatMessage) {
    try {
      const details = await authorized((token) => getMessagePlaylist(token, message.id))
      const first = details.songs[0]
      if (!first) {
        setNotice('This playlist is empty.')
        return
      }
      onPlaySong(first, details.songs, details.name, 0)
      setNotice(`Playing ${details.name}.`)
    } catch (cause) {
      setNotice(cause instanceof Error ? cause.message : 'Could not open this playlist.')
    }
  }

  async function saveSharedPlaylist(message: ChatMessage) {
    try {
      const copy = await authorized((token) => copyMessagePlaylist(token, message.id))
      onPlaylistCopied?.(copy)
      setNotice(`Saved “${copy.name}” to your library.`)
    } catch (cause) {
      setNotice(cause instanceof Error ? cause.message : 'Could not save this playlist.')
    }
  }

  function openThread(person: MessagePerson) {
    setSelected(person)
    setError('')
  }

  return (
    <div className={`messages${selected ? ' messages--open' : ''}${compact ? ' messages--compact' : ''}`}>
      {!compact && (
      <aside className="messages__threads" aria-label="Conversations">
        <header className="messages__head">
          <div>
            <h1>Messages</h1>
          </div>
        </header>

        <label className="messages__search">
          <Icon name="search" size={15} />
          <input
            aria-label="Search friends"
            onChange={(event) => {
              const value = event.target.value
              setSearch(value)
              if (value.trim().length < 2) setPeople([])
            }}
            placeholder="Search friends"
            type="search"
            value={search}
          />
        </label>

        {searchTerm.length >= 2 && (
          <div className="messages__search-results">
            {people.map((row) => (
              <button
                key={row.userId}
                type="button"
                onClick={() => {
                  openThread({
                    userId: row.userId,
                    username: row.username,
                    hasAvatar: row.hasAvatar,
                    isOnline: row.isOnline,
                  })
                  setSearch('')
                  setPeople([])
                }}
              >
                <Avatar
                  accessToken={accessToken}
                  hasAvatar={row.hasAvatar}
                  name={row.username}
                  size={28}
                  userId={row.userId}
                />
                <span className="messages__search-text">
                  <strong>{row.username}</strong>
                  <span>{row.isOnline ? 'Online' : 'Offline'}</span>
                </span>
              </button>
            ))}
            {!searchingPeople && people.length === 0 && (
              <p className="messages__search-empty">No account matches that name.</p>
            )}
          </div>
        )}

        {threadsLoading && threads.length === 0 && <p className="messages__hint">Loading…</p>}
        {!threadsLoading && visibleThreads.length === 0 && (
          <p className="messages__hint">
            No conversations yet. Right-click a song, artist, album or playlist and choose
            “Send to a friend”.
          </p>
        )}
        <ul className="messages__thread-list">
          {visibleThreads.map((thread) => (
            <li key={thread.person.userId}>
              <button
                className={`messages__thread${selectedId === thread.person.userId ? ' messages__thread--active' : ''}`}
                type="button"
                onClick={() => openThread(thread.person)}
              >
                <Avatar
                  accessToken={accessToken}
                  hasAvatar={thread.person.hasAvatar}
                  name={thread.person.username}
                  size={38}
                  userId={thread.person.userId}
                />
                <span className="messages__thread-text">
                  <span className="messages__thread-name">
                    {thread.person.username}
                    {thread.person.isOnline && <span className="messages__online" aria-label="Online" />}
                  </span>
                  <span className="messages__thread-preview">{preview(thread.lastMessage)}</span>
                </span>
                <span className="messages__thread-meta">
                  <time>{dayLabel(thread.updatedAt)}</time>
                  {thread.unreadCount > 0 && (
                    <span className="messages__unread">{thread.unreadCount}</span>
                  )}
                </span>
              </button>
            </li>
          ))}
        </ul>
      </aside>
      )}

      <section className="messages__chat" aria-label="Conversation">
        {!selected ? (
          <div className="messages__empty">
            <Icon name="message" size={34} />
            <h2>Your messages</h2>
            <p>Pick a conversation, or share something from anywhere in Jesty.</p>
          </div>
        ) : (
          <>
            <header className="messages__chat-head">
              <button
                className="icon-button messages__back"
                type="button"
                aria-label={compact ? 'Close chat' : 'Back to conversations'}
                onClick={compact ? onClose : () => {
                  setSelected(null)
                  setMessages([])
                }}
              >
                <Icon name={compact ? 'close' : 'previous'} size={compact ? 16 : 17} />
              </button>
              <button
                className="messages__chat-person"
                type="button"
                onClick={() => onOpenUser?.(selected)}
                aria-label={`Open ${selected.username}'s profile`}
                title="Open profile"
              >
                <Avatar
                  accessToken={accessToken}
                  hasAvatar={selected.hasAvatar}
                  name={selected.username}
                  size={34}
                  userId={selected.userId}
                />
                <div>
                  <strong>{selected.username}</strong>
                  <span>{selectedThread?.person.isOnline ? 'Online' : 'Offline'}</span>
                </div>
              </button>
            </header>

            <div className="messages__body">
              {messagesLoading && messages.length === 0 && <p className="messages__hint">Loading…</p>}
              {!messagesLoading && messages.length === 0 && (
                <p className="messages__hint">Say hello, or send a song card from a context menu.</p>
              )}
              {messages.map((message) => {
                const mine = message.sender.userId === currentUserId
                return (
                  <article
                    key={message.id}
                    className={`message-row${mine ? ' message-row--mine' : ''}`}
                  >
                    <div className="message-row__bubble">
                      <MessageCard
                        accessToken={accessToken}
                        message={message}
                        onPlaySong={onPlaySong}
                        onOpenArtist={onOpenArtist}
                        onOpenAlbum={onOpenAlbum}
                        onPlayPlaylist={playSharedPlaylist}
                        onSavePlaylist={saveSharedPlaylist}
                      />
                      {message.kind !== 'text' && message.text && (
                        <p className="message-row__note">{message.text}</p>
                      )}
                      <span className="message-row__time">
                        {timeLabel(message.createdAt)}
                        {mine && message.isRead && <span className="message-row__read"> · Read</span>}
                      </span>
                    </div>
                  </article>
                )
              })}
              <div ref={bottomRef} />
            </div>

            <form className="messages__composer" onSubmit={(event) => void sendText(event)}>
              <input
                aria-label="Write a message"
                onChange={(event) => setComposer(event.target.value)}
                placeholder={`Message ${selected.username}`}
                value={composer}
              />
              <button className="primary-button" type="submit" disabled={sending || !composer.trim()}>
                Send
              </button>
            </form>
          </>
        )}
        {notice && <p className="messages__notice" role="status">{notice}</p>}
        {error && <p className="messages__error" role="alert">{error}</p>}
      </section>
    </div>
  )
}

function MessageCard({
  accessToken,
  message,
  onPlaySong,
  onOpenArtist,
  onOpenAlbum,
  onPlayPlaylist,
  onSavePlaylist,
}: {
  accessToken: string
  message: ChatMessage
  onPlaySong: (song: Song, queue: Song[], queueName: string, index: number) => void
  onOpenArtist: (name: string) => void
  onOpenAlbum: (song: Song) => void
  onPlayPlaylist: (message: ChatMessage) => void
  onSavePlaylist: (message: ChatMessage) => void
}) {
  if (message.kind === 'text') {
    return <p className="message-bubble">{message.text}</p>
  }

  if (message.kind === 'song' && message.song) {
    return (
      <div className="message-card message-card--song">
        <CoverArt accessToken={accessToken} size="sm" song={message.song} />
        <div className="message-card__text">
          <strong>{message.song.title}</strong>
          <span>{message.song.artist || 'Unknown artist'}</span>
        </div>
        <button
          className="message-card__play"
          type="button"
          aria-label={`Play ${message.song.title}`}
          onClick={() => onPlaySong(message.song!, [message.song!], 'Shared song', 0)}
        >
          <Icon name="play" size={15} />
        </button>
      </div>
    )
  }

  if (message.kind === 'album') {
    const art = message.song
      ? <CoverArt accessToken={accessToken} size="sm" song={message.song} />
      : message.albumCoverUrl
        ? <img className="message-card__tile message-card__tile--photo" src={message.albumCoverUrl} alt="" />
        : <span className="message-card__tile"><Icon name="music" size={22} /></span>

    // A remote album opens its Deezer page; a local one opens the album dialog
    // and still offers the Deezer link when the artist page knew it. Only http(s)
    // links are rendered, so a crafted server cannot inject a javascript: URL.
    const safeAlbumUrl = message.albumUrl && /^https?:\/\//i.test(message.albumUrl)
      ? message.albumUrl
      : null
    if (!message.song && safeAlbumUrl) {
      return (
        <a
          className="message-card message-card--album"
          href={safeAlbumUrl}
          target="_blank"
          rel="noreferrer"
        >
          {art}
          <div className="message-card__text">
            <strong>{message.album}</strong>
            <span>{message.albumArtist || 'Album'}</span>
          </div>
          <span className="message-card__action">Deezer</span>
        </a>
      )
    }

    return (
      <div className="message-card message-card--album">
        {art}
        <div className="message-card__text">
          <strong>{message.album}</strong>
          <span>{message.albumArtist || 'Album'}</span>
        </div>
        {message.song && (
          <button
            className="message-card__action"
            type="button"
            onClick={() => onOpenAlbum(message.song!)}
          >
            Open
          </button>
        )}
        {safeAlbumUrl && (
          <a
            className="message-card__action message-card__action--quiet"
            href={safeAlbumUrl}
            target="_blank"
            rel="noreferrer"
          >
            Deezer
          </a>
        )}
      </div>
    )
  }

  if (message.kind === 'artist') {
    return (
      <div className="message-card message-card--artist">
        <ArtistPicture accessToken={accessToken} name={message.artist ?? ''} />
        <div className="message-card__text">
          <strong>{message.artist}</strong>
          <span>Artist</span>
        </div>
        <button
          className="message-card__action"
          type="button"
          onClick={() => onOpenArtist(message.artist ?? '')}
        >
          Open
        </button>
      </div>
    )
  }

  return (
    <div className="message-card message-card--playlist">
      <MessagePlaylistCover accessToken={accessToken} message={message} />
      <div className="message-card__text">
        <strong>{message.playlistName}</strong>
        <span>
          Playlist · {message.playlistSongCount ?? 0}{' '}
          {(message.playlistSongCount ?? 0) === 1 ? 'song' : 'songs'}
        </span>
      </div>
      <span className="message-card__actions">
        <button
          className="message-card__action"
          type="button"
          onClick={() => onPlayPlaylist(message)}
        >
          Play
        </button>
        <button
          className="message-card__action"
          type="button"
          onClick={() => onSavePlaylist(message)}
        >
          Save
        </button>
      </span>
    </div>
  )
}

function MessagePlaylistCover({ accessToken, message }: { accessToken: string; message: ChatMessage }) {
  const [cover, setCover] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    void loadMessagePlaylistCover(accessToken, message.id).then((url) => {
      if (active && url) setCover(url)
    })
    return () => {
      active = false
    }
  }, [accessToken, message.id])

  if (cover) {
    return (
      <div className="cover-art cover-art--sm cover-art--loaded">
        <img src={cover} alt={`${message.playlistName ?? 'Playlist'} cover art`} />
      </div>
    )
  }

  if (message.song) {
    return <CoverArt accessToken={accessToken} size="sm" song={message.song} />
  }

  return <span className="message-card__tile"><Icon name="library" size={22} /></span>
}

function ArtistPicture({ accessToken, name }: { accessToken: string; name: string }) {
  const [photo, setPhoto] = useState<string | null>(null)

  useEffect(() => {
    if (!name) return
    let active = true
    getArtist(accessToken, name)
      .then((profile) => {
        if (active) setPhoto(profile.pictureUrl)
      })
      .catch(() => undefined)
    return () => {
      active = false
    }
  }, [accessToken, name])

  if (photo) {
    return <img className="message-card__tile message-card__tile--photo" src={photo} alt="" />
  }

  return (
    <span className="message-card__tile message-card__tile--artist">
      {(name || '?').slice(0, 1).toUpperCase()}
    </span>
  )
}
