import { useCallback, useEffect, useRef, useState } from 'react'
import {
  getPlaybackTicket,
  getPlaylist,
  playbackUrlFor,
  type AuthTokens,
  type PlaylistDetails,
  type Song,
  type WithAccessToken,
} from './api'
import {
  currentServerKey,
  deleteOfflineSong,
  deleteOfflineSongs,
  getOfflinePlaylist,
  getOfflinePlaylistIds,
  getOfflinePlaylists,
  isSongDownloaded,
  removeOfflinePlaylist,
  saveOfflinePlaylist,
  setOfflineAccount,
  saveOfflineSong,
  updateOfflinePlaylist,
  type OfflinePlaylist,
  type OfflineScope,
} from './offline'

/** Do not ask the server about every downloaded playlist more often than this. */
const AUTO_SYNC_INTERVAL_MS = 5 * 60 * 1000

export interface OfflineDownloadProgress {
  playlistId: string
  done: number
  total: number
}

interface SongDownloadResult {
  saved: Song[]
  failure: string | null
}

/**
 * Downloads one playlist at a time. A playlist is all-or-nothing: if a track
 * fails, the files this attempt wrote are removed again so the UI never claims
 * a partial playlist is ready for a flight.
 *
 * It also keeps the downloaded playlists in step with the server: when a song is
 * added to a playlist that lives on this device, the missing tracks are pulled
 * in the background (on launch and when the app becomes visible again).
 */
