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
    var serverName = ""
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
        let trimmed = normalizeServerAddress(serverAddress)
        guard let url = URL(string: trimmed),
              let scheme = url.scheme?.lowercased(),
              (scheme == "http" || scheme == "https"),
              url.host != nil else {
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
    @State private var showServerSheet = false
    @State private var pendingLink: ServerConnectionLink?
    @State private var serverError: String?
    @State private var checkingServer = false
    @FocusState private var focusedField: Field?

    enum Field: Hashable {
        case server
        case serverName
        case username
        case email
        case password
        case invite
    }

    private var setupRequired: Bool {
        session.savedServers.isEmpty
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                if setupRequired {
                    LoginSetupView(
                        form: form,
                        focus: $focusedField,
                        checking: checkingServer,
                        errorMessage: serverError,
                        onScan: {
                            focusedField = nil
                            showScanner = true
                        },
                        onSave: saveSetupServer
                    )
                } else {
                    LoginHeader(form: form)
                    LoginModeTabs(form: form, focus: $focusedField)
                    LoginFields(
                        form: form,
                        focus: $focusedField,
                        onSubmit: submit
                    )
                }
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
        .overlay(alignment: .topTrailing) {
            if !setupRequired {
                Button {
                    focusedField = nil
                    showServerSheet = true
                } label: {
                    Image(systemName: "globe")
                        .font(.system(size: 17, weight: .medium))
                        .foregroundStyle(Theme.secondary)
                        .frame(width: 40, height: 40)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Servers")
                .padding(.top, 8)
                .padding(.trailing, 12)
            }
        }
        .onAppear {
            if !session.savedServers.isEmpty, form.serverAddress.isEmpty {
                form.serverAddress = session.serverURLString
            }
            applyPendingConnection()
        }
        .onChange(of: session.pendingConnection) { _, _ in
            applyPendingConnection()
        }
        .onChange(of: form.serverAddress) { _, _ in
            serverError = nil
        }
        .onChange(of: session.errorMessage) { _, error in
            guard let error else { return }
            let lowered = error.lowercased()
            if lowered.contains("server") || lowered.contains("connect") || lowered.contains("host"),
               !session.savedServers.isEmpty {
                showServerSheet = true
            }
        }
        .task(id: form.isSignIn) {
            guard !form.isSignIn else { return }
            await form.loadRegistrationStatus()
        }
        .sheet(isPresented: $showScanner) {
            LoginQRScannerSheet(
                onCode: { raw in
                    showScanner = false
                    applyScannedCode(raw)
                },
                onClose: { showScanner = false }
            )
        }
        .sheet(isPresented: $showServerSheet) {
            ServerBookmarkSheet(form: form)
                .environmentObject(session)
        }
        .alert(
            "Connect to this server?",
            isPresented: Binding(
                get: { pendingLink != nil },
                set: { if !$0 { pendingLink = nil } }
            ),
            presenting: pendingLink
        ) { link in
            Button("Connect") {
                apply(link)
                pendingLink = nil
            }
            Button("Cancel", role: .cancel) {
                pendingLink = nil
            }
        } message: { link in
            if let invite = link.inviteCode, !invite.isEmpty {
                Text("\(link.serverURL)\nInvite code: \(invite)")
            } else {
                Text(link.serverURL)
            }
        }
    }

    private func saveSetupServer() {
        let trimmed = normalizeServerAddress(form.serverAddress)
        guard !trimmed.isEmpty, !checkingServer else { return }
        focusedField = nil
        serverError = nil
        checkingServer = true
        Task { @MainActor in
            let reachable = await session.isReachableServer(trimmed)
            checkingServer = false
            guard reachable else {
                serverError = "Could not reach a Jesty server at this address. Check the address and that the server is running."
                return
            }
            session.rememberServer(trimmed, name: form.serverName)
            session.serverURLString = trimmed
            session.errorMessage = nil
            form.serverAddress = trimmed
            form.serverName = ""
        }
    }

    private func apply(_ link: ServerConnectionLink) {
        form.serverAddress = link.serverURL
        if let invite = link.inviteCode, !invite.isEmpty {
            form.inviteCode = invite
            form.isSignIn = false
        }
        session.errorMessage = nil
    }

    private func applyPendingConnection() {
        guard let link = session.pendingConnection else { return }
        session.pendingConnection = nil
        pendingLink = link
    }

    private func applyScannedCode(_ raw: String) {
        guard let link = ServerConnectionLink.parse(raw) else {
            session.errorMessage = "That QR code is not a Jesty pairing code."
            return
        }
        pendingLink = link
    }

    private func submit() {
        guard form.canSubmit(signingIn: session.isSigningIn) else { return }
        focusedField = nil
        let trimmed = normalizeServerAddress(form.serverAddress)
        session.rememberServer(trimmed, name: form.serverName.isEmpty ? nil : form.serverName)
        session.serverURLString = trimmed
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

// MARK: - Setup

private struct LoginSetupView: View {
    @Bindable var form: LoginFormModel
    let focus: FocusState<LoginView.Field?>.Binding
    let checking: Bool
    let errorMessage: String?
    let onScan: () -> Void
    let onSave: () -> Void

    private var canSave: Bool {
        form.apiForTypedServer() != nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            JestyLogoMark()
                .fill(Theme.accent)
                .frame(width: 32, height: 32)
                .accessibilityHidden(true)

            Text("Add your server")
                .font(.system(size: 28, weight: .bold))
                .tracking(-0.5)
                .foregroundStyle(Theme.text)

            Text("Enter your Jesty server address to continue.")
                .font(.footnote)
                .foregroundStyle(Theme.secondary)

            LoginFieldRow(title: "Server address", field: .server, focus: focus) {
                TextField("https://my-server.example", text: $form.serverAddress)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .keyboardType(.URL)
                    .submitLabel(.next)
                    .onSubmit { focus.wrappedValue = .serverName }
                    .focused(focus, equals: .server)
            }

            LoginFieldRow(title: "Server name (optional)", field: .serverName, focus: focus) {
                TextField("e.g. Home server", text: $form.serverName)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .submitLabel(.done)
                    .onSubmit(onSave)
                    .focused(focus, equals: .serverName)
            }

            if let errorMessage {
                Text(errorMessage)
                    .font(.footnote)
                    .foregroundStyle(Theme.accent)
                    .fixedSize(horizontal: false, vertical: true)
            }

            Button(action: onSave) {
                Text(checking ? "Checking…" : "Use server")
                    .font(.subheadline.weight(.semibold))
                    .frame(maxWidth: .infinity)
                    .frame(height: 44)
                    .background(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .fill(Theme.accent)
                    )
                    .foregroundStyle(.white)
            }
            .buttonStyle(.plain)
            .disabled(!canSave || checking)
            .opacity(canSave && !checking ? 1 : 0.45)

            Button(action: onScan) {
                HStack(spacing: 6) {
                    Image(systemName: "qrcode.viewfinder")
                        .font(.footnote)
                    Text("Scan QR")
                        .font(.footnote.weight(.semibold))
                }
                .foregroundStyle(Theme.accent)
            }
            .buttonStyle(.plain)
        }
    }
}

// MARK: - Server bookmarks

private struct ServerPlainField: View {
    let title: String
    let placeholder: String
    @Binding var text: String
    var keyboard: UIKeyboardType = .default

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(.caption.weight(.medium))
                .foregroundStyle(Theme.secondary)
            TextField(placeholder, text: $text)
                .font(.subheadline)
                .foregroundStyle(Theme.text)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .keyboardType(keyboard)
                .padding(.horizontal, 12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .frame(height: 44)
                .background(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(Theme.surface)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Theme.line, lineWidth: 1)
                )
        }
    }
}

