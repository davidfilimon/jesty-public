import SwiftUI

enum Theme {
    static let background = Color(hex: 0x121214)
    static let surface = Color(hex: 0x1C1C20)
    static let surfaceElevated = Color(hex: 0x232328)
    static let accent = Color(hex: 0xFA243C)
    static let success = Color(hex: 0x35C759)
    /// Swipe actions never destroy anything, so they stay away from the red
    /// accent: green sends a track to the end of the queue, violet plays it next.
    static let swipeQueue = Color(hex: 0x35C759)
    static let swipeNext = Color(hex: 0x7B61FF)
    static let text = Color(hex: 0xF5F5F7)
    static let secondary = Color(hex: 0xA1A1AA)
    static let muted = Color(hex: 0x6E6E77)
    static let line = Color.white.opacity(0.08)
}

extension Color {
    init(hex: UInt32) {
        let red = Double((hex >> 16) & 0xFF) / 255
        let green = Double((hex >> 8) & 0xFF) / 255
        let blue = Double(hex & 0xFF) / 255
        self.init(red: red, green: green, blue: blue)
    }
}

func durationText(_ seconds: Double) -> String {
    guard seconds.isFinite, seconds >= 0 else {
        return "0:00"
    }
    let total = Int(seconds.rounded())
    return String(format: "%d:%02d", total / 60, total % 60)
}
