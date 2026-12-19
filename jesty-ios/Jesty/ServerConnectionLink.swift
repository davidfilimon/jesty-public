import Foundation

/// The link a server shows as a QR code: `jesty://connect?url=…&invite=…`.
/// A plain http(s) address is accepted too, so a QR that only holds the address
/// still works.
struct ServerConnectionLink: Equatable {
    let serverURL: String
    let inviteCode: String?

    static func parse(_ raw: String) -> ServerConnectionLink? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty,
              let url = URL(string: trimmed),
              let scheme = url.scheme?.lowercased() else {
            return nil
        }

        if scheme == "jesty" {
            guard url.host?.lowercased() == "connect" else {
                return nil
            }
            let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []
            guard let server = items.first(where: { $0.name == "url" })?.value?
                .trimmingCharacters(in: .whitespacesAndNewlines),
                  isValidServerURL(server) else {
                return nil
            }

            let invite = items.first(where: { $0.name == "invite" })?.value
            return ServerConnectionLink(
                serverURL: server,
                inviteCode: invite?.isEmpty == false ? invite : nil
            )
        }

        if let host = url.host, !host.isEmpty, isValidServerURL(trimmed) {
            return ServerConnectionLink(serverURL: trimmed, inviteCode: nil)
        }

        return nil
    }

    private static func isValidServerURL(_ raw: String) -> Bool {
        guard let url = URL(string: raw),
              let scheme = url.scheme?.lowercased(),
              scheme == "http" || scheme == "https",
              let host = url.host,
              !host.isEmpty else {
            return false
        }
        return true
    }
}
