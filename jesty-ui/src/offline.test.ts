import { beforeEach, describe, expect, it } from 'vitest'
import { setServerUrl } from './serverUrl'
import type { PlaylistDetails, Song } from './api'
import {
  clearOfflineDownloads,
  getOfflinePlaylist,
  getOfflinePlaylists,
  getOfflineSongs,
  getOfflineSummaries,
  isSongDownloaded,
  offlinePlaylistDetails,
  offlineSongUrl,
  removeOfflinePlaylist,
  saveOfflinePlaylist,
  setOfflineAccount,
  updateOfflinePlaylist,
} from './offline'

function makeSong(id: string): Song {
  return {
    id,
    title: `Song ${id}`,
    artist: 'Someone',
    album: 'An album',
    filePath: `/music/${id}.mp3`,
    format: 'mp3',
    durationSeconds: 200,
    sizeBytes: 1024,
    modifiedAt: '2026-12-01T12:00:00Z',
    indexedAt: '2026-12-01T12:00:00Z',
  }
}

function makePlaylist(id: string, name: string, songs: Song[]): PlaylistDetails {
  return {
    id,
    name,
    createdAt: '2026-12-01T12:00:00Z',
    updatedAt: '2026-12-01T12:00:00Z',
    songCount: songs.length,
    hasCover: false,
    songs,
  }
}

describe('offline playlist store', () => {
  beforeEach(() => {
    localStorage.clear()
    setOfflineAccount('user-1')
    setServerUrl('http://127.0.0.1:5080')
  })

  it('remembers a downloaded playlist and the songs it contains', () => {
    const songs = [makeSong('song-1'), makeSong('song-2')]
    saveOfflinePlaylist(makePlaylist('playlist-1', 'Evening mix', songs), songs)

    expect(getOfflinePlaylist('playlist-1')?.name).toBe('Evening mix')
    expect(getOfflinePlaylists()).toHaveLength(1)
    expect(getOfflineSummaries()[0].songCount).toBe(2)
    expect(getOfflineSongs().map((song) => song.id).sort()).toEqual(['song-1', 'song-2'])
    expect(isSongDownloaded('song-1')).toBe(true)
    expect(isSongDownloaded('missing')).toBe(false)
  })

  it('turns a downloaded playlist into the details page', () => {
    const songs = [makeSong('song-1'), makeSong('song-2')]
    const saved = saveOfflinePlaylist(makePlaylist('playlist-1', 'Evening mix', songs), songs)

    const details = offlinePlaylistDetails(saved)

    expect(details.id).toBe('playlist-1')
    expect(details.name).toBe('Evening mix')
    expect(details.createdAt).toBe(saved.savedAt)
    expect(details.updatedAt).toBe(saved.updatedAt)
    expect(details.songCount).toBe(2)
    expect(details.songs.map((song) => song.id)).toEqual(['song-1', 'song-2'])
  })

  it('keeps downloads separate for each server', () => {
    saveOfflinePlaylist(makePlaylist('playlist-1', 'Home', [makeSong('song-1')]), [makeSong('song-1')])
    setServerUrl('https://music.example.com')
    expect(getOfflinePlaylists()).toHaveLength(0)
    expect(isSongDownloaded('song-1')).toBe(false)
  })

  it('keeps downloads separate for each account on the same server', () => {
    saveOfflinePlaylist(makePlaylist('playlist-1', 'Private', [makeSong('song-1')]), [makeSong('song-1')])
    setOfflineAccount('user-2')
    expect(getOfflinePlaylists()).toHaveLength(0)
    expect(getOfflinePlaylist('playlist-1')).toBeNull()
    expect(isSongDownloaded('song-1')).toBe(false)
    setOfflineAccount('user-1')
    expect(getOfflinePlaylist('playlist-1')?.name).toBe('Private')
  })

  it('removes a playlist and forgets its songs', async () => {
    const songs = [makeSong('song-1'), makeSong('song-2')]
    saveOfflinePlaylist(makePlaylist('playlist-1', 'Evening mix', songs), songs)

    await removeOfflinePlaylist('playlist-1')

    expect(getOfflinePlaylist('playlist-1')).toBeNull()
    expect(isSongDownloaded('song-1')).toBe(false)
  })

  it('removes every download for the current server', async () => {
    const songs = [makeSong('song-1')]
    saveOfflinePlaylist(makePlaylist('playlist-1', 'One', songs), songs)
    saveOfflinePlaylist(makePlaylist('playlist-2', 'Two', songs), songs)

    await clearOfflineDownloads()

    expect(getOfflinePlaylists()).toHaveLength(0)
  })

  it('returns no audio URL when the track was never downloaded', async () => {
    await expect(offlineSongUrl('song-1')).resolves.toBeNull()
  })

  it('updates a downloaded playlist when the server adds or removes songs', () => {
    const first = makeSong('song-1')
    const second = makeSong('song-2')
    const third = makeSong('song-3')
    const saved = saveOfflinePlaylist(
      makePlaylist('playlist-1', 'Evening mix', [first, second]),
      [first, second],
    )

    const orphaned = updateOfflinePlaylist(
      makePlaylist('playlist-1', 'Evening mix', [first, third]),
      [first, third],
    )

    // The removed track is reported so its audio can be deleted; the added one
    // is now part of the download and the saved order is preserved.
    expect(orphaned).toEqual(['song-2'])
    const record = getOfflinePlaylist('playlist-1')
    expect(record?.songs.map((song) => song.id)).toEqual(['song-1', 'song-3'])
    expect(record?.savedAt).toBe(saved.savedAt)
    expect(isSongDownloaded('song-3')).toBe(true)
  })

  it('keeps a removed track that another download still uses', () => {
    const shared = makeSong('shared')
    saveOfflinePlaylist(makePlaylist('playlist-1', 'One', [shared]), [shared])
    saveOfflinePlaylist(makePlaylist('playlist-2', 'Two', [shared]), [shared])

    const orphaned = updateOfflinePlaylist(makePlaylist('playlist-1', 'One', []), [])

    expect(orphaned).toEqual([])
    expect(isSongDownloaded('shared')).toBe(true)
  })
})
