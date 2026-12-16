import AVKit
import SwiftUI

/// The system AirPlay route picker, styled like the rest of the player. It lets
/// the listener send playback to an AirPlay speaker, Apple TV or another
/// AirPlay-compatible output without leaving the now playing sheet.
struct AirPlayRoutePicker: UIViewRepresentable {
    var tint: UIColor = UIColor(Theme.secondary)
    var activeTint: UIColor = UIColor(Theme.accent)

    func makeUIView(context: Context) -> AVRoutePickerView {
        let picker = AVRoutePickerView()
        picker.prioritizesVideoDevices = false
        picker.backgroundColor = .clear
        picker.tintColor = tint
        picker.activeTintColor = activeTint
        return picker
    }

    func updateUIView(_ picker: AVRoutePickerView, context: Context) {
        picker.tintColor = tint
        picker.activeTintColor = activeTint
    }
}
