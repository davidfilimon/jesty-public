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
