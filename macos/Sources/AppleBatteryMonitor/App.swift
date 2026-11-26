import AppKit
import BatteryKit
import SwiftUI

/// Menu bar only application (LSUIElement): no Dock icon, no main window.
struct AppleBatteryMonitorApp: App {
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
