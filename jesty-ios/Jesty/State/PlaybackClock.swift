import Foundation

/// Playback position/duration live in their own observable object so only the
/// timeline and the lyrics re-render while a song plays.
@MainActor
final class PlaybackClock: ObservableObject {
    @Published var position: Double = 0
    @Published var duration: Double = 0
}
