import Foundation

/// Distinct SF Symbol per computed smart playlist so Home and Playlists stay
/// readable at a glance.
func smartPlaylistSymbol(_ id: String) -> String {
    switch id {
    case "recently-added":
        return "sparkles"
    case "recently-played":
        return "clock"
    case "on-repeat":
        return "repeat"
    case "forgotten-favourites":
        return "heart"
    case "top-rated":
        return "star.fill"
    case "never-played":
        return "eye.slash"
    default:
        return "music.note.list"
    }
}
