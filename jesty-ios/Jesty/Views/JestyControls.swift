import SwiftUI
import UIKit

struct JestyIconButton: View {
    let systemName: String
    var help: String? = nil
    var highlighted = false
    var action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: systemName)
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(highlighted ? Theme.accent : Theme.text)
                .frame(width: 36, height: 36)
                .background(Circle().fill(Theme.surface))
                .overlay(Circle().stroke(Theme.line, lineWidth: 0.5))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(help ?? systemName)
    }
}

struct JestyPillButton: View {
    enum Kind {
        case primary
        case secondary
        case danger
    }

    let title: String
    var systemImage: String? = nil
    var kind: Kind = .primary
    var busy = false
    var disabled = false
    /// Icon-only buttons are used where a row of labels would be squeezed into
    /// a single clipped letter. The title still becomes the accessibility label.
    var iconOnly = false
    /// Stretches the pill to the width the parent offers, so stacked actions in a
    /// sheet line up instead of each having its own length.
    var expands = false
    let action: () -> Void

    private var foreground: Color {
        switch kind {
        case .primary:
            return .white
        case .secondary:
            return Theme.text
        case .danger:
            return .white
        }
    }

    private var background: Color {
        switch kind {
        case .primary:
            return Theme.accent
        case .secondary:
            return Theme.surface
        case .danger:
            return Color(red: 0.62, green: 0.08, blue: 0.11)
        }
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: iconOnly ? 0 : 7) {
                if busy {
                    ProgressView()
                        .tint(foreground)
                } else if let systemImage {
                    Image(systemName: systemImage)
                        .font(.system(size: 13, weight: .semibold))
                }
                if !iconOnly {
                    Text(title)
                        .font(.subheadline.weight(.semibold))
                }
            }
            .foregroundStyle(foreground)
            .padding(.horizontal, iconOnly ? 0 : 18)
            .frame(maxWidth: expands && !iconOnly ? .infinity : nil)
            .frame(width: iconOnly ? 40 : nil, height: 40)
            .background(background, in: Capsule())
            .overlay(
                Capsule().stroke(kind == .secondary ? Theme.line : .clear, lineWidth: 0.5)
            )
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .opacity(disabled ? 0.45 : 1)
        .disabled(disabled || busy)
    }
}

struct JestyField: View {
    var label: String? = nil
    let placeholder: String
    @Binding var text: String
    var secure = false
    var keyboard: UIKeyboardType = .default
    var contentType: UITextContentType? = nil
    var autocapitalization: TextInputAutocapitalization = .sentences

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            if let label {
                Text(label)
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(Theme.secondary)
            }
            Group {
                if secure {
                    SecureField(placeholder, text: $text)
                } else {
                    TextField(placeholder, text: $text)
                }
            }
            .textInputAutocapitalization(autocapitalization)
            .autocorrectionDisabled()
            .keyboardType(keyboard)
            .textContentType(contentType)
            .padding(.horizontal, 14)
            .frame(height: 46)
            .background(Theme.surface, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
            .foregroundStyle(Theme.text)
        }
    }
}

struct JestySearchField: View {
    let placeholder: String
    @Binding var text: String
    /// Lets a screen pin the field to the top while the keyboard is open.
    var isFocused: FocusState<Bool>.Binding? = nil

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(Theme.muted)
            textField
            if !text.isEmpty {
                Button {
                    text = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 14))
                        .foregroundStyle(Theme.muted)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Clear search")
            }
        }
        .padding(.horizontal, 12)
        .frame(height: 38)
        .background(Theme.surface, in: RoundedRectangle(cornerRadius: 11, style: .continuous))
    }

    @ViewBuilder
    private var textField: some View {
        let field = TextField(placeholder, text: $text)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .foregroundStyle(Theme.text)
        if let isFocused {
            field.focused(isFocused)
        } else {
            field
        }
    }
}

struct JestyPageHeader<Trailing: View>: View {
    let title: String
    var subtitle: String? = nil
    var onBack: (() -> Void)? = nil
    @ViewBuilder var trailing: () -> Trailing

    var body: some View {
        HStack(spacing: 10) {
            if let onBack {
                JestyIconButton(systemName: "chevron.left", help: "Back", action: onBack)
            }
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(.title3.weight(.bold))
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                if let subtitle, !subtitle.isEmpty {
                    Text(subtitle)
                        .font(.caption)
                        .foregroundStyle(Theme.muted)
                        .lineLimit(1)
                }
            }
            Spacer(minLength: 8)
            trailing()
        }
        .padding(.horizontal, 16)
        .padding(.top, 6)
        .padding(.bottom, 10)
    }
}

extension JestyPageHeader where Trailing == EmptyView {
    init(title: String, subtitle: String? = nil, onBack: (() -> Void)? = nil) {
        self.init(title: title, subtitle: subtitle, onBack: onBack) {
            EmptyView()
        }
    }
}

struct JestySheetHeader: View {
    let title: String
    var subtitle: String? = nil
    /// When set, the subtitle becomes a link (used to open the artist page).
    var onSubtitleTap: (() -> Void)? = nil
    let onClose: () -> Void

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(.headline)
                    .foregroundStyle(Theme.text)
                if let subtitle, !subtitle.isEmpty {
                    if let onSubtitleTap {
                        Button(action: onSubtitleTap) {
                            HStack(spacing: 3) {
                                Text(subtitle)
                                    .lineLimit(1)
                                Image(systemName: "chevron.right")
                                    .font(.system(size: 8, weight: .bold))
                            }
                            .font(.caption)
                            .foregroundStyle(Theme.secondary)
                        }
                        .buttonStyle(.plain)
                        .accessibilityHint("Open artist")
                    } else {
                        Text(subtitle)
                            .font(.caption)
                            .foregroundStyle(Theme.muted)
                    }
                }
            }
            Spacer(minLength: 8)
            JestyIconButton(systemName: "xmark", help: "Close", action: onClose)
        }
        .padding(.horizontal, 20)
        .padding(.top, 16)
        .padding(.bottom, 8)
    }
}

struct JestySection<Content: View>: View {
    let title: String?
    @ViewBuilder var content: () -> Content

    init(_ title: String? = nil, @ViewBuilder content: @escaping () -> Content) {
        self.title = title
        self.content = content
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let title {
                Text(title)
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(Theme.secondary)
                    .textCase(.uppercase)
                    .kerning(0.03)
            }
            content()
        }
    }
}
