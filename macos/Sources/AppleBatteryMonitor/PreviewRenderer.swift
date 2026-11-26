import AppKit
import BatteryKit
import SwiftUI

/// Renders the interface with sample data into PNG files (light and dark), through real AppKit
/// hosting so native controls (switches, steppers, pickers) are drawn as they are on screen.
@MainActor
enum PreviewRenderer {
    static func renderAll(to folder: URL) {
        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)

        let now = Date()
        func device(_ id: String, _ name: String, pid: Int, kind: PeripheralKind, percent: Int, connected: Bool = true,
                    transport: PeripheralTransport = .bluetooth, read: TimeInterval = 12, seen: TimeInterval = 12) -> DeviceState {
            DeviceState(id: id, product: name, productID: pid, kind: kind, transport: transport, percent: percent,
                        charging: transport == .usb, statusFlags: 0, readAt: now.addingTimeInterval(-(connected ? read : seen)),
                        changedAt: now.addingTimeInterval(-1800), connected: connected,
                        lastSeen: now.addingTimeInterval(-seen), alerts: AlertMemory())
        }

        let trackpad = device("bt-1", "Magic Trackpad", pid: 0x0324, kind: .trackpad, percent: 76)
        let scenarios: [(String, [DeviceState])] = [
            ("normal", [trackpad]),
            ("charge-usb", [device("bt-1", "Magic Trackpad", pid: 0x0324, kind: .trackpad, percent: 54, transport: .usb)]),
            ("faible", [device("bt-1", "Magic Trackpad", pid: 0x0324, kind: .trackpad, percent: 18)]),
            ("critique", [device("bt-1", "Magic Trackpad", pid: 0x0324, kind: .trackpad, percent: 4)]),
            ("deconnecte", [device("bt-1", "Magic Trackpad", pid: 0x0324, kind: .trackpad, percent: 76, connected: false, seen: 7600)]),
            ("aucun", []),
            ("plusieurs", [
                trackpad,
                device("bt-2", "Magic Mouse", pid: 0x0323, kind: .mouse, percent: 17),
                device("bt-3", "Magic Keyboard", pid: 0x029A, kind: .keyboard, percent: 88, connected: false, seen: 172_800),
            ]),
        ]

        for (name, devices) in scenarios {
            let monitor = Monitor(preview: devices, refreshedAt: now)
            for dark in [false, true] {
                let view = PopoverView()
                    .environmentObject(monitor)
                    .background(Color(nsColor: .windowBackgroundColor))
                write(view, to: folder.appendingPathComponent("popover-\(name)-\(dark ? "sombre" : "clair").png"), dark: dark)
            }
        }

        let settingsMonitor = Monitor(preview: [trackpad], refreshedAt: now)
        for dark in [false, true] {
            write(SettingsView().environmentObject(settingsMonitor), to: folder.appendingPathComponent("reglages-\(dark ? "sombre" : "clair").png"), dark: dark)
        }

        // Menu bar glyphs on light and dark bars.
        let settings = NotificationSettings()
        let glyphs: [(String, Int?, Bool)] = [("76", 76, false), ("18", 18, false), ("4", 4, false), ("charge", 54, true), ("aucun", nil, false)]
        for (name, percent, charging) in glyphs {
            let image = BatteryIcon.image(percent: percent, band: percent.map { BatteryBand.classify($0, settings: settings) } ?? .normal, charging: charging)
            for dark in [false, true] {
                let bar = MenuBarSample(image: image, percent: percent)
                write(bar, to: folder.appendingPathComponent("barre-\(name)-\(dark ? "sombre" : "clair").png"), dark: dark)
            }
        }

        print("Aperçus enregistrés dans \(folder.path)")
    }

    private static func write<V: View>(_ view: V, to url: URL, dark: Bool) {
        let host = NSHostingView(rootView: view)
        host.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        let size = host.fittingSize
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless], backing: .buffered, defer: false)
        window.appearance = host.appearance
        window.contentView = host
        host.frame = NSRect(origin: .zero, size: size)
        host.layoutSubtreeIfNeeded()
        RunLoop.current.run(until: Date().addingTimeInterval(0.05)) // let SwiftUI settle

        guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
        host.cacheDisplay(in: host.bounds, to: rep)
        if let data = rep.representation(using: .png, properties: [:]) {
            try? data.write(to: url)
        }
    }
}

/// A slice of menu bar with the item, as macOS would draw it.
private struct MenuBarSample: View {
    let image: NSImage
    let percent: Int?

    var body: some View {
        HStack(spacing: 4) {
            Image(systemName: "wifi")
            Spacer().frame(width: 10)
            Image(nsImage: image).renderingMode(image.isTemplate ? .template : .original)
            if let percent { Text("\(percent) %").monospacedDigit() }
            Spacer().frame(width: 10)
            Text("ven. 27 nov. 08:42")
        }
        .font(.system(size: 13))
        .padding(.horizontal, 12)
        .frame(height: 24)
        .background(Color(nsColor: .windowBackgroundColor))
    }
}
