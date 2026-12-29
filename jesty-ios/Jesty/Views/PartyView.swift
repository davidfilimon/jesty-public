import SwiftUI
import UIKit

/// Host or join a listening party. While a party is active this becomes the
/// status sheet: the code to share, who is listening, and the songs guests asked
/// the host to add.
struct PartyView: View {
    @EnvironmentObject private var party: PartyStore
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var library: LibraryStore
    @Environment(\.dismiss) private var dismiss

    @State private var code = ""
    @State private var copied = false
    @State private var copyTask: Task<Void, Never>?

    private var currentUserId: UUID? {
        session.tokens?.userId
    }

    private var subtitle: String {
        guard let state = party.party else {
            return "Two or more people, one queue, the same moment."
        }
        return party.isHost
            ? "You choose the music; everyone follows your player."
            : "Following \(state.hostUsername)."
    }

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            VStack(spacing: 0) {
                JestySheetHeader(title: "Listening party", subtitle: subtitle) {
                    dismiss()
                }

                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 20) {
                        if let state = party.party {
                            activeContent(state)
                        } else {
                            setupContent
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.top, 8)
                    .padding(.bottom, 28)
                }
            }
        }
        .presentationDetents([.large])
        .presentationDragIndicator(.hidden)
        .onDisappear {
            copyTask?.cancel()
        }
    }

    // MARK: - Setup

    private var setupContent: some View {
        VStack(alignment: .leading, spacing: 16) {
            optionCard(
                icon: "play.circle.fill",
                title: "Host a party",
                message: "You pick the songs. Friends join with a code and follow your player.",
                accent: true
            ) {
                JestyPillButton(
                    title: party.busy ? "Starting…" : "Start a party",
                    systemImage: "plus",
                    busy: party.busy
                ) {
                    Task { await party.host() }
                }
                .frame(maxWidth: .infinity)
            }

            optionCard(
                icon: "person.2.fill",
                title: "Join a party",
                message: "Enter the code a friend shared with you."
            ) {
                VStack(alignment: .leading, spacing: 12) {
                    TextField("ABC123", text: $code)
                        .textInputAutocapitalization(.characters)
                        .autocorrectionDisabled()
                        .font(.title3.weight(.semibold).monospaced())
                        .tracking(6)
                        .foregroundStyle(Theme.text)
                        .padding(.horizontal, 14)
                        .frame(height: 50)
                        .background(
                            Theme.surfaceElevated,
                            in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                        )
                        .onChange(of: code) { _, value in
                            let filtered = value
                                .uppercased()
                                .filter { $0.isLetter || $0.isNumber }
                            let limited = String(filtered.prefix(12))
                            if limited != code {
                                code = limited
                            }
                            party.errorMessage = nil
                        }
                        .onSubmit {
                            submitJoin()
                        }

                    JestyPillButton(
                        title: "Join party",
                        systemImage: "person.2.fill",
                        kind: .secondary,
                        busy: party.busy,
                        disabled: code.count < 4
                    ) {
                        submitJoin()
                    }
                    .frame(maxWidth: .infinity)
                }
            }

            statusMessages
        }
    }

    private func submitJoin() {
        guard code.count >= 4, !party.busy else { return }
        party.errorMessage = nil
        Task { await party.join(code: code) }
    }

    // MARK: - Active party

    private func activeContent(_ state: PartyState) -> some View {
        VStack(alignment: .leading, spacing: 20) {
            codeCard(state)

            if party.isHost {
                JestySection("Audio") {
                    VStack(alignment: .leading, spacing: 8) {
                        Toggle(isOn: Binding(
                            get: { party.party?.hostOnlyAudio ?? false },
                            set: { value in
                                Task { await party.setHostOnlyAudio(value) }
                            }
                        )) {
                            Text("Play audio only on this device")
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(Theme.text)
                        }
                        .tint(Theme.accent)
                        Text("Guests keep controlling the queue and playback but stay silent, for example when this device drives a speaker.")
                            .font(.footnote)
                            .foregroundStyle(Theme.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
            } else if state.hostOnlyAudio == true {
                Text("Audio is playing only on \(state.hostUsername)'s device. You can still pause, skip and change the queue.")
                    .font(.footnote)
                    .foregroundStyle(Theme.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }

            JestySection("In the party") {
                VStack(spacing: 10) {
                    ForEach(state.members) { member in
                        memberRow(member, isCurrent: member.userId == currentUserId)
                    }
                }
            }

            if !state.requests.isEmpty {
                JestySection("Song requests") {
                    VStack(alignment: .leading, spacing: 8) {
                        ForEach(state.requests) { request in
                            requestRow(request)
                        }
                    }
                }
            }

            Text(party.isHost
                ? "Anyone in the party can skip, pause or choose a song; the change applies to everyone. Requests are added automatically."
                : "You can skip, pause or choose a song for everyone. Your next and previous controls change the shared queue.")
                .font(.footnote)
                .foregroundStyle(Theme.muted)
                .fixedSize(horizontal: false, vertical: true)

            statusMessages

            HStack(spacing: 12) {
                JestyPillButton(title: "Close", kind: .secondary) {
                    dismiss()
                }
                .frame(maxWidth: .infinity)

                JestyPillButton(
                    title: party.isHost ? "End party" : "Leave party",
                    systemImage: "rectangle.portrait.and.arrow.right",
                    kind: .danger,
                    busy: party.busy
                ) {
                    Task { await party.leave() }
                }
                .frame(maxWidth: .infinity)
            }
        }
    }

    private func codeCard(_ state: PartyState) -> some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text("Party code")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.muted)
                    .textCase(.uppercase)
                    .kerning(0.04)
                Text(state.code)
                    .font(.system(size: 30, weight: .bold, design: .monospaced))
                    .tracking(6)
                    .foregroundStyle(Theme.text)
            }

            Spacer(minLength: 8)

            Button {
                copyCode(state.code)
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: copied ? "checkmark" : "doc.on.doc")
                    Text(copied ? "Copied" : "Copy")
                }
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.text)
                .padding(.horizontal, 12)
                .frame(height: 34)
                .background(Capsule().fill(Theme.surfaceElevated))
                .overlay(Capsule().stroke(Theme.line, lineWidth: 0.5))
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Copy party code")
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.surface, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .stroke(Theme.line, lineWidth: 0.5)
        )
    }

    private func copyCode(_ value: String) {
        UIPasteboard.general.string = value
        copied = true
        copyTask?.cancel()
        copyTask = Task {
            try? await Task.sleep(for: .seconds(2))
            guard !Task.isCancelled else { return }
            copied = false
        }
    }

    private func memberRow(_ member: PartyMemberInfo, isCurrent: Bool) -> some View {
        HStack(spacing: 10) {
            AvatarView(userId: member.userId, hasAvatar: member.hasAvatar, size: 30)
            Text(member.username)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            if member.isHost {
                badge("Host", color: Theme.accent)
            }
            if isCurrent {
                badge("You", color: Theme.secondary)
            }
            Spacer(minLength: 0)
        }
    }

    private func requestRow(_ request: PartyRequestInfo) -> some View {
        let song = party.knownSong(request.songId) ?? library.songs.first { $0.id == request.songId }
        return HStack(alignment: .firstTextBaseline, spacing: 5) {
            Text(request.requestedByUsername)
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.text)
            Text(request.mode == PartySongMode.next.rawValue ? "wants next:" : "added:")
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
            Text(song?.title ?? "a song")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(Theme.text)
                .lineLimit(1)
            Spacer(minLength: 0)
        }
    }

    private func badge(_ text: String, color: Color) -> some View {
        Text(text)
            .font(.caption2.weight(.bold))
            .foregroundStyle(color)
            .padding(.horizontal, 7)
            .padding(.vertical, 3)
            .background(Capsule().fill(color.opacity(0.14)))
    }

    @ViewBuilder
    private var statusMessages: some View {
        if let notice = party.notice {
            Text(notice)
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
        if let error = party.errorMessage {
            Text(error)
                .font(.footnote)
                .foregroundStyle(Theme.accent)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func optionCard<Content: View>(
        icon: String,
        title: String,
        message: String,
        accent: Bool = false,
        @ViewBuilder content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Image(systemName: icon)
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundStyle(accent ? Theme.accent : Theme.text)
                Text(title)
                    .font(.headline)
                    .foregroundStyle(Theme.text)
            }
            Text(message)
                .font(.footnote)
                .foregroundStyle(Theme.secondary)
                .fixedSize(horizontal: false, vertical: true)
            content()
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.surface, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .stroke(Theme.line, lineWidth: 0.5)
        )
    }
}
