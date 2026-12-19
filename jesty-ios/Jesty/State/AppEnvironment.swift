import Foundation

/// The stores shared by the SwiftUI shell and the CarPlay scene. One process
/// owns one player, so CarPlay commands must drive the same objects the phone
/// UI uses instead of creating a second playback stack.
@MainActor
final class AppEnvironment {
    static let shared = AppEnvironment()

    let session = Session()
    let library = LibraryStore()
    let player = PlayerModel()
    let home = HomeStore()
    let metadata = MetadataStore()
    let offline = OfflineStore()
    let pendingPlays = PendingPlayStore()
    let party = PartyStore()
    let similar = SimilarStore()
    let messages = MessagesStore()
    let friends = FriendsStore()
    let share = ShareCoordinator()

    private init() {}
}

/// Adds http:// when the user types a bare server address (host or host:port).
/// Addresses that already carry a scheme are kept as typed.
func normalizeServerAddress(_ raw: String) -> String {
    var trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
    while trimmed.hasSuffix("/") {
        trimmed.removeLast()
    }
    guard !trimmed.isEmpty else { return "" }
    if !trimmed.contains("://") {
        trimmed = "http://" + trimmed
    }
    return trimmed
}

/// Excludes a cache folder from iCloud backups: library/Home/player state can be
/// rebuilt from the server and must not inflate the user's device backup.
func excludeFromBackup(_ url: URL) {
    var target = url
    var values = URLResourceValues()
    values.isExcludedFromBackup = true
    try? target.setResourceValues(values)
}

/// Resolves a server stream address and only accepts http(s) with a host.
func resolvedStreamURL(_ raw: String?, base: URL) -> URL? {
    guard let raw,
          let resolved = URL(
              string: raw.trimmingCharacters(in: .whitespacesAndNewlines),
              relativeTo: base
          )?.absoluteURL,
          let scheme = resolved.scheme?.lowercased(),
          scheme == "http" || scheme == "https",
          resolved.host != nil else {
        return nil
    }
    return resolved
}

/// Only http(s) URLs may be opened from album/artist/release links.
func validatedWebURL(_ raw: String?) -> URL? {
    guard let raw, let url = URL(string: raw), let scheme = url.scheme?.lowercased(),
          scheme == "http" || scheme == "https" else {
        return nil
    }
    return url
}
