import Foundation

@MainActor
final class FriendsStore: ObservableObject {
    @Published private(set) var users: [ActivityUser] = []
    @Published private(set) var isLoading = false
    @Published private(set) var errorMessage: String?
    @Published private(set) var revision = 0

    func load(session: Session) async {
        guard session.tokens != nil else {
            return
        }

        if users.isEmpty {
            isLoading = true
        }
        do {
            let result = try await session.authorized { api, token in
                try await api.activity(token: token)
            }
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
            if users.isEmpty {
                errorMessage = error.localizedDescription
            }
        }
        isLoading = false
    }
}
