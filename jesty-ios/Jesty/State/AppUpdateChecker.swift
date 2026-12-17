import Combine
import Foundation

struct AvailableAppUpdate {
    let version: String
    let releaseURL: URL
}

/// Discreet version check against GitHub Releases. iOS cannot install an update
/// itself; the banner points to the release page / AltStore (SideStore) source.
@MainActor
final class AppUpdateChecker: ObservableObject {
    @Published private(set) var available: AvailableAppUpdate?
    @Published private(set) var isChecking = false
    @Published private(set) var errorMessage: String?

    static let repository = "davidfilimon/jesty-public"

    /// App Review rejects apps that promote installing updates from outside the
    /// App Store (Guideline 2.5.2). Installs carrying an App Store/TestFlight
    /// receipt hide this banner; sideloaded builds (AltStore/SideStore) keep it.
    nonisolated static var isDistributionBuild: Bool {
        if let receipt = Bundle.main.appStoreReceiptURL,
           FileManager.default.fileExists(atPath: receipt.path) {
            return true
        }
        #if JESTY_APP_STORE
        return true
        #else
        return false
        #endif
    }

    private static let latestReleaseURL = URL(
        string: "https://api.github.com/repos/\(repository)/releases/latest"
    )!
    private static let lastCheckKey = "jesty.update.lastCheckAt"
    private static let checkInterval: TimeInterval = 6 * 60 * 60

    func check(force: Bool = false) async {
        guard !Self.isDistributionBuild else {
            available = nil
            return
        }
        guard !isChecking else { return }
        if !force,
           let last = UserDefaults.standard.object(forKey: Self.lastCheckKey) as? Date,
           Date().timeIntervalSince(last) < Self.checkInterval {
            return
        }
        isChecking = true
        errorMessage = nil
        defer { isChecking = false }

        var request = URLRequest(url: Self.latestReleaseURL)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue(
            "Jesty/1.0 (+https://github.com/\(Self.repository))",
            forHTTPHeaderField: "User-Agent"
        )
        do {
            let (data, response) = try await URLSession.shared.data(for: request)
            guard
                let http = response as? HTTPURLResponse,
                http.statusCode == 200
            else {
                return
            }
            let release = try JSONDecoder().decode(GitHubRelease.self, from: data)
            UserDefaults.standard.set(Date(), forKey: Self.lastCheckKey)
            let current = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0"
            if Self.isNewer(release.tagName, than: current),
               let url = URL(string: release.htmlUrl) {
                available = AvailableAppUpdate(
                    version: release.tagName.trimmingCharacters(in: CharacterSet(charactersIn: "vV")),
                    releaseURL: url
                )
            } else {
                available = nil
            }
        } catch {
            // An offline phone or GitHub rate limit must not bother the listener.
            errorMessage = nil
        }
    }

    /// Compares dotted versions, ignoring a leading `v` and pre-release suffixes.
    nonisolated static func isNewer(_ tag: String, than current: String) -> Bool {
        func parts(_ value: String) -> [Int] {
            value
                .trimmingCharacters(in: .whitespacesAndNewlines)
                .trimmingCharacters(in: CharacterSet(charactersIn: "vV"))
                .split(separator: ".")
                .map { part -> Int in
                    let digits = part.prefix { $0.isNumber }
                    return Int(digits) ?? 0
                }
        }

        let remote = parts(tag)
        let local = parts(current)
        for index in 0..<max(remote.count, local.count) {
            let left = index < remote.count ? remote[index] : 0
            let right = index < local.count ? local[index] : 0
            if left != right {
                return left > right
            }
        }
        return false
    }
}

private struct GitHubRelease: Decodable {
    let tagName: String
    let htmlUrl: String

    enum CodingKeys: String, CodingKey {
        case tagName = "tag_name"
        case htmlUrl = "html_url"
    }
}
