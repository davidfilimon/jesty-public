import { useEffect, useMemo, useRef, useState } from 'react'
import { getSongLyrics, type Song, type SongLyrics } from './api'
import { parseLrc } from './lrc'
import { subscribePlaybackTime } from './playbackClock'

export function Lyrics({ song, accessToken }: { song: Song; accessToken: string }) {
  const [lyrics, setLyrics] = useState<SongLyrics | null>(null)
  const [loading, setLoading] = useState(true)
  const [activeIndex, setActiveIndex] = useState(-1)
  const activeLineRef = useRef<HTMLParagraphElement>(null)

  useEffect(() => {
    const controller = new AbortController()
    let active = true

    void getSongLyrics(accessToken, song.id, controller.signal)
      .then((result) => {
        if (!active) return
        setLyrics(result)
        setLoading(false)
      })
      .catch((error: unknown) => {
        if (!active) return
        console.error(`Could not load lyrics for "${song.title}".`, error)
        setLoading(false)
      })

    return () => {
      active = false
      controller.abort()
    }
  }, [accessToken, song.id, song.title])

  const syncedLines = useMemo(
    () => (lyrics?.syncedLyrics ? parseLrc(lyrics.syncedLyrics) : []),
    [lyrics],
  )
  const plainLines = useMemo(
    () => (lyrics?.plainLyrics
      ? lyrics.plainLyrics
        .split(/\r?\n/)
        .map((line) => line.trim())
        .filter(Boolean)
      : []),
    [lyrics],
  )

  useEffect(() => {
    if (syncedLines.length === 0) return
    let lastIndex = -1
    return subscribePlaybackTime((time) => {
      let index = -1
      for (let i = 0; i < syncedLines.length; i += 1) {
        const line = syncedLines[i]
        if (!line || line.time > time + 0.2) break
        index = i
      }
      if (index !== lastIndex) {
        lastIndex = index
        setActiveIndex(index)
      }
    })
  }, [syncedLines])

  useEffect(() => {
    activeLineRef.current?.scrollIntoView?.({ block: 'center', behavior: 'smooth' })
  }, [activeIndex])

  if (loading) {
    return (
      <section className="lyrics" aria-label="Lyrics">
        <p className="lyrics__note" role="status">Loading lyrics…</p>
      </section>
    )
  }

  if (lyrics?.instrumental) {
    return (
      <section className="lyrics" aria-label="Lyrics">
        <p className="lyrics__note">Instrumental track — no lyrics.</p>
      </section>
    )
  }

  if (syncedLines.length === 0 && plainLines.length === 0) {
    return (
      <section className="lyrics" aria-label="Lyrics">
        <p className="lyrics__note">No lyrics available for this song yet.</p>
      </section>
    )
  }

  return (
    <section className="lyrics" aria-label="Lyrics">
      <div className="lyrics__scroll">
        {syncedLines.length > 0
          ? syncedLines.map((line, index) => (
            <p
              key={`${line.time}-${index}`}
              ref={index === activeIndex ? activeLineRef : undefined}
              className={`lyrics__line${index === activeIndex ? ' lyrics__line--active' : ''}`}
            >
              {line.text || '\u00a0'}
            </p>
          ))
          : plainLines.map((line, index) => (
            <p key={`${index}-${line}`} className="lyrics__line lyrics__line--plain">{line}</p>
          ))}
      </div>
      <span className="lyrics__credit">Lyrics via LRCLIB</span>
    </section>
  )
}
