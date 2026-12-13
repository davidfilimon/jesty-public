import SwiftUI

/// Debounced account search shared by the Home and Library search bars. The
/// caller runs `search(query:session:)` in a `.task(id:)`, so a new keystroke
/// cancels the previous wait and only the latest answer reaches the UI.
@MainActor
final class UserSearchModel: ObservableObject {
    @Published private(set) var results: [UserSearchResult] = []
    @Published private(set) var isLoading = false

    private var generation = 0

    func search(query: String, session: Session) async {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        generation += 1
        let current = generation

        guard trimmed.count >= 2 else {
            results = []
            isLoading = false
            return
        }

        isLoading = true
        do {
            try await Task.sleep(for: .milliseconds(250))
            let found = try await session.authorized { api, token in
                try await api.searchUsers(query: trimmed, token: token)
            }
            guard current == generation else {
                return
            }
            results = found
        } catch {
            guard current == generation, !(error is CancellationError) else {
                return
            }
            results = []
        }
        if current == generation {
            isLoading = false
        }
    }

    func clear() {
        generation += 1
        results = []
        isLoading = false
    }
}

/// The account rows shown above the song results in the search screens.
struct AccountSearchSection: View {
    let results: [UserSearchResult]
    let onSelect: (UserSearchResult) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Accounts")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.muted)
                .textCase(.uppercase)
                .padding(.bottom, 4)

            ForEach(results) { account in
                Button {
                    onSelect(account)
                } label: {
                    HStack(spacing: 12) {
                        AvatarView(
                            userId: account.userId,
                            hasAvatar: account.hasAvatar,
                            size: 40,
                            isOnline: account.isOnline
                        )
                        VStack(alignment: .leading, spacing: 1) {
                            Text(account.username)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                                .lineLimit(1)
                            Text(account.role == "admin" ? "Administrator" : "Account")
                                .font(.caption)
                                .foregroundStyle(Theme.secondary)
                        }
                        Spacer(minLength: 4)
                        if account.isOnline {
                            Circle()
                                .fill(Theme.accent)
                                .frame(width: 7, height: 7)
                                .accessibilityLabel("Online")
                        }
                    }
                    .padding(.vertical, 6)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Open \(account.username)'s profile")
            }
        }
    }
}
