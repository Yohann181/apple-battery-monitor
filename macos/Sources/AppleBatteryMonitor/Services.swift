import AppKit
import BatteryKit
import Foundation
import ServiceManagement
@preconcurrency import UserNotifications

/// Native macOS notifications. Permission is requested the first time a notification is
/// actually needed (or when the user presses "Tester"), never at launch.
@MainActor
final class Notifier: NSObject, UNUserNotificationCenterDelegate {
    private(set) var isDenied = false

    /// Notifications need a real application bundle (not a bare executable during development).
    private var available: Bool { Bundle.main.bundleIdentifier != nil && Bundle.main.bundleURL.pathExtension == "app" }

    private var center: UNUserNotificationCenter? {
        guard available else { return nil }
        let center = UNUserNotificationCenter.current()
        if center.delegate == nil { center.delegate = self }
        return center
    }

    func show(_ alert: BatteryAlert) {
        let percent = alert.decision.percent
        let (title, body): (String, String) = switch alert.decision.level {
        case .critical: ("Batterie critique — \(percent) %", "\(alert.deviceName) va bientôt s'éteindre. Branchez le câble maintenant.")
        case .important: ("Batterie très faible — \(percent) %", "\(alert.deviceName) : rechargez dès que possible.")
        case .warning: ("Batterie faible — \(percent) %", "\(alert.deviceName) : pensez à recharger prochainement.")
        }

        post(id: "battery-\(alert.deviceID)-\(alert.decision.level.rawValue)", title: title, body: body,
             critical: alert.decision.level == .critical)
    }

    func showTest() {
        post(id: "test", title: "Notification de test", body: "Les alertes de batterie s'afficheront ainsi.", critical: false)
    }

    func refreshStatus(_ done: @escaping @MainActor () -> Void) {
        guard let center else { return }
        center.getNotificationSettings { settings in
            let denied = settings.authorizationStatus == .denied
            Task { @MainActor in
                self.isDenied = denied
                done()
            }
        }
    }

    private func post(id: String, title: String, body: String, critical: Bool) {
        guard let center else { return }
        Task { @MainActor in
            let granted = (try? await center.requestAuthorization(options: [.alert, .sound])) ?? false
            self.isDenied = !granted
            guard granted else { return }
            let content = UNMutableNotificationContent()
            content.title = title
            content.body = body
            content.sound = .default
            content.interruptionLevel = critical ? .timeSensitive : .active
            try? await center.add(UNNotificationRequest(identifier: id, content: content, trigger: nil))
        }
    }

    // A menu bar app is often "active": show banners anyway.
    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification,
                                            withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void) {
        completionHandler([.banner, .sound, .list])
    }
}

/// "Open at login" through SMAppService (macOS 13+): visible and controllable in
/// System Settings › General › Login Items.
enum LaunchAtLogin {
    enum State: Equatable {
        case enabled, disabled, requiresApproval, unavailable
    }

    static func status() -> State {
        guard Bundle.main.bundleURL.pathExtension == "app" else { return .unavailable }
        return switch SMAppService.mainApp.status {
        case .enabled: .enabled
        case .requiresApproval: .requiresApproval
        case .notFound: .unavailable
        default: .disabled
        }
    }

    static func set(_ enabled: Bool) {
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
        } catch {
            NSLog("Ouverture à la connexion : \(error.localizedDescription)")
        }
    }

    static func openSystemSettings() {
        SMAppService.openSystemSettingsLoginItems()
    }
}

/// Text report for troubleshooting, Bluetooth addresses masked.
enum Diagnostics {
    @MainActor
    static func export(monitor: Monitor) {
        var lines: [String] = []
        let info = Bundle.main.infoDictionary
        lines.append("Apple Battery Monitor (macOS) — rapport de diagnostic")
        lines.append("Généré le \(Date().formatted(date: .complete, time: .standard))")
        lines.append("")
        lines.append("Application : \(info?["CFBundleShortVersionString"] as? String ?? "dev")")
        lines.append("macOS : \(ProcessInfo.processInfo.operatingSystemVersionString)")
        lines.append("Ouverture à la connexion : \(monitor.launchAtLogin)")
        lines.append("Notifications refusées : \(monitor.notificationsBlocked ? "oui" : "non")")
        let n = monitor.settings.notifications
        lines.append("Seuils : \(n.warning.percent) / \(n.important.percent) / \(n.critical.percent) % (alertes \(n.enabled ? "actives" : "désactivées"))")
        lines.append("")
        lines.append("== Appareils suivis (\(monitor.devices.count))")
        for d in monitor.devices {
            lines.append("- \(d.displayName) [\(mask(d.id))] PID 0x\(String(d.productID, radix: 16)) \(d.kind.rawValue)")
            lines.append("    \(d.connected ? "connecté" : "déconnecté") via \(d.transport.label), \(d.percent) %\(d.charging ? " (alimenté)" : ""), flags=\(d.statusFlags.map(String.init) ?? "—")")
            lines.append("    lu \(d.readAt.formatted()), modifié \(d.changedAt.formatted()), vu \(d.lastSeen.formatted())")
        }
        lines.append("")
        lines.append("== Registre IOKit (\(RegistryParser.serviceClass))")
        for entry in RegistryMonitor.rawEntries() {
            lines.append("- entrée \(entry.registryID)")
            for key in entry.properties.keys.sorted() where interestingKeys.contains(key) {
                lines.append("    \(key) = \(mask("\(entry.properties[key]!)"))")
            }
        }

        let folder = FileManager.default.urls(for: .desktopDirectory, in: .userDomainMask).first ?? FileManager.default.temporaryDirectory
        let stamp = Date().formatted(.iso8601.year().month().day().time(includingFractionalSeconds: false)).replacingOccurrences(of: ":", with: "")
        let url = folder.appendingPathComponent("Apple Battery Monitor - diagnostic \(stamp).txt")
        try? lines.joined(separator: "\n").write(to: url, atomically: true, encoding: .utf8)
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }

    private static let interestingKeys: Set<String> = [
        "Product", "ProductID", "VendorID", "VendorIDSource", "Transport", "BatteryPercent", "BatteryStatusFlags",
        "Built-In", "DeviceAddress", "SerialNumber", "PrimaryUsage", "PrimaryUsagePage", "VersionNumber",
    ]

    /// Keeps the last two bytes of anything that looks like a Bluetooth address.
    static func mask(_ text: String) -> String {
        let pattern = #"([0-9A-Fa-f]{2}[:-]?){4}([0-9A-Fa-f]{2}[:-]?[0-9A-Fa-f]{2})"#
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return text }
        let range = NSRange(text.startIndex..., in: text)
        return regex.stringByReplacingMatches(in: text, range: range, withTemplate: "xx:xx:xx:xx:$2")
    }
}
