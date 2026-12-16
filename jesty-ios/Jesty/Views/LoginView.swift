import Observation
import SwiftUI

/// Holds the login form state in one observable object so SwiftUI can track
/// per-property reads. Typing in a field only invalidates the small views that
/// display that field (plus the submit button), never the whole screen.
@MainActor
@Observable
final class LoginFormModel {
    var isSignIn = true
    var username = ""
    var email = ""
    var password = ""
    var inviteCode = ""
    var serverAddress = ""
    var showServerEditor = false
    var showPassword = false
    var registration: RegistrationStatus?
    var statusTask: Task<Void, Never>?

    var requiresInvite: Bool {
        !isSignIn && registration?.requiresInvite == true
    }

    var registrationClosed: Bool {
        !isSignIn && registration?.registrationOpen == false
    }

    var hasServerAddress: Bool {
        !serverAddress.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    var serverBadgeLabel: String {
        LoginView.formatServerBadge(serverAddress)
    }

    func canSubmit(signingIn: Bool) -> Bool {
        guard !signingIn, !registrationClosed, hasServerAddress else {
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

    func apiForTypedServer() -> JestyAPI? {
        var trimmed = serverAddress.trimmingCharacters(in: .whitespacesAndNewlines)
        while trimmed.hasSuffix("/") {
            trimmed.removeLast()
        }
        guard let url = URL(string: trimmed), url.scheme != nil, url.host != nil else {
            return nil
        }
        return JestyAPI(baseURL: url)
    }

    func loadRegistrationStatus() async {
        registration = nil
        guard let api = apiForTypedServer() else { return }
        registration = try? await api.registrationStatus()
    }
}

struct LoginView: View {
    @EnvironmentObject private var session: Session
    @State private var form = LoginFormModel()
    @State private var showScanner = false
    @FocusState private var focusedField: Field?

    enum Field: Hashable {
        case server
        case username
        case email
        case password
        case invite
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                // Brand + title, matching the desktop sign-in layout.
                LoginHeader(form: form)

                LoginModeTabs(form: form, focus: $focusedField)

                LoginFields(
                    form: form,
                    focus: $focusedField,
                    onSubmit: submit
                )

                Rectangle()
                    .fill(Theme.line)
                    .frame(height: 0.5)
                    .padding(.top, 4)

                LoginServerSection(
                    form: form,
                    focus: $focusedField,
                    onScan: {
                        focusedField = nil
                        showScanner = true
                    }
                )
            }
            .frame(maxWidth: 420)
            .frame(maxWidth: .infinity)
            .padding(.horizontal, 24)
            .padding(.top, 56)
            .padding(.bottom, 32)
        }
        .scrollBounceBehavior(.basedOnSize)
        .scrollDismissesKeyboard(.immediately)
        .background(Theme.background.ignoresSafeArea())
        .onAppear {
            if form.serverAddress.isEmpty {
                form.serverAddress = session.serverURLString
            }
            if !form.hasServerAddress {
                form.showServerEditor = true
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
                form.showServerEditor = true
            }
        }
        .task(id: form.isSignIn) {
            guard !form.isSignIn else { return }
            await form.loadRegistrationStatus()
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

    private func apply(_ link: ServerConnectionLink) {
        form.serverAddress = link.serverURL
        if let invite = link.inviteCode, !invite.isEmpty {
            form.inviteCode = invite
            form.isSignIn = false
        }
        session.errorMessage = nil
        form.showServerEditor = true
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

    private func submit() {
        guard form.canSubmit(signingIn: session.isSigningIn) else { return }
        focusedField = nil
        session.serverURLString = form.serverAddress
        let trimmedUsername = form.username.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedEmail = form.email.trimmingCharacters(in: .whitespacesAndNewlines)
        let isSignIn = form.isSignIn
        let password = form.password
        let inviteCode = form.inviteCode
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

// MARK: - Header

private struct LoginHeader: View {
    let form: LoginFormModel

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            JestyLogoMark()
                .fill(Theme.accent)
                .frame(width: 32, height: 32)
                .accessibilityHidden(true)

            Text(form.isSignIn ? "Sign in" : "Create account")
                .font(.system(size: 28, weight: .bold))
                .tracking(-0.5)
                .foregroundStyle(Theme.text)
        }
    }
}

// MARK: - Mode tabs

private struct LoginModeTabs: View {
    let form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding
    @EnvironmentObject private var session: Session

    var body: some View {
        HStack(spacing: 4) {
            modeTab("Sign in", selected: form.isSignIn) {
                guard !form.isSignIn else { return }
                session.errorMessage = nil
                focus.wrappedValue = nil
                form.isSignIn = true
            }
            modeTab("Create account", selected: !form.isSignIn) {
                guard form.isSignIn else { return }
                session.errorMessage = nil
                focus.wrappedValue = nil
                form.isSignIn = false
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
}

// MARK: - Fields

private struct LoginFields: View {
    let form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding
    let onSubmit: () -> Void
    @EnvironmentObject private var session: Session

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            // Deliberately mark the fields as `.oneTimeCode` instead of
            // `.username` / `.password`: without an Associated Domain entitlement,
            // iOS AutoFill / Strong Password XPC lookups stall the main thread on
            // the first focus.
            UsernameField(form: form, focus: focus)

            if !form.isSignIn {
                EmailField(form: form, focus: focus)

                if form.requiresInvite {
                    InviteField(form: form, focus: focus)
                }
            }

            PasswordField(form: form, focus: focus, onSubmit: onSubmit)

            if form.registrationClosed {
                Text("Registration is closed on this server.")
                    .font(.footnote)
                    .foregroundStyle(Theme.accent)
            }

            if let error = session.errorMessage {
                Text(error)
                    .font(.footnote)
                    .foregroundStyle(Theme.accent)
            }

            LoginSubmitButton(form: form, action: onSubmit)
        }
    }
}

private struct LoginFieldRow<Content: View>: View {
    let title: String
    let field: LoginView.Field
    let focus: FocusState<LoginView.Field?>.Binding
    @ViewBuilder let content: () -> Content

    var body: some View {
        let isFocused = focus.wrappedValue == field
        VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(.caption.weight(.medium))
                .foregroundStyle(isFocused ? Theme.text : Theme.secondary)

            content()
                .font(.subheadline)
                .foregroundStyle(Theme.text)
                .padding(.horizontal, 12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .frame(height: 44)
                .background {
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(isFocused ? Theme.background : Theme.surface)
                        .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .onTapGesture { focus.wrappedValue = field }
                }
                .overlay {
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(
                            isFocused ? Theme.accent : Theme.line,
                            lineWidth: isFocused ? 1.2 : 1
                        )
                        .allowsHitTesting(false)
                }
        }
    }
}

private struct UsernameField: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding

    var body: some View {
        LoginFieldRow(
            title: form.isSignIn ? "Username or email" : "Username",
            field: .username,
            focus: focus
        ) {
            TextField("Your username", text: $form.username)
                .textContentType(.oneTimeCode)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .keyboardType(.asciiCapable)
                .submitLabel(.next)
                .onSubmit {
                    focus.wrappedValue = form.isSignIn ? .password : .email
                }
                .focused(focus, equals: .username)
        }
    }
}

private struct EmailField: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding

    var body: some View {
        LoginFieldRow(title: "Email", field: .email, focus: focus) {
            TextField("you@example.com", text: $form.email)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .keyboardType(.emailAddress)
                .submitLabel(.next)
                .onSubmit {
                    focus.wrappedValue = form.requiresInvite ? .invite : .password
                }
                .focused(focus, equals: .email)
        }
    }
}

private struct InviteField: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding

    var body: some View {
        LoginFieldRow(title: "Invite code", field: .invite, focus: focus) {
            TextField("Ask the server admin for a code", text: $form.inviteCode)
                .textInputAutocapitalization(.characters)
                .autocorrectionDisabled()
                .submitLabel(.next)
                .onSubmit { focus.wrappedValue = .password }
                .focused(focus, equals: .invite)
        }
    }
}

private struct PasswordField: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding
    let onSubmit: () -> Void

    var body: some View {
        LoginFieldRow(title: "Password", field: .password, focus: focus) {
            HStack(spacing: 8) {
                Group {
                    if form.showPassword {
                        TextField(
                            form.isSignIn ? "Your password" : "At least 12 characters",
                            text: $form.password
                        )
                        .textInputAutocapitalization(.never)
                        .keyboardType(.asciiCapable)
                    } else {
                        SecureField(
                            form.isSignIn ? "Your password" : "At least 12 characters",
                            text: $form.password
                        )
                    }
                }
                // Marking the field as an OTP code is the reliable way to opt out of
                // the AutoFill / Strong Password heuristics: without an Associated
                // Domain entitlement their synchronous XPC lookup can freeze the
                // main thread for many seconds on the first focus.
                .textContentType(.oneTimeCode)
                .autocorrectionDisabled()
                .submitLabel(.go)
                .onSubmit(onSubmit)
                .focused(focus, equals: .password)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)

                Button {
                    let wasFocused = focus.wrappedValue == .password
                    form.showPassword.toggle()
                    if wasFocused {
                        focus.wrappedValue = .password
                    }
                } label: {
                    Image(systemName: form.showPassword ? "eye.slash" : "eye")
                        .font(.system(size: 15, weight: .medium))
                        .foregroundStyle(Theme.secondary)
                        .frame(width: 32, height: 32)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(form.showPassword ? "Hide password" : "Show password")
            }
        }
    }
}

private struct LoginSubmitButton: View {
    let form: LoginFormModel
    let action: () -> Void
    @EnvironmentObject private var session: Session

