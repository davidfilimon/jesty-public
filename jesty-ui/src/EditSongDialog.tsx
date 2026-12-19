import { useEffect, useState, type FormEvent } from 'react'
import type { Song, SongEdit } from './api'
import { Icon } from './Icon'

const maxLength = 300

export function EditSongDialog({
  song,
  albums,
  onSave,
  onClose,
}: {
  song: Song
  /** Existing album names offered as suggestions so near-duplicates are not created. */
  albums: string[]
  onSave: (edit: SongEdit) => Promise<void>
  onClose: () => void
}) {
  const [title, setTitle] = useState(song.title)
  const [artist, setArtist] = useState(song.artist ?? '')
  const [album, setAlbum] = useState(song.album ?? '')
  const [genre, setGenre] = useState(song.genre ?? '')
  const [year, setYear] = useState(song.year?.toString() ?? '')
  const [country, setCountry] = useState(song.country ?? '')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape' && !saving) onClose()
    }
    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [saving, onClose])

  const edit: SongEdit = {
    title: title.trim(),
    artist: artist.trim() || null,
    album: album.trim() || null,
    genre: genre.trim() || null,
    year: year.trim() ? Number(year) : null,
    country: country.trim() ? country.trim().toUpperCase() : null,
  }
  const unchanged = edit.title === song.title
    && edit.artist === (song.artist || null)
    && edit.album === (song.album || null)
    && edit.genre === (song.genre || null)
    && edit.year === (song.year ?? null)
    && edit.country === (song.country?.toUpperCase() || null)
  const yearInvalid = typeof edit.year === 'number'
    && (!Number.isInteger(edit.year) || edit.year < 1 || edit.year > 3000)
  const countryInvalid = Boolean(edit.country) && !/^[A-Z]{2}$/.test(edit.country ?? '')

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving || unchanged || !edit.title) return
    setSaving(true)
    setError('')
    try {
      await onSave(edit)
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'Could not save this song.')
      setSaving(false)
    }
  }

  return (
    <div
      className="dialog-scrim"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !saving) onClose()
      }}
    >
      <form
        className="dialog edit-song-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="edit-song-dialog-title"
        onSubmit={(event) => void submit(event)}
      >
        <header className="dialog__header">
          <h2 id="edit-song-dialog-title">Edit song</h2>
          <button
            className="icon-button"
            type="button"
            disabled={saving}
            onClick={onClose}
            aria-label="Close edit dialog"
          >
            <Icon name="close" size={16} />
          </button>
        </header>
        <label htmlFor="edit-song-title">Title</label>
        <input
          autoFocus
          id="edit-song-title"
          maxLength={maxLength}
          onChange={(event) => setTitle(event.target.value)}
          required
          value={title}
        />
        <label htmlFor="edit-song-artist">Artist</label>
        <input
          id="edit-song-artist"
          maxLength={maxLength}
          onChange={(event) => setArtist(event.target.value)}
          value={artist}
        />
        <label htmlFor="edit-song-album">Album</label>
        <input
          id="edit-song-album"
          list="edit-song-albums"
          maxLength={maxLength}
          onChange={(event) => setAlbum(event.target.value)}
          value={album}
        />
        <datalist id="edit-song-albums">
          {albums.map((name) => (
            <option key={name} value={name} />
          ))}
        </datalist>
        <label htmlFor="edit-song-genre">Genre</label>
        <input
          id="edit-song-genre"
          maxLength={100}
          onChange={(event) => setGenre(event.target.value)}
          placeholder="Romanian trap, hip-hop…"
          value={genre}
        />
        <label htmlFor="edit-song-year">Year</label>
        <input
          id="edit-song-year"
          max={3000}
          min={1}
          onChange={(event) => setYear(event.target.value)}
          placeholder="2024"
          type="number"
          value={year}
        />
        <label htmlFor="edit-song-country">Origin country (optional)</label>
        <input
          id="edit-song-country"
          maxLength={16}
          onChange={(event) => setCountry(event.target.value)}
          placeholder="RO, US, MD…"
          value={country}
        />
        {yearInvalid && <p className="dialog__error" role="alert">Year must be between 1 and 3000.</p>}
        {countryInvalid && (
          <p className="dialog__error" role="alert">Use a two-letter country code such as RO.</p>
        )}
        {error && <p className="dialog__error" role="alert">{error}</p>}
        <footer className="dialog__footer">
          <button
            className="primary-button"
            disabled={saving || unchanged || !edit.title || yearInvalid || countryInvalid}
            type="submit"
          >
            {saving ? 'Saving…' : 'Save'}
          </button>
        </footer>
      </form>
    </div>
  )
}
