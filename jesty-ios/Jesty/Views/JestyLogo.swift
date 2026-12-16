import SwiftUI

/// The Jesty mark drawn as a vector so it stays crisp at any size and never
/// needs a bitmap (or a background behind it).
struct JestyLogoMark: Shape {
    /// Bounding box of the artwork inside the 1024×1024 design grid.
    private static let design = CGRect(x: 128, y: 190, width: 662, height: 705)

    func path(in rect: CGRect) -> Path {
        let design = Self.design
        let scale = min(rect.width / design.width, rect.height / design.height)
        let originX = rect.midX - design.width * scale / 2 - design.minX * scale
        let originY = rect.midY - design.height * scale / 2 - design.minY * scale

        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint {
            CGPoint(x: originX + x * scale, y: originY + y * scale)
        }

        var path = Path()

        // Two wedges hanging from the top bar.
        path.move(to: p(445, 190))
        path.addLine(to: p(694, 190))
        path.addLine(to: p(570, 370))
        path.closeSubpath()

        path.move(to: p(737, 190))
        path.addLine(to: p(790, 190))
        path.addLine(to: p(762, 256))
        path.closeSubpath()

        // The little bell dot.
        path.addEllipse(in: CGRect(
            x: originX + 194 * scale,
            y: originY + 449 * scale,
            width: 124 * scale,
            height: 124 * scale
        ))

        // The ribbon J.
        path.move(to: p(570, 405))
        path.addLine(to: p(722, 190))
        path.addLine(to: p(757, 300))
        path.addLine(to: p(757, 660))
        path.addCurve(to: p(520, 895), control1: p(757, 800), control2: p(650, 895))
        path.addCurve(to: p(300, 790), control1: p(420, 895), control2: p(340, 850))
        path.addCurve(to: p(128, 798), control1: p(260, 760), control2: p(200, 780))
        path.addCurve(to: p(257, 592), control1: p(180, 750), control2: p(220, 690))
        path.addLine(to: p(290, 665))
        path.addCurve(to: p(460, 748), control1: p(330, 710), control2: p(390, 748))
        path.addCurve(to: p(570, 665), control1: p(530, 745), control2: p(570, 700))
        path.closeSubpath()

        // The inner crescent that cuts the bell.
        path.move(to: p(330, 610))
        path.addCurve(to: p(535, 695), control1: p(360, 670), control2: p(430, 715))
        path.addCurve(to: p(440, 720), control1: p(510, 715), control2: p(470, 722))
        path.addCurve(to: p(325, 668), control1: p(380, 715), control2: p(340, 690))
        path.closeSubpath()

        return path
    }
}

/// Shown while the app boots, matching `UILaunchScreen` pixel-for-pixel so
/// tapping the app icon goes straight into the mark with a subtle spinner.
struct JestySplashView: View {
    var body: some View {
        ZStack {
            Theme.background

            JestyLogoMark()
                .fill(Theme.accent)
                .frame(width: 112, height: 112)

            ProgressView()
                .progressViewStyle(.circular)
                .tint(Theme.secondary)
                .controlSize(.regular)
                .offset(y: 96)
        }
        .ignoresSafeArea()
        .accessibilityHidden(true)
    }
}
