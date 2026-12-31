import { useEffect } from 'react'
import type { MessagePerson, PlaylistSummary, Song, WithAccessToken } from './api'
import { MessagesView } from './MessagesView'

/**
 * The conversation with one friend in a sheet like the album and queue panels,
 * so the listener can read or send something without leaving what they are on.
 */
export function QuickChat({
  accessToken,
  withAccessToken,
  currentUserId,
  person,
  onClose,
  onPlaySong,
  onOpenArtist,
  onOpenAlbum,
  onOpenUser,
  onConversationRead,
  onPlaylistCopied,
  revision = 0,
  onMessageSent,
}: {
  accessToken: string
  withAccessToken?: WithAccessToken
  currentUserId: string
  person: MessagePerson
  onClose: () => void
  onPlaySong: (song: Song, queue: Song[], queueName: string, index: number) => void
  onOpenArtist: (name: string) => void
  onOpenAlbum: (song: Song) => void
  onOpenUser: (person: MessagePerson) => void
  onConversationRead?: () => void
  onPlaylistCopied?: (playlist: PlaylistSummary) => void
  revision?: number
  onMessageSent?: () => void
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
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <section
        className="dialog quick-chat-dialog"
        role="dialog"
        aria-modal="true"
        aria-label={`Chat with ${person.username}`}
      >
        <MessagesView
          key={person.userId}
          compact
          onClose={onClose}
          accessToken={accessToken}
          withAccessToken={withAccessToken}
          currentUserId={currentUserId}
          onPlaySong={onPlaySong}
          onOpenArtist={onOpenArtist}
          onOpenAlbum={onOpenAlbum}
          onConversationRead={onConversationRead}
          initialPerson={person}
          onOpenUser={onOpenUser}
          onPlaylistCopied={onPlaylistCopied}
          revision={revision}
          onMessageSent={onMessageSent}
        />
      </section>
    </div>
  )
}
