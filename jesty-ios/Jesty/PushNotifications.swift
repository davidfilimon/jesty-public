import SwiftUI
import UserNotifications

extension Notification.Name {
    /// Posted when a push is tapped so Home can open the releases sheet.
    static let jestyOpenReleases = Notification.Name("jesty.openReleases")
    /// Posted when a message push is tapped so the app opens that chat.
    static let jestyOpenMessage = Notification.Name("jesty.openMessage")
}

/// Holds this phone's APNs token and hands it to the server for the signed-in
/// account. The token survives relaunches; re-registering moves it to whoever is
/// signed in now, which is what a shared phone needs.
@MainActor
final class PushRegistration: ObservableObject {
    static let shared = PushRegistration()

    /// A tapped message notification: the sender to open a chat with.
    struct PendingChat: Identifiable, Equatable {
        let userId: UUID
        let username: String
        var id: String { userId.uuidString }
    }

    @Published private(set) var deviceToken: String?
    @Published private(set) var pendingChat: PendingChat?

    private let tokenKey = "jesty.apns.token"
    private let opensReleasesKey = "jesty.openReleasesAfterLaunch"
    private let openChatUserIdKey = "jesty.openChatUserId"
    private let openChatUsernameKey = "jesty.openChatUsername"
    private var registeredKey: String?

    private init() {
        deviceToken = UserDefaults.standard.string(forKey: tokenKey)
        if let raw = UserDefaults.standard.string(forKey: openChatUserIdKey),
           let id = UUID(uuidString: raw),
           let username = UserDefaults.standard.string(forKey: openChatUsernameKey) {
            pendingChat = PendingChat(userId: id, username: username)
        }
    }

    /// Records the sender of a tapped message push so the UI opens that chat,
    /// even after a cold launch.
    func openChat(userId: UUID, username: String) {
        pendingChat = PendingChat(userId: userId, username: username)
        UserDefaults.standard.set(userId.uuidString, forKey: openChatUserIdKey)
        UserDefaults.standard.set(username, forKey: openChatUsernameKey)
    }

    /// Returns and clears the pending chat once a screen has opened it.
    func consumeChat() -> PendingChat? {
        let chat = pendingChat
        pendingChat = nil
        UserDefaults.standard.removeObject(forKey: openChatUserIdKey)
        UserDefaults.standard.removeObject(forKey: openChatUsernameKey)
        return chat
    }

    /// Drops a pending chat/releases target on sign-out so the next account
    /// never inherits what the previous listener tapped.
    func clearPendingState() {
        pendingChat = nil
        opensReleasesAfterLaunch = false
        UserDefaults.standard.removeObject(forKey: openChatUserIdKey)
        UserDefaults.standard.removeObject(forKey: openChatUsernameKey)
        UserDefaults.standard.removeObject(forKey: opensReleasesKey)
    }

    /// Called from the app delegate once APNs issues the token.
    func store(_ token: String) {
        guard token != deviceToken else { return }
        deviceToken = token
        UserDefaults.standard.set(token, forKey: tokenKey)
        registeredKey = nil
    }

    /// Asks for permission once, then lets iOS register with APNs.
    func requestAuthorization() async {
        let center = UNUserNotificationCenter.current()
        let settings = await center.notificationSettings()
        switch settings.authorizationStatus {
        case .notDetermined:
            let granted = (try? await center.requestAuthorization(
                options: [.alert, .sound, .badge]
            )) ?? false
            if granted {
                UIApplication.shared.registerForRemoteNotifications()
            }
        case .authorized, .provisional, .ephemeral:
            UIApplication.shared.registerForRemoteNotifications()
        default:
            break
        }
    }

    /// Sends the token to the server for the current account. Idempotent: the
    /// same token for the same account is only sent once per launch.
    func register(session: Session) async {
        guard let deviceToken, let tokens = session.tokens else { return }

        let key = "\(tokens.userId.uuidString)|\(session.serverURLString)|\(deviceToken)"
        guard registeredKey != key else { return }

        do {
            try await session.authorized { api, accessToken in
                try await api.registerPushDevice(deviceToken: deviceToken, token: accessToken)
            }
            registeredKey = key
        } catch {
            // A failed registration must not disturb playback; the next foreground
            // retries.
        }
    }

    /// Removes this phone from the account being signed out.
    func unregister(session: Session) async {
        guard let deviceToken else { return }
        registeredKey = nil
        try? await session.authorized { api, accessToken in
            try await api.unregisterPushDevice(deviceToken: deviceToken, token: accessToken)
        }
    }

    /// Set by a tapped push so Home opens the sheet once it appears.
    var opensReleasesAfterLaunch: Bool {
        get { UserDefaults.standard.bool(forKey: opensReleasesKey) }
        set { UserDefaults.standard.set(newValue, forKey: opensReleasesKey) }
    }
}

/// SwiftUI needs the delegate for the APNs callbacks and for the notification tap.
final class JestyAppDelegate: NSObject, UIApplicationDelegate, UNUserNotificationCenterDelegate {
    func application(
        _ application: UIApplication,
        didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil
    ) -> Bool {
        UNUserNotificationCenter.current().delegate = self
        return true
    }

    func application(
        _ application: UIApplication,
        didRegisterForRemoteNotificationsWithDeviceToken deviceToken: Data
    ) {
        let token = deviceToken.map { String(format: "%02x", $0) }.joined()
        Task { @MainActor in
            PushRegistration.shared.store(token)
        }
    }

    func application(
        _ application: UIApplication,
        didFailToRegisterForRemoteNotificationsWithError error: Error
    ) {
        // The simulator and unsigned builds cannot register; the bell still works.
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        [.banner, .sound, .list]
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse
    ) async {
        await MainActor.run {
            let info = response.notification.request.content.userInfo
            let jesty = info["jesty"] as? [String: Any]
            if (jesty?["kind"] as? String) == "message",
               let raw = jesty?["userId"] as? String,
               let userId = UUID(uuidString: raw) {
                let username = jesty?["username"] as? String ?? "A friend"
                PushRegistration.shared.openChat(userId: userId, username: username)
                NotificationCenter.default.post(name: .jestyOpenMessage, object: nil)
            } else {
                PushRegistration.shared.opensReleasesAfterLaunch = true
                NotificationCenter.default.post(name: .jestyOpenReleases, object: nil)
            }
        }
    }
}
