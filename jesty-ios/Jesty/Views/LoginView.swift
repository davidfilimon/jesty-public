import SwiftUI

private enum LoginRoute: Hashable {
    case signIn(expandServer: Bool)
    case createAccount(expandServer: Bool)

    var isSignIn: Bool {
        if case .signIn = self { return true }
        return false
    }

    var expandServer: Bool {
        switch self {
        case .signIn(let expand), .createAccount(let expand):
            return expand
        }
    }
}

struct LoginView: View {
    @EnvironmentObject private var session: Session
    @State private var path: [LoginRoute] = []
    @State private var welcomeVisible = false

    private var serverBadgeLabel: String {
        LoginView.formatServerBadge(session.serverURLString)
    }

    var body: some View {
        NavigationStack(path: $path) {
            welcome
                .toolbar(.hidden, for: .navigationBar)
                .navigationDestination(for: LoginRoute.self) { route in
                    LoginFormView(
                        initialSignIn: route.isSignIn,
                        initiallyExpandServer: route.expandServer,
                        onBack: {
                            if !path.isEmpty {
                                path.removeLast()
                            }
                        }
                    )
                    .toolbar(.hidden, for: .navigationBar)
                }
        }
        .preferredColorScheme(.dark)
    }

    // MARK: - Welcome

    private var welcome: some View {
        ZStack {
            LoginBackdrop(emphasis: .welcome)

            VStack(spacing: 0) {
                Spacer()

                VStack(spacing: 24) {
                    JestyLogoMark()
                        .fill(Theme.accent)
                        .frame(width: 108, height: 108)

                    VStack(spacing: 8) {
                        Text("Your music.\nAlways yours.")
                            .font(.system(size: 32, weight: .bold, design: .rounded))
                            .multilineTextAlignment(.center)
                            .foregroundStyle(Theme.text)
                            .tracking(-0.4)

                        Text("Stream your own library anywhere.")
                            .font(.subheadline)
                            .foregroundStyle(Theme.secondary)
                    }
                }
                .frame(maxWidth: .infinity)
                .opacity(welcomeVisible ? 1 : 0)
                .offset(y: welcomeVisible ? 0 : 10)

                Spacer()

                VStack(spacing: 12) {
                    Button {
                        clearSessionErrorIfNeeded()
                        path.append(.createAccount(expandServer: false))
                    } label: {
                        Text("Sign up free")
                            .font(.headline)
                            .frame(maxWidth: .infinity)
                            .frame(height: 52)
                            .background(Theme.accent, in: Capsule())
                            .foregroundStyle(.white)
                    }
                    .buttonStyle(LoginPressButtonStyle())

                    Button {
                        clearSessionErrorIfNeeded()
                        path.append(.signIn(expandServer: false))
                    } label: {
                        Text("Log in")
                            .font(.headline)
                            .frame(maxWidth: .infinity)
                            .frame(height: 52)
                            .background(Color.white.opacity(0.05), in: Capsule())
                            .overlay(Capsule().stroke(Color.white.opacity(0.18), lineWidth: 1))
                            .contentShape(Capsule())
                            .foregroundStyle(Theme.text)
                    }
                    .buttonStyle(LoginPressButtonStyle())

                    Button {
                        clearSessionErrorIfNeeded()
                        path.append(.signIn(expandServer: true))
                    } label: {
                        HStack(spacing: 6) {
                            Image(systemName: "server.rack")
                                .font(.caption2.weight(.semibold))
                            Text(serverBadgeLabel)
                                .font(.caption.weight(.medium))
                                .lineLimit(1)
                                .truncationMode(.middle)
                            Image(systemName: "chevron.right")
                                .font(.system(size: 10, weight: .semibold))
                                .opacity(0.7)
                        }
                        .foregroundStyle(Theme.secondary)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 8)
                        .background(Color.white.opacity(0.05), in: Capsule())
                        .contentShape(Capsule())
                    }
                    .buttonStyle(LoginPressButtonStyle())
                    .padding(.top, 6)
                }
                .padding(.horizontal, 24)
                .padding(.bottom, 32)
                .opacity(welcomeVisible ? 1 : 0)
                .offset(y: welcomeVisible ? 0 : 8)
            }
        }
        .onAppear {
            guard !welcomeVisible else { return }
            withAnimation(.easeOut(duration: 0.35)) {
                welcomeVisible = true
            }
        }
    }

    private func clearSessionErrorIfNeeded() {
        if session.errorMessage != nil {
            session.errorMessage = nil
        }
    }

    /// Short host label shown on the collapsed server chip ("my-server.local"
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

