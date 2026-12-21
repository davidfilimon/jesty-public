import type { IconName } from './Icon'

/** Distinct icon per computed smart playlist, so the rail stays readable. */
export function smartPlaylistIcon(id: string): IconName {
  switch (id) {
    case 'recently-added':
      return 'sparkles'
    case 'recently-played':
      return 'clock'
    case 'on-repeat':
      return 'repeat'
    case 'forgotten-favourites':
      return 'heart'
    case 'top-rated':
      return 'star'
    case 'never-played':
      return 'eyeOff'
    case 'custom':
      return 'pencil'
    default:
      return 'refresh'
  }
}
