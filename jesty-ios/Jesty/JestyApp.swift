import SwiftUI

@main
struct JestyApp: App {
    @UIApplicationDelegateAdaptor(JestyAppDelegate.self) private var appDelegate

    var body: some Scene {
        WindowGroup {
            RootView()
        }
    }
}
