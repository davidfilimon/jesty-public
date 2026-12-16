import SwiftUI

struct LoginView: View {
    @EnvironmentObject private var session: Session

    @State private var isSignIn = true
    @State private var username = ""
    @State private var email = ""
    @State private var password = ""
    @State private var inviteCode = ""
    @State private var serverAddress = ""
    @State private var showServerEditor = false
    @State private var showScanner = false
    @State private var showPassword = false
    @State private var registration: RegistrationStatus?
    @State private var statusTask: Task<Void, Never>?
    @FocusState private var focusedField: Field?

    private enum Field: Hashable {
        case server
        case username
        case email
        case password
        case invite
    }

    private var requiresInvite: Bool {
        !isSignIn && registration?.requiresInvite == true
    }

    private var registrationClosed: Bool {
        !isSignIn && registration?.registrationOpen == false
    }

    private var hasServerAddress: Bool {
        !serverAddress.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    private var serverBadgeLabel: String {
        Self.formatServerBadge(serverAddress)
    }

    private var canSubmit: Bool {
        guard !session.isSigningIn, !registrationClosed, hasServerAddress else {
            return false
        }

        let hasUsername = !username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        guard hasUsername, !password.isEmpty else { return false }

        if isSignIn {
            return true
        }

        let hasEmail = email.contains("@") && email.contains(".")
        let hasLongPassword = password.count >= 12
        let hasInvite = !requiresInvite
            || !inviteCode.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        return hasEmail && hasLongPassword && hasInvite
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                // Brand + title, matching the desktop sign-in layout.
                VStack(alignment: .leading, spacing: 14) {
                    JestyLogoMark()
                        .fill(Theme.accent)
                        .frame(width: 32, height: 32)
                        .accessibilityHidden(true)

                    Text(isSignIn ? "Sign in" : "Create account")
                        .font(.system(size: 28, weight: .bold))
                        .tracking(-0.5)
                        .foregroundStyle(Theme.text)
                }

                modeTabs

                VStack(alignment: .leading, spacing: 14) {
                    // Deliberately avoid `.textContentType` on self-hosted login fields:
                    // without an Associated Domain entitlement, iOS AutoFill / Strong
                    // Password XPC lookups stall the main thread on the first focus.
                    labeledField(
                        isSignIn ? "Username or email" : "Username",
                        field: .username
                    ) {
                        TextField("Your username", text: $username)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                            .keyboardType(.asciiCapable)
                            .submitLabel(.next)
                            .onSubmit {
                                focusedField = isSignIn ? .password : .email
                            }
                            .focused($focusedField, equals: .username)
                    }

                    if !isSignIn {
                        labeledField("Email", field: .email) {
                            TextField("you@example.com", text: $email)
                                .textInputAutocapitalization(.never)
                                .autocorrectionDisabled()
                                .keyboardType(.emailAddress)
                                .submitLabel(.next)
                                .onSubmit {
                                    focusedField = requiresInvite ? .invite : .password
                                }
                                .focused($focusedField, equals: .email)
                        }

                        if requiresInvite {
                            labeledField("Invite code", field: .invite) {
                                TextField("Ask the server admin for a code", text: $inviteCode)
                                    .textInputAutocapitalization(.characters)
                                    .autocorrectionDisabled()
                                    .submitLabel(.next)
                                    .onSubmit { focusedField = .password }
                                    .focused($focusedField, equals: .invite)
                            }
                        }
                    }

                    labeledField("Password", field: .password) {
                        HStack(spacing: 8) {
                            Group {
                                if showPassword {
                                    TextField(
                                        isSignIn ? "Your password" : "At least 12 characters",
                                        text: $password
                                    )
                                    .textInputAutocapitalization(.never)
                                    .autocorrectionDisabled()
                                    .keyboardType(.asciiCapable)
                                } else {
                                    SecureField(
                                        isSignIn ? "Your password" : "At least 12 characters",
                                        text: $password
                                    )
                                }
                            }
                            .submitLabel(.go)
                            .onSubmit {
                                if canSubmit { submit() }
                            }
                            .focused($focusedField, equals: .password)

                            Button {
                                let wasFocused = focusedField == .password
                                showPassword.toggle()
                                if wasFocused {
                                    focusedField = .password
                                }
                            } label: {
                                Image(systemName: showPassword ? "eye.slash" : "eye")
                                    .font(.system(size: 15, weight: .medium))
                                    .foregroundStyle(Theme.secondary)
                                    .frame(width: 32, height: 32)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(showPassword ? "Hide password" : "Show password")
                        }
                    }

                    if registrationClosed {
                        Text("Registration is closed on this server.")
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                    }

                    if let error = session.errorMessage {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                    }

                    Button(action: submit) {
                        HStack {
                            if session.isSigningIn {
                                ProgressView()
                                    .tint(.white)
                            } else {
                                Text(isSignIn ? "Sign in" : "Create account")
                                    .font(.subheadline.weight(.semibold))
                            }
                        }
                        .frame(maxWidth: .infinity)
                        .frame(height: 44)
                        .background(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .fill(Theme.accent)
                        )
                        .foregroundStyle(.white)
                    }
                    .buttonStyle(.plain)
                    .disabled(!canSubmit)
                    .opacity(canSubmit ? 1 : 0.45)
                    .padding(.top, 4)
                }

                Rectangle()
                    .fill(Theme.line)
                    .frame(height: 0.5)
                    .padding(.top, 4)

                serverSection
            }
            .frame(maxWidth: 420)
            .frame(maxWidth: .infinity)
            .padding(.horizontal, 24)
            .padding(.top, 56)
            .padding(.bottom, 32)
        }
        .scrollBounceBehavior(.basedOnSize)
        .scrollDismissesKeyboard(.interactively)
        .background(Theme.background.ignoresSafeArea())
        .preferredColorScheme(.dark)
        .onAppear {
            if serverAddress.isEmpty {
                serverAddress = session.serverURLString
            }
            if !hasServerAddress {
                showServerEditor = true
            }
            applyPendingConnection()
        }
        .onChange(of: session.pendingConnection) { _, _ in
            applyPendingConnection()
        }
        .onChange(of: session.errorMessage) { _, error in
            guard let error else { return }
            let lowered = error.lowercased()
            if lowered.contains("server") || lowered.contains("connect") || lowered.contains("host") {
                showServerEditor = true
            }
        }
        .task(id: isSignIn) {
            guard !isSignIn else { return }
            await loadRegistrationStatus()
        }
        .onChange(of: serverAddress) { _, _ in
            guard !isSignIn else { return }
            statusTask?.cancel()
            statusTask = Task {
                try? await Task.sleep(for: .milliseconds(400))
                guard !Task.isCancelled else { return }
                await loadRegistrationStatus()
            }
        }
        .sheet(isPresented: $showScanner) {
            ZStack(alignment: .top) {
                QRScannerView { raw in
                    showScanner = false
                    applyScannedCode(raw)
                }
                .ignoresSafeArea()

                HStack {
                    Text("Scan the code from Profile › Server")
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .background(.black.opacity(0.6), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    Spacer()
                    Button("Close") { showScanner = false }
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .background(.black.opacity(0.6), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                }
                .padding(.horizontal, 16)
                .padding(.top, 12)
            }
        }
    }

    private var modeTabs: some View {
        HStack(spacing: 4) {
            modeTab("Sign in", selected: isSignIn) {
                if !isSignIn {
                    session.errorMessage = nil
                    focusedField = nil
                    isSignIn = true
                }
            }
            modeTab("Create account", selected: !isSignIn) {
                if isSignIn {
                    session.errorMessage = nil
                    focusedField = nil
                    isSignIn = false
                }
            }
        }
        .padding(3)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Theme.surface)
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Theme.line, lineWidth: 0.5)
                )
        )
    }

    private func modeTab(
        _ title: String,
        selected: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            Text(title)
                .font(.footnote.weight(selected ? .semibold : .medium))
                .foregroundStyle(selected ? Theme.text : Theme.secondary)
                .frame(maxWidth: .infinity)
                .frame(height: 32)
                .background(
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .fill(selected ? Theme.surfaceElevated : .clear)
                )
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private var serverSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Server")
                    .font(.caption.weight(.medium))
                    .foregroundStyle(Theme.secondary)
                Spacer()
                Button {
                    focusedField = nil
                    showScanner = true
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: "qrcode.viewfinder")
                            .font(.caption)
                        Text("Scan QR")
                            .font(.caption.weight(.semibold))
                    }
                    .foregroundStyle(Theme.accent)
                }
                .buttonStyle(.plain)
            }

            Button {
                showServerEditor.toggle()
                if !showServerEditor, focusedField == .server {
                    focusedField = nil
                }
            } label: {
                HStack(spacing: 10) {
                    Text(serverBadgeLabel)
                        .font(.subheadline)
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)
                        .truncationMode(.middle)
                    Spacer(minLength: 8)
                    Text(showServerEditor ? "Done" : "Change")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.secondary)
                }
                .padding(.horizontal, 12)
                .frame(height: 42)
                .background(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(Theme.surface)
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(Theme.line, lineWidth: 1)
                        )
                )
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if showServerEditor {
                labeledField("Server address", field: .server) {
                    TextField("https://my-server.example", text: $serverAddress)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .keyboardType(.URL)
                        .submitLabel(.next)
                        .onSubmit { focusedField = .username }
                        .focused($focusedField, equals: .server)
                }
            }
        }
    }

    private func labeledField<Content: View>(
        _ title: String,
        field: Field,
        @ViewBuilder content: () -> Content
    ) -> some View {
        let isFocused = focusedField == field
        return VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(.caption.weight(.medium))
                .foregroundStyle(isFocused ? Theme.text : Theme.secondary)

            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(isFocused ? Theme.background : Theme.surface)
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(
                                isFocused ? Theme.accent : Theme.line,
                                lineWidth: isFocused ? 1.2 : 1
                            )
                    )
                    .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .onTapGesture { focusedField = field }

                content()
                    .font(.subheadline)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .padding(.horizontal, 12)
                    .foregroundStyle(Theme.text)
            }
            .frame(height: 44)
        }
    }

    private func apply(_ link: ServerConnectionLink) {
        serverAddress = link.serverURL
        if let invite = link.inviteCode, !invite.isEmpty {
            inviteCode = invite
            isSignIn = false
        }
        session.errorMessage = nil
        showServerEditor = true
    }

    private func applyPendingConnection() {
        guard let link = session.pendingConnection else { return }
        session.pendingConnection = nil
        apply(link)
    }

    private func applyScannedCode(_ raw: String) {
        guard let link = ServerConnectionLink.parse(raw) else {
            session.errorMessage = "That QR code is not a Jesty pairing code."
            return
        }
        apply(link)
    }

    private func apiForTypedServer() -> JestyAPI? {
        var trimmed = serverAddress.trimmingCharacters(in: .whitespacesAndNewlines)
        while trimmed.hasSuffix("/") {
            trimmed.removeLast()
        }
        guard let url = URL(string: trimmed), url.scheme != nil, url.host != nil else {
            return nil
        }
        return JestyAPI(baseURL: url)
    }

    private func loadRegistrationStatus() async {
        registration = nil
        guard let api = apiForTypedServer() else { return }
        registration = try? await api.registrationStatus()
    }

    private func submit() {
        focusedField = nil
        session.serverURLString = serverAddress
        let trimmedUsername = username.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedEmail = email.trimmingCharacters(in: .whitespacesAndNewlines)
        Task {
            if isSignIn {
                await session.signIn(username: trimmedUsername, password: password)
            } else {
                await session.createAccount(
                    username: trimmedUsername,
                    email: trimmedEmail,
                    password: password,
                    inviteCode: inviteCode
                )
            }
        }
    }

    /// Short host label shown on the collapsed server row ("my-server.local"
    /// instead of "https://my-server.local:5080/").
    static func formatServerBadge(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "Set server" }
        if let url = URL(string: trimmed), let host = url.host, !host.isEmpty {
            if let port = url.port {
                return "\(host):\(port)"
            }
            return host
        }
        return trimmed
    }
}