    var body: some View {
        let canSubmit = form.canSubmit(signingIn: session.isSigningIn)
        Button(action: action) {
            HStack {
                if session.isSigningIn {
                    ProgressView()
                        .tint(.white)
                } else {
                    Text(form.isSignIn ? "Sign in" : "Create account")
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
}

// MARK: - Server

private struct LoginServerSection: View {
    let form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding
    let onScan: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Server")
                    .font(.caption.weight(.medium))
                    .foregroundStyle(Theme.secondary)
                Spacer()
                Button {
                    focus.wrappedValue = nil
                    onScan()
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
                form.showServerEditor.toggle()
                if !form.showServerEditor, focus.wrappedValue == .server {
                    focus.wrappedValue = nil
                }
            } label: {
                HStack(spacing: 10) {
                    Text(form.serverBadgeLabel)
                        .font(.subheadline)
                        .foregroundStyle(Theme.text)
                        .lineLimit(1)
                        .truncationMode(.middle)
                    Spacer(minLength: 8)
                    Text(form.showServerEditor ? "Done" : "Change")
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

            if form.showServerEditor {
                ServerAddressField(form: form, focus: focus)
            }
        }
        .onChange(of: form.serverAddress) { _, _ in
            guard !form.isSignIn else { return }
            form.statusTask?.cancel()
            form.statusTask = Task {
                try? await Task.sleep(for: .milliseconds(400))
                guard !Task.isCancelled else { return }
                await form.loadRegistrationStatus()
            }
        }
    }
}

private struct ServerAddressField: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding

    var body: some View {
        LoginFieldRow(title: "Server address", field: .server, focus: focus) {
            TextField("https://my-server.example", text: $form.serverAddress)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .keyboardType(.URL)
                .submitLabel(.next)
                .onSubmit { focus.wrappedValue = .username }
                .focused(focus, equals: .server)
        }
    }
}