// MARK: - Form Screen

/// Isolated child view pushed onto `NavigationStack`, so typing and focus
/// changes never re-evaluate the welcome screen or re-rasterize gradients.
private struct LoginFormView: View {
    @EnvironmentObject private var session: Session

    let onBack: () -> Void

    @State private var isSignIn: Bool
    @State private var showServerEditor: Bool
    @State private var username = ""
    @State private var email = ""
    @State private var password = ""
    @State private var inviteCode = ""
    @State private var serverAddress = ""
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

    init(
        initialSignIn: Bool,
        initiallyExpandServer: Bool,
        onBack: @escaping () -> Void
    ) {
        self.onBack = onBack
        _isSignIn = State(initialValue: initialSignIn)
        _showServerEditor = State(initialValue: initiallyExpandServer)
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
        LoginView.formatServerBadge(serverAddress)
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
        ZStack {
            LoginBackdrop(emphasis: .form)

            VStack(spacing: 0) {
                header

                ScrollView {
                    formContent
                        .frame(maxWidth: 520)
                        .frame(maxWidth: .infinity)
                }
                .scrollBounceBehavior(.basedOnSize)
                .scrollDismissesKeyboard(.interactively)
            }
        }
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
                        .padding(.horizontal, 14)
                        .padding(.vertical, 9)
                        .background(.black.opacity(0.55), in: Capsule())
                    Spacer()
                    Button("Close") { showScanner = false }
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 9)
                        .background(.black.opacity(0.55), in: Capsule())
                }
                .padding(.horizontal, 16)
                .padding(.top, 12)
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
        .onChange(of: session.errorMessage) { _, error in
            guard let error else { return }
            let lowered = error.lowercased()
            if lowered.contains("server") || lowered.contains("connect") || lowered.contains("host") {
                withAnimation(.snappy(duration: 0.22)) {
                    showServerEditor = true
                }
            }
        }
    }

    private var header: some View {
        ZStack {
            JestyLogoMark()
                .fill(Theme.accent)
                .frame(width: 28, height: 28)
                .accessibilityHidden(true)

            HStack {
                Button {
                    focusedField = nil
                    if session.errorMessage != nil {
                        session.errorMessage = nil
                    }
                    onBack()
                } label: {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(Theme.text)
                        .frame(width: 40, height: 40)
                        .background(Circle().fill(Theme.surfaceElevated))
                }
                .buttonStyle(LoginPressButtonStyle())
                .accessibilityLabel("Back")

                Spacer()
            }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 10)
    }

    private var formContent: some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 6) {
                Text(isSignIn ? "Log in" : "Create account")
                    .font(.system(size: 28, weight: .bold, design: .rounded))
                    .foregroundStyle(Theme.text)

                Text(isSignIn
                    ? "Sign in to your Jesty server."
                    : "Join your server to start listening.")
                    .font(.subheadline)
                    .foregroundStyle(Theme.secondary)
            }
            .padding(.bottom, 4)

            // Deliberately avoid `.textContentType` on self-hosted login fields:
            // without an Associated Domain entitlement, iOS AutoFill / Strong
            // Password XPC lookups stall the main thread on the first focus.
            labeledField(
                isSignIn ? "Username or email" : "Username",
                field: .username
            ) {
                TextField("Username", text: $username)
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
                        TextField("Ask the server admin", text: $inviteCode)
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
                                isSignIn ? "Password" : "At least 12 characters",
                                text: $password
                            )
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                            .keyboardType(.asciiCapable)
                        } else {
                            SecureField(
                                isSignIn ? "Password" : "At least 12 characters",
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
                            .frame(width: 34, height: 34)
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
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: .infinity)
            }

            if let error = session.errorMessage {
                Text(error)
                    .font(.footnote)
                    .foregroundStyle(Theme.accent)
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: .infinity)
            }

            Button(action: submit) {
                HStack {
                    if session.isSigningIn {
                        ProgressView()
                            .tint(.white)
                    } else {
                        Text(isSignIn ? "Log in" : "Create account")
                            .font(.headline)
                    }
                }
                .frame(maxWidth: .infinity)
                .frame(height: 52)
                .background(Theme.accent, in: Capsule())
                .foregroundStyle(.white)
            }
            .buttonStyle(LoginPressButtonStyle())
            .disabled(!canSubmit)
            .opacity(canSubmit ? 1 : 0.45)
            .padding(.top, 6)

            Button {
                if session.errorMessage != nil {
                    session.errorMessage = nil
                }
                focusedField = nil
                withAnimation(.snappy(duration: 0.2)) {
                    isSignIn.toggle()
                }
            } label: {
                (
                    Text(isSignIn ? "Don't have an account? " : "Already have an account? ")
                        .foregroundStyle(Theme.secondary)
                    + Text(isSignIn ? "Sign up" : "Log in")
                        .foregroundStyle(Theme.text)
                        .fontWeight(.semibold)
                )
                .font(.footnote)
                .frame(maxWidth: .infinity)
                .padding(.vertical, 8)
                .contentShape(Rectangle())
            }
            .buttonStyle(LoginPressButtonStyle())

            serverSection
                .padding(.top, 6)
        }
        .padding(.horizontal, 24)
        .padding(.top, 12)
        .padding(.bottom, 28)
    }

    private var serverSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            Button {
                let willShow = !showServerEditor
                withAnimation(.snappy(duration: 0.22)) {
                    showServerEditor = willShow
                }
                if !willShow, focusedField == .server {
                    focusedField = nil
                }
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: "server.rack")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(showServerEditor ? Theme.accent : Theme.secondary)

                    Text("My server")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.text)

                    Spacer(minLength: 8)

                    Text(serverBadgeLabel)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(Theme.secondary)
                        .lineLimit(1)
                        .truncationMode(.middle)

                    Image(systemName: "chevron.down")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.muted)
                        .rotationEffect(.degrees(showServerEditor ? 180 : 0))
                }
                .padding(.horizontal, 14)
                .frame(height: 46)
                .background(Theme.surface, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(
                            showServerEditor ? Theme.accent.opacity(0.45) : Theme.line,
                            lineWidth: 1
                        )
                )
                .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
            }
            .buttonStyle(LoginPressButtonStyle())

            // Always visible, on sign-in and on the create-account page: scanning
            // the code is the fastest way to fill in the server and the invite.
            Button {
                focusedField = nil
                showScanner = true
            } label: {
                HStack(spacing: 8) {
                    Image(systemName: "qrcode.viewfinder")
                    Text("Scan pairing QR")
                }
                .font(.subheadline.weight(.semibold))
                .frame(maxWidth: .infinity)
                .frame(height: 44)
                .background(Theme.surface, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(Theme.line, lineWidth: 1)
                )
                .foregroundStyle(Theme.text)
            }
            .buttonStyle(LoginPressButtonStyle())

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
                .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
    }

    private func labeledField<Content: View>(
        _ title: String,
        field: Field,
        @ViewBuilder content: () -> Content
    ) -> some View {
        let isFocused = focusedField == field
        return VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(isFocused ? Theme.text : Theme.secondary)

            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(isFocused ? Theme.surfaceElevated : Theme.surface)
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(
                                isFocused ? Theme.accent.opacity(0.85) : Theme.line,
                                lineWidth: isFocused ? 1.5 : 1
                            )
                    )
                    .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .onTapGesture { focusedField = field }

                content()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .padding(.horizontal, 14)
                    .foregroundStyle(Theme.text)
            }
            .frame(height: 52)
        }
    }

    private func apply(_ link: ServerConnectionLink) {
        serverAddress = link.serverURL
        if let invite = link.inviteCode, !invite.isEmpty {
            inviteCode = invite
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
}

// MARK: - Backdrop & Button Style

/// Static dark gradient backdrop — never animates its parameters so the GPU
/// never re-rasterizes full-screen layers during transitions or typing.
private struct LoginBackdrop: View {
    enum Emphasis {
        case welcome
        case form
    }

    let emphasis: Emphasis

    var body: some View {
        ZStack {
            Theme.background.ignoresSafeArea()

            RadialGradient(
                colors: [
                    Theme.accent.opacity(emphasis == .welcome ? 0.22 : 0.12),
                    Theme.accent.opacity(emphasis == .welcome ? 0.06 : 0.02),
                    .clear
                ],
                center: emphasis == .welcome ? UnitPoint(x: 0.5, y: 0.30) : UnitPoint(x: 0.5, y: 0.0),
                startRadius: 12,
                endRadius: emphasis == .welcome ? 360 : 280
            )
            .ignoresSafeArea()
        }
    }
}

/// Gives immediate tactile feedback on plain capsule/icon buttons so taps feel
/// crisp on touch-down.
private struct LoginPressButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .opacity(configuration.isPressed ? 0.78 : 1)
            .scaleEffect(configuration.isPressed ? 0.975 : 1)
            .animation(.easeOut(duration: 0.08), value: configuration.isPressed)
    }
}
