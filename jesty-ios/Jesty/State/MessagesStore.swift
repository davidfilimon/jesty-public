import Combine
import Foundation

/// Shared state for the Messages feature: the conversation list and the unread
/// counts that badge the Friends tab and its rows.
@MainActor
final class MessagesStore: ObservableObject {
    @Published private(set) var threads: [MessageThread] = []
    @Published private(set) var unreadByUser: [UUID: Int] = [:]
    @Published private(set) var unreadTotal = 0
    @Published private(set) var isLoading = false
    @Published private(set) var errorMessage: String?

    private var generation = 0

    /// Clears account-scoped threads and unread counts, used on sign-out.
    func reset() {
        generation &+= 1
        threads = []
        unreadByUser = [:]
        unreadTotal = 0
        isLoading = false
        errorMessage = nil
    }

    func load(session: Session) async {
        guard session.tokens != nil else {
            return
        }

        let current = generation
        if threads.isEmpty {
            isLoading = true
        }
        do {
            let rows = try await session.authorized { api, token in
                try await api.messageThreads(token: token)
            }
            guard current == generation else { return }
            threads = rows
            var unread: [UUID: Int] = [:]
            for row in rows where row.unreadCount > 0 {
                unread[row.person.userId] = row.unreadCount
            }
            unreadByUser = unread
            unreadTotal = unread.values.reduce(0, +)
            errorMessage = nil
        } catch {
            guard current == generation else { return }
            if threads.isEmpty {
                errorMessage = error.localizedDescription
            }
        }
        if current == generation {
            isLoading = false
        }
    }

    func unreadCount(for userId: UUID) -> Int {
        unreadByUser[userId] ?? 0
    }
}