export function useOfflineDownloads(tokens: AuthTokens | null, withAccessToken: WithAccessToken) {
  const [playlistIds, setPlaylistIds] = useState<Set<string>>(() => getOfflinePlaylistIds())
  const [progress, setProgress] = useState<OfflineDownloadProgress | null>(null)
  const [error, setError] = useState('')
  const busyRef = useRef(false)
  const abortRef = useRef<AbortController | null>(null)
  const lastSyncRef = useRef(0)
  const tokensRef = useRef(tokens)
  tokensRef.current = tokens
  const accountRef = useRef(tokens?.userId ?? null)

  const refresh = useCallback(() => {
    setPlaylistIds(getOfflinePlaylistIds())
  }, [])

  useEffect(() => () => abortRef.current?.abort(), [])

  useEffect(() => {
    setOfflineAccount(tokens?.userId ?? null)
    if (accountRef.current !== (tokens?.userId ?? null)) {
      // Another account signed in while a download was running: stop it so it
      // cannot write into the new account's offline store.
      accountRef.current = tokens?.userId ?? null
      abortRef.current?.abort()
    }
    refresh()
  }, [tokens?.userId, refresh])

  /** Fetches the given tracks, skipping the ones another download already keeps. */
  const downloadSongs = useCallback(async (
    playlistId: string,
    songs: Song[],
    controller: AbortController,
    scope: OfflineScope,
  ): Promise<SongDownloadResult> => {
    // A playlist may repeat a track; downloading it twice would race on the
    // same file, so each song is fetched once.
    const unique = [...new Map(songs.map((song) => [song.id, song])).values()]
    const saved: Song[] = []
    let failure: string | null = null
    let done = 0
    let next = 0

    setProgress({ playlistId, done, total: unique.length })

    const lane = async () => {
      while (!failure) {
        const index = next
        next += 1
        if (index >= unique.length) return
        const song = unique[index]
        // A track another download already keeps must not be written again: a
        // rollback below would delete the copy that playlist still needs.
        if (isSongDownloaded(song.id)) {
          done += 1
          setProgress({ playlistId, done, total: unique.length })
          continue
        }
        try {
          const ticket = await withAccessToken(
            (accessToken) => getPlaybackTicket(accessToken, song.id))
          if (controller.signal.aborted) throw new Error('The download was cancelled.')
          const response = await fetch(playbackUrlFor(ticket), { signal: controller.signal })
          if (!response.ok) throw new Error(`Could not download “${song.title}”.`)
          const blob = await response.blob()
          if (blob.size === 0) throw new Error(`“${song.title}” came back empty.`)
          await saveOfflineSong(song, blob, scope, ticket.gainDb)
          saved.push(song)
        } catch (cause) {
          failure ??= controller.signal.aborted
            ? 'The download was cancelled.'
            : cause instanceof Error ? cause.message : 'Could not download this playlist.'
          controller.abort()
        } finally {
          done += 1
          setProgress({ playlistId, done, total: unique.length })
        }
      }
    }

    // Two lanes keep a big playlist moving without flooding a home server.
    await Promise.all([lane(), lane()])
    return { saved, failure }
  }, [withAccessToken])

  const download = useCallback(async (playlist: PlaylistDetails) => {
    if (!tokens) {
      setError('Sign in to download a playlist.')
      return
    }
    if (busyRef.current) return
    if (playlist.songs.length === 0) {
      setError('This playlist is empty.')
      return
    }

    busyRef.current = true
    setError('')
    const controller = new AbortController()
    abortRef.current = controller
    const scope: OfflineScope = { account: tokens.userId, server: currentServerKey() }

    const { saved, failure } = await downloadSongs(playlist.id, playlist.songs, controller, scope)
    const stillSameAccount = tokensRef.current?.userId === scope.account
      && currentServerKey() === scope.server

    if (failure || !stillSameAccount) {
      // Roll back with the scope the download started under: the signed-in
      // account may already be someone else by now.
      await Promise.all(saved.map((song) => deleteOfflineSong(song.id, scope)))
    } else {
      saveOfflinePlaylist(playlist, playlist.songs)
    }

    busyRef.current = false
    abortRef.current = null
    setProgress(null)
    refresh()
    if (failure) setError(failure)
  }, [tokens, downloadSongs, refresh])

  /**
   * Brings one downloaded playlist up to date. Returns false when a track could
   * not be saved, so the caller can report it without dropping the old copy.
   */
  const syncRecord = useCallback(async (record: OfflinePlaylist): Promise<boolean> => {
    const active = tokensRef.current
    if (!active) return false
    const scope: OfflineScope = { account: active.userId, server: currentServerKey() }
    let details: PlaylistDetails
    try {
      details = await withAccessToken((accessToken) => getPlaylist(accessToken, record.id))
    } catch {
      // Removed on the server or unreachable: keep the offline copy as it is.
      return true
    }
    if (details.songs.length === 0) return true
    if (tokensRef.current?.userId !== scope.account || currentServerKey() !== scope.server) {
      return false
    }

    const localIds = new Set(record.songs.map((song) => song.id))
    const serverIds = new Set(details.songs.map((song) => song.id))
    const sameSongs = localIds.size === serverIds.size
      && [...localIds].every((id) => serverIds.has(id))

    if (!sameSongs) {
      const missing = details.songs.filter((song) => !isSongDownloaded(song.id))
      if (missing.length > 0) {
        const controller = new AbortController()
        abortRef.current = controller
        const { saved, failure } = await downloadSongs(details.id, missing, controller, scope)
        abortRef.current = null
        const stillSameAccount = tokensRef.current?.userId === scope.account
          && currentServerKey() === scope.server
        if (failure || !stillSameAccount) {
          await Promise.all(saved.map((song) => deleteOfflineSong(song.id, scope)))
          if (failure) setError(failure)
          return false
        }
      }
    }

    if (tokensRef.current?.userId !== scope.account || currentServerKey() !== scope.server) {
      return false
    }

    const orphaned = updateOfflinePlaylist(details, details.songs)
    await deleteOfflineSongs(orphaned, scope)
    return true
  }, [withAccessToken, downloadSongs])

  /**
   * Brings every playlist downloaded on this device up to date: new songs are
   * downloaded, removed songs are forgotten, and a failed attempt keeps the old
   * copy intact. Throttled so a quick tab switch does not re-query the server.
   */
  const sync = useCallback(async () => {
    if (!tokens || busyRef.current) return
    const now = Date.now()
    if (now - lastSyncRef.current < AUTO_SYNC_INTERVAL_MS) return
    const records = getOfflinePlaylists()
    if (records.length === 0) return

    lastSyncRef.current = now
    busyRef.current = true
    setError('')

    try {
      for (const record of records) {
        await syncRecord(record)
      }
    } finally {
      busyRef.current = false
      abortRef.current = null
      setProgress(null)
      refresh()
    }
  }, [tokens, syncRecord, refresh])

  /**
   * Pulls in the tracks a playlist gained since it was saved, right away. Called
   * after a song is added to a playlist that lives on this device; the periodic
   * sync still catches changes made from another device.
   */
  const syncPlaylist = useCallback(async (playlistId: string) => {
    if (!tokens || busyRef.current) return
    const record = getOfflinePlaylist(playlistId)
    if (!record) return

    busyRef.current = true
    setError('')
    try {
      await syncRecord(record)
    } finally {
      busyRef.current = false
      abortRef.current = null
      setProgress(null)
      refresh()
    }
  }, [tokens, syncRecord, refresh])

  useEffect(() => {
    if (!tokens) return
    // Scheduled so the first sync does not set state synchronously while the
    // effect is still running.
    const initial = window.setTimeout(() => void sync(), 0)
    const onVisible = () => {
      if (document.visibilityState === 'visible') void sync()
    }
    document.addEventListener('visibilitychange', onVisible)
    window.addEventListener('focus', onVisible)
    return () => {
      window.clearTimeout(initial)
      document.removeEventListener('visibilitychange', onVisible)
      window.removeEventListener('focus', onVisible)
    }
  }, [tokens, sync])

  const remove = useCallback(async (playlistId: string) => {
    setError('')
    await removeOfflinePlaylist(playlistId)
    refresh()
  }, [refresh])

  return {
    playlistIds,
    progress,
    error,
    clearError: () => setError(''),
    download,
    sync,
    syncPlaylist,
    remove,
    refresh,
    isDownloading: (playlistId: string) => progress?.playlistId === playlistId,
  }
}
