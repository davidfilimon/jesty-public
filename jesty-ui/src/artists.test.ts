import { describe, expect, it } from 'vitest'
import { artistNames, primaryArtist, splitArtistCredit } from './artists'

describe('artist credits', () => {
  it('keeps a band name with an ampersand whole', () => {
    expect(primaryArtist('Earth, Wind & Fire')).toBe('Earth, Wind & Fire')
    expect(primaryArtist('Crosby, Stills, Nash & Young')).toBe('Crosby, Stills, Nash & Young')
    expect(primaryArtist('Simon & Garfunkel')).toBe('Simon & Garfunkel')
  })

  it('keeps the "Name, The Something" pattern whole', () => {
    expect(primaryArtist('Tyler, The Creator')).toBe('Tyler, The Creator')
  })

  it('opens the first collaborator of a plain comma list', () => {
    expect(primaryArtist('T.I., Young Thug')).toBe('T.I.')
    expect(primaryArtist('City Lights, Soft Circuits, Neon Drift')).toBe('City Lights')
    expect(primaryArtist('Travis Scott, The Weeknd, Future')).toBe('Travis Scott')
    expect(primaryArtist('Drake, The Weeknd')).toBe('Drake')
    expect(primaryArtist('The Weeknd, Travis Scott, Florence + The Machine')).toBe('The Weeknd')
  })

  it('opens the lead artist of a feature and leaves the guest out', () => {
    expect(primaryArtist('Metro Boomin feat. The Weeknd')).toBe('Metro Boomin')
    expect(primaryArtist('A ft. B')).toBe('A')
    expect(primaryArtist('A featuring B')).toBe('A')
  })

  it('splits a feature into the names it credits', () => {
    expect(artistNames('A feat. B')).toEqual(['A', 'B'])
    expect(splitArtistCredit('A feat. B').map((part) => part.text)).toEqual(['A', ' feat. ', 'B'])
  })

  it('returns an empty string for a missing credit', () => {
    expect(primaryArtist(null)).toBe('')
    expect(primaryArtist('   ')).toBe('')
  })
})
