import Foundation

/// The link a server shows as a QR code: `jesty://connect?url=…&invite=…`.
/// A plain http(s) address is accepted too, so a QR that only holds the address
/// still works.
struct ServerConnectionLink: Equatable {
    let serverURL: String
    let inviteCode: String?

    static func parse(_ raw: String) -> ServerConnectionLink? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let url = URL(string: trimmed) else {
            return nil
        }

        if url.scheme == "jesty" {
            let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []
            guard let server = items.first(where: { $0.name == "url" })?.value,
                  !server.isEmpty else {
                return nil
            }

            let invite = items.first(where: { $0.name == "invite" })?.value
            return ServerConnectionLink(
                serverURL: server,
                inviteCode: invite?.isEmpty == false ? invite : nil
            )
        }

        if url.scheme == "http" || url.scheme == "https", url.host != nil {
            return ServerConnectionLink(serverURL: trimmed, inviteCode: nil)
        }

        return nil
    }
}
