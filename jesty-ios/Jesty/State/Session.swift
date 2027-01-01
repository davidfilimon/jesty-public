import Foundation

struct SavedServer: Codable, Identifiable, Equatable {
    let url: String
    var name: String = ""
    var id: String { url }
    var label: String { name.isEmpty ? url : name }
}

@MainActor
final class Session: ObservableObject {
    @Published private(set) var tokens: AuthTokens?
    @Published var serverURLString: String {
        didSet {
            UserDefaults.standard.set(serverURLString, forKey: Self.serverKey)
        }
    }
    @Published private(set) var savedServers: [SavedServer] = []
    @Published var isSigningIn = false
    @Published var errorMessage: String?
    /// A pairing link opened from the camera or a message, waiting for the login
    /// form to consume it. Only used while signed out.
    @Published var pendingConnection: ServerConnectionLink?

    /// One shared refresh keeps parallel requests from rotating the refresh
    /// token twice (the second rotation would be rejected).
    private var refreshTask: Task<AuthTokens, Error>?
    /// Incremented whenever the refresh is cancelled or replaced so a finishing
    /// task never clears a newer task's handle.
    private var refreshSequence = 0

    /// Set by the tab shell so sign-out can close the current play while the
    /// access token still works.
    private weak var player: PlayerModel?

    private static let serverKey = "jesty.serverUrl"
    private static let serversKey = "jesty.savedServers"
    private static let keychainService = "com.jesty.ios.session"
    private static let keychainAccount = "tokens"

    init() {
        let saved = UserDefaults.standard.string(forKey: Self.serverKey) ?? ""
        let normalized = normalizeServerAddress(saved)
        serverURLString = normalized.isEmpty ? "http://127.0.0.1:5080" : normalized
        if let data = UserDefaults.standard.data(forKey: Self.serversKey),
           let decoded = try? JSONDecoder().decode([SavedServer].self, from: data) {
            savedServers = decoded
        }

        if let data = Keychain.load(service: Self.keychainService, account: Self.keychainAccount) {
            if let decoded = try? JestyJSON.decoder.decode(AuthTokens.self, from: data) {
                tokens = decoded
            } else if let decoded = try? JSONDecoder().decode(AuthTokens.self, from: data) {
                // Older builds stored numeric dates. Keep that user signed in and
                // rewrite the token in the current ISO format.
                tokens = decoded
                store(decoded)
            }
        }
    }

    var api: JestyAPI? {
        // Strip whitespace, add a missing scheme and trailing slashes so a pasted
        // address like "192.168.1.10:5080" or "https://host/" resolves the same.
        let trimmed = normalizeServerAddress(serverURLString)
        guard let url = URL(string: trimmed), url.scheme != nil, url.host != nil else {
            return nil
        }
        return JestyAPI(baseURL: url)
    }

    func rememberServer(_ rawURL: String, name: String? = nil) {
        let url = normalizeServerAddress(rawURL)
        guard !url.isEmpty else { return }
        let trimmedName = name?.trimmingCharacters(in: .whitespacesAndNewlines)
        if let index = savedServers.firstIndex(where: { $0.url.caseInsensitiveCompare(url) == .orderedSame }) {
            if let trimmedName {
                savedServers[index].name = trimmedName
            }
        } else {
            savedServers.insert(SavedServer(url: url, name: trimmedName ?? ""), at: 0)
        }
        persistSavedServers()
    }

    func renameServer(_ url: String, name: String) {
        guard let index = savedServers.firstIndex(where: { $0.url == url }) else { return }
        savedServers[index].name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        persistSavedServers()
    }

    func removeServer(_ url: String) {
        savedServers.removeAll { $0.url == url }
        persistSavedServers()
    }

    func selectServer(_ url: String) {
        serverURLString = normalizeServerAddress(url)
    }

    /// Checks that a typed address is a reachable Jesty server before it is saved.
    /// A bare host or host:port gets http:// automatically.
    func isReachableServer(_ rawURL: String) async -> Bool {
        let trimmed = normalizeServerAddress(rawURL)
        guard !trimmed.isEmpty,
              let url = URL(string: trimmed),
              let scheme = url.scheme?.lowercased(),
              (scheme == "http" || scheme == "https"),
              url.host != nil else {
            return false
        }
        return await JestyAPI(baseURL: url).health()
    }

    private func persistSavedServers() {
        if let data = try? JSONEncoder().encode(savedServers) {
            UserDefaults.standard.set(data, forKey: Self.serversKey)
        }
    }

