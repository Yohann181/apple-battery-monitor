import AppKit
import BatteryKit
import SwiftUI

/// Menu bar only application (LSUIElement): no Dock icon, no main window.
struct AppleBatteryMonitorApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var monitor = Monitor.shared

    init() {
        Monitor.shared.start()
    }

    var body: some Scene {
        MenuBarExtra {
            PopoverView()
                .environmentObject(monitor)
        } label: {
            MenuBarLabel(monitor: monitor)
        }
        .menuBarExtraStyle(.window)
    }
}

/// What the menu bar shows: the battery glyph and/or the percentage of the primary device.
struct MenuBarLabel: View {
    @ObservedObject var monitor: Monitor

    var body: some View {
        let device = monitor.primary
        let current = device?.currentPercent
        let image = BatteryIcon.image(
            percent: current,
            band: device.map { monitor.band(for: $0) } ?? .normal,
            charging: device?.connected == true && device?.charging == true)
        let style = monitor.settings.menuBarStyle

        HStack(spacing: 4) {
            if style != .percent || current == nil {
                Image(nsImage: image).renderingMode(image.isTemplate ? .template : .original)
            }
            if style != .icon, let current {
                Text("\(current) %").monospacedDigit()
            }
        }
        .accessibilityLabel(device.map { d in d.currentPercent.map { "\(d.displayName), \($0) %" } ?? "\(d.displayName), déconnecté" } ?? "Apple Battery Monitor")
    }
}

/// Opens a regular window when the user launches the app again (Applications, Spotlight,
/// Launchpad) while it is running, and on the very first launch: the menu bar item can be hidden
/// behind the notch of recent MacBooks when the bar is crowded.
final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        let key = "hasShownWelcomeWindow"
        if !UserDefaults.standard.bool(forKey: key) {
            UserDefaults.standard.set(true, forKey: key)
            MainActor.assumeIsolated { DetailsWindow.show(monitor: Monitor.shared) }
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        MainActor.assumeIsolated { DetailsWindow.show(monitor: Monitor.shared) }
        return false
    }
}

/// The menu bar content in an ordinary window.
@MainActor
enum DetailsWindow {
    private static var window: NSWindow?

    static func show(monitor: Monitor) {
        if window == nil {
            let content = VStack(spacing: 0) {
                PopoverView()
                Text("L'icône de batterie se trouve dans la barre des menus, en haut à droite. Si vous ne la voyez pas, elle est peut-être masquée par l'encoche : retirez quelques icônes de la barre des menus (⌘ + glisser hors de la barre).")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .frame(width: 292)
                    .padding(.bottom, 12)
            }
            .environmentObject(monitor)
            let window = NSWindow(contentViewController: NSHostingController(rootView: content))
            window.title = "Apple Battery Monitor"
            window.styleMask = [.titled, .closable, .miniaturizable]
            window.isReleasedWhenClosed = false
            window.center()
            self.window = window
        }

        monitor.refresh()
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}
