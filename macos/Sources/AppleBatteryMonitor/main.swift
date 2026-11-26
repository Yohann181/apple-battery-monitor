import AppKit
import Foundation

// Development aid: `AppleBatteryMonitor --render-previews <folder>` draws every screen with sample
// data into PNG files and exits, so the interface can be reviewed without a Magic Trackpad.
// Sample data is never used by the application itself.
if let index = CommandLine.arguments.firstIndex(of: "--render-previews") {
    let folder = CommandLine.arguments.count > index + 1 ? CommandLine.arguments[index + 1] : "previews"
    MainActor.assumeIsolated {
        PreviewRenderer.renderAll(to: URL(fileURLWithPath: folder, isDirectory: true))
    }
    exit(0)
}

// Installation aid: `AppleBatteryMonitor --enable-launch-at-login` registers the app as a login
// item (same as the toggle in Settings) and exits.
if CommandLine.arguments.contains("--enable-launch-at-login") {
    MainActor.assumeIsolated {
        LaunchAtLogin.set(true)
        print("Ouverture à la connexion : \(LaunchAtLogin.status())")
    }
    exit(0)
}

AppleBatteryMonitorApp.main()