    func signIn(username: String, password: String) async {
        guard let api else {
            errorMessage = "Enter a valid server address, for example http://127.0.0.1:5080."
            return
        }

        isSigningIn = true
        errorMessage = nil
        defer { isSigningIn = false }

        do {
            let tokens = try await api.login(username: username, password: password)
            cancelRefresh()
            store(tokens)
        } catch let error as APIError {
            if case .http(401, _) = error {
                errorMessage = "Invalid username or password."
            } else {
                errorMessage = error.localizedDescription
            }
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func createAccount(
        username: String,
        email: String,
        password: String,
        inviteCode: String
    ) async {
        guard let api else {
            errorMessage = "Enter a valid server address, for example http://127.0.0.1:5080."
            return
        }

        isSigningIn = true
        errorMessage = nil
        defer { isSigningIn = false }

        do {
            let tokens = try await api.register(
                username: username,
                email: email,
                password: password,
                inviteCode: inviteCode
            )
            cancelRefresh()
            store(tokens)
        } catch let error as APIError {
            if case .http(409, _) = error {
                errorMessage = "That username or email is already registered."
            } else {
                errorMessage = error.localizedDescription
            }
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func attachPlayer(_ player: PlayerModel) {
        self.player = player
    }

    /// Deletes the signed-in account and everything it owns on the server, then
    /// clears the local session so the app returns to the sign-in screen.
    func deleteAccount() async throws {
        await player?.flushActivePlay()
        try await authorized { api, token in
            try await api.deleteAccount(token: token)
        }
        // Remove the downloads while the store still points at this account;
        // the sign-out observer deactivates it right after the tokens are gone.
        AppEnvironment.shared.offline.removeAll()
        cancelRefresh()
        forgetTokens()
    }

    /// Changes the account password. The server signs every other session out
    /// and returns fresh tokens for this device, which are stored so this phone
    /// stays signed in.
    func changePassword(currentPassword: String, newPassword: String) async throws {
        guard let api, let current = tokens else {
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }
        let (updated, refreshTokenUsed) = try await authorized(for: current.userId) { api, token in
            // authorized may have rotated the pair before running the request.
            let used = tokens?.refreshToken ?? current.refreshToken
            let rotated = try await api.changeAccountPassword(
                currentPassword: currentPassword,
                newPassword: newPassword,
                token: token
            )
            return (rotated, used)
        }
        guard let latest = tokens, latest.userId == updated.userId else {
            // Signed out or switched account while the request was in flight.
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }
        // A concurrent refresh may already have stored this exact pair; keep it.
        if latest.refreshToken == updated.refreshToken {
            return
        }
        guard latest.refreshToken == refreshTokenUsed else {
            return
        }
        store(updated)
    }

    func signOut() async {
        // Close the listening-log row before the tokens are cleared.
        await player?.flushActivePlay()
        // Stop pushing new releases to a phone that is leaving this account.
        await PushRegistration.shared.unregister(session: self)
        let api = self.api
        let refreshToken = tokens?.refreshToken
        cancelRefresh()
        // Drop the local session first, so a slow or failed revoke cannot keep the
        // user signed in (sign-out must always succeed locally).
        forgetTokens()
        // Then revoke the refresh token on the server so a stolen copy is useless.
        if let api, let refreshToken {
            try? await api.logout(refreshToken: refreshToken)
        }
    }

    /// Runs an authenticated call, refreshing the access token once on a 401.
    func authorized<T>(for userId: UUID? = nil, _ action: (JestyAPI, String) async throws -> T) async throws -> T {
        guard let api, let current = tokens else {
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }
        if let userId, current.userId != userId {
            // The caller belongs to an account that signed out or was replaced;
            // never run its work with the newly signed-in account's token.
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }

        do {
            return try await action(api, current.accessToken)
        } catch let error as APIError {
            guard case .http(401, _) = error else {
                throw error
            }
            let refreshed = try await refreshedTokens(
                api: api,
                usedAccessToken: current.accessToken,
                userId: current.userId
            )
            return try await action(api, refreshed.accessToken)
        }
    }

    private func refreshedTokens(
        api: JestyAPI,
        usedAccessToken: String,
        userId: UUID
    ) async throws -> AuthTokens {
        // A refresh that started before sign-out or an account switch must never
        // hand the old account's tokens to the new session or vice versa.
        guard let latest = tokens, latest.userId == userId else {
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }
        // Another request already refreshed while this one was in flight. Reusing
        // its access token avoids rotating the refresh token a second time and
        // replaying a token the server has already replaced.
        if latest.accessToken != usedAccessToken {
            return latest
        }

        if let refreshTask {
            let refreshed = try await refreshTask.value
            guard refreshed.userId == userId, tokens?.userId == userId else {
                throw APIError.http(status: 401, message: "Sign in to continue.")
            }
            return refreshed
        }

        guard let current = tokens, current.userId == userId else {
            throw APIError.http(status: 401, message: "Sign in to continue.")
        }
        let refreshToken = current.refreshToken
        let sequence = refreshSequence + 1
        refreshSequence = sequence
        let task = Task { try await api.refresh(refreshToken) }
        refreshTask = task
        defer {
            if refreshSequence == sequence {
                refreshTask = nil
            }
        }

        do {
            let refreshed = try await task.value
            guard !task.isCancelled else {
                throw CancellationError()
            }
            // Sign-out or another sign-in happened while the refresh was running.
            guard tokens?.userId == userId, tokens?.refreshToken == refreshToken else {
                throw APIError.http(status: 401, message: "Sign in to continue.")
            }
            store(refreshed)
            return refreshed
        } catch {
            // The refresh token itself was rejected: the session is gone, not
            // merely offline, so drop the dead tokens instead of retrying forever.
            // Only the account whose token was rejected may be signed out here.
            if case APIError.http(let status, _) = error, status == 401,
               tokens?.userId == userId, tokens?.refreshToken == refreshToken {
                forgetTokens()
            }
            throw error
        }
    }

    private func cancelRefresh() {
        refreshSequence += 1
        refreshTask?.cancel()
        refreshTask = nil
    }

    private func forgetTokens() {
        cancelRefresh()
        tokens = nil
        pendingConnection = nil
        Keychain.delete(service: Self.keychainService, account: Self.keychainAccount)
        // Drop HTTP caches and cookies that may contain authenticated responses,
        // covers or the server's connect QR code.
        URLCache.shared.removeAllCachedResponses()
        HTTPCookieStorage.shared.removeCookies(since: Date(timeIntervalSince1970: 0))
        PushRegistration.shared.clearPendingState()
    }

    private func store(_ newTokens: AuthTokens) {
        tokens = newTokens
        pendingConnection = nil
        if let data = try? JestyJSON.encoder.encode(newTokens) {
            Keychain.save(data, service: Self.keychainService, account: Self.keychainAccount)
        }
    }
}