private struct ServerBookmarkSheet: View {
    @EnvironmentObject private var session: Session
    @Environment(\.dismiss) private var dismiss
    let form: LoginFormModel
    @State private var adding = false
    @State private var addAddress = ""
    @State private var addName = ""
    @State private var addError: String?
    @State private var checkingAdd = false
    @State private var showScanner = false
    @State private var editingURL: String?
    @State private var editingName = ""

    private var canAdd: Bool {
        let trimmed = normalizeServerAddress(addAddress)
        guard !trimmed.isEmpty, let url = URL(string: trimmed),
              let scheme = url.scheme?.lowercased(),
              (scheme == "http" || scheme == "https"),
              url.host != nil else {
            return false
        }
        return true
    }

    private func addServer() async {
        let trimmed = normalizeServerAddress(addAddress)
        guard !trimmed.isEmpty, !checkingAdd else { return }
        addError = nil
        checkingAdd = true
        let reachable = await session.isReachableServer(trimmed)
        checkingAdd = false
        guard reachable else {
            addError = "Could not reach a Jesty server at this address. Check the address and that the server is running."
            return
        }
        session.rememberServer(trimmed, name: addName)
        session.selectServer(trimmed)
        form.serverAddress = trimmed
        session.errorMessage = nil
        addAddress = ""
        addName = ""
        adding = false
        dismiss()
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack {
                    Text("Servers")
                        .font(.title3.weight(.bold))
                        .foregroundStyle(Theme.text)
                    Spacer()
                    Button("Done") { dismiss() }
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(Theme.accent)
                }

                if session.savedServers.isEmpty {
                    Text("No servers saved yet.")
                        .font(.footnote)
                        .foregroundStyle(Theme.secondary)
                }

                ForEach(session.savedServers) { saved in
                    if editingURL == saved.url {
                        VStack(alignment: .leading, spacing: 8) {
                            ServerPlainField(
                                title: "Server name",
                                placeholder: "e.g. Home server",
                                text: $editingName
                            )
                            HStack(spacing: 16) {
                                Button("Save") {
                                    session.renameServer(saved.url, name: editingName)
                                    editingURL = nil
                                }
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(Theme.accent)
                                .buttonStyle(.plain)
                                Button("Cancel") {
                                    editingURL = nil
                                }
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(Theme.secondary)
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(10)
                        .background(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .fill(Theme.surface)
                                .overlay(
                                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                                        .stroke(Theme.line, lineWidth: 1)
                                )
                        )
                    } else {
                        HStack(spacing: 8) {
                            Button {
                                session.selectServer(saved.url)
                                form.serverAddress = saved.url
                                session.errorMessage = nil
                                dismiss()
                            } label: {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(saved.label)
                                        .font(.subheadline)
                                        .foregroundStyle(Theme.text)
                                        .lineLimit(1)
                                    if !saved.name.isEmpty {
                                        Text(saved.url)
                                            .font(.caption2)
                                            .foregroundStyle(Theme.secondary)
                                            .lineLimit(1)
                                            .truncationMode(.middle)
                                    }
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)

                            Button {
                                editingURL = saved.url
                                editingName = saved.name
                            } label: {
                                Image(systemName: "pencil")
                                    .font(.system(size: 14, weight: .medium))
                                    .foregroundStyle(Theme.secondary)
                                    .frame(width: 32, height: 32)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Rename \(saved.label)")

                            Button {
                                session.removeServer(saved.url)
                                if session.savedServers.isEmpty {
                                    dismiss()
                                } else if form.serverAddress == saved.url,
                                          let next = session.savedServers.first {
                                    session.selectServer(next.url)
                                    form.serverAddress = next.url
                                }
                            } label: {
                                Image(systemName: "trash")
                                    .font(.system(size: 14, weight: .medium))
                                    .foregroundStyle(Theme.secondary)
                                    .frame(width: 32, height: 32)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Remove \(saved.label)")
                        }
                        .padding(10)
                        .background(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .fill(Theme.surface)
                                .overlay(
                                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                                        .stroke(
                                            form.serverAddress == saved.url ? Theme.accent : Theme.line,
                                            lineWidth: 1
                                        )
                                )
                        )
                    }
                }

                Button {
                    adding.toggle()
                } label: {
                    Text(adding ? "Cancel" : "Add server")
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(Theme.accent)
                }
                .buttonStyle(.plain)

                if adding {
                    ServerPlainField(
                        title: "Server address",
                        placeholder: "https://my-server.example",
                        text: $addAddress,
                        keyboard: .URL
                    )
                    ServerPlainField(
                        title: "Server name (optional)",
                        placeholder: "e.g. Home server",
                        text: $addName
                    )
                    if let addError {
                        Text(addError)
                            .font(.footnote)
                            .foregroundStyle(Theme.accent)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Button {
                        Task { await addServer() }
                    } label: {
                        Text(checkingAdd ? "Checking…" : "Use server")
                            .font(.subheadline.weight(.semibold))
                            .frame(maxWidth: .infinity)
                            .frame(height: 44)
                            .background(
                                RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .fill(Theme.accent)
                            )
                            .foregroundStyle(.white)
                    }
                    .buttonStyle(.plain)
                    .disabled(!canAdd || checkingAdd)
                    .opacity(canAdd && !checkingAdd ? 1 : 0.45)

                    Button {
                        showScanner = true
                    } label: {
                        HStack(spacing: 6) {
                            Image(systemName: "qrcode.viewfinder")
                                .font(.footnote)
                            Text("Scan QR")
                                .font(.footnote.weight(.semibold))
                        }
                        .foregroundStyle(Theme.accent)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(20)
        }
        .background(Theme.background.ignoresSafeArea())
        .preferredColorScheme(.dark)
        .onChange(of: addAddress) { _, _ in
            addError = nil
        }
        .sheet(isPresented: $showScanner) {
            LoginQRScannerSheet(
                onCode: { raw in
                    showScanner = false
                    guard let link = ServerConnectionLink.parse(raw) else { return }
                    // Ask for confirmation through the login screen's alert.
                    session.pendingConnection = link
                    dismiss()
                },
                onClose: { showScanner = false }
            )
        }
    }
}

private struct LoginQRScannerSheet: View {
    let onCode: (String) -> Void
    let onClose: () -> Void

    var body: some View {
        ZStack(alignment: .top) {
            QRScannerView { raw in
                onCode(raw)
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
                Button("Close") { onClose() }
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
