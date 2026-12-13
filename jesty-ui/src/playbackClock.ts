type Listener = (time: number) => void

const listeners = new Set<Listener>()

/**
 * Tiny clock for the pieces of UI that need the playback position but must not
 * re-render the whole library on every timeupdate (currently the lyrics).
 */
export function reportPlaybackTime(time: number): void {
  for (const listener of listeners) listener(time)
}

export function subscribePlaybackTime(listener: Listener): () => void {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}
