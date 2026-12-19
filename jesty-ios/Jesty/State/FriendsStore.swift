import Foundation

@MainActor
final class FriendsStore: ObservableObject {
    @Published private(set) var users: [ActivityUser] = []
    @Published private(set) var isLoading = false
    @Published private(set) var errorMessage: String?
    @Published private(set) var revision = 0

    private var generation = 0

    /// Clears the account-scoped friends list, used on sign-out.
    func reset() {
        generation &+= 1
        users = []
        isLoading = false
        errorMessage = nil
    }

    func load(session: Session) async {
        guard session.tokens != nil else {
            return
        }

        let current = generation
        if users.isEmpty {
            isLoading = true
        }
        do {
            let result = try await session.authorized { api, token in
                try await api.activity(token: token)
            }
            guard current == generation else { return }
            users = result.sorted { left, right in
                let leftListening = left.songTitle != nil
                let rightListening = right.songTitle != nil
                if leftListening != rightListening {
                    return leftListening
                }
                return left.username.localizedCaseInsensitiveCompare(right.username) == .orderedAscending
            }
            revision += 1
            errorMessage = nil
        } catch {
            guard current == generation else { return }
            if users.isEmpty {
                errorMessage = error.localizedDescription
            }
        }
        if current == generation {
            isLoading = false
        }
    }
}
