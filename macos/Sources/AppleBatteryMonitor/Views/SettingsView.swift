import AppKit
import BatteryKit
import SwiftUI

/// Preferences, in a regular window (opened from the popover's gear).
struct SettingsView: View {
    @EnvironmentObject private var monitor: Monitor

    var body: some View {
        Form {
            Section {
                Toggle("Alertes de batterie faible", isOn: binding(\.notifications.enabled))
                ThresholdRow(level: .warning, title: "Avertissement", subtitle: "Batterie faible", color: .yellow)
                ThresholdRow(level: .important, title: "Important", subtitle: "Batterie très faible", color: .orange)
                ThresholdRow(level: .critical, title: "Critique", subtitle: "Notification urgente", color: .red)
                HStack(alignment: .firstTextBaseline) {
                    Text("Une seule notification par seuil : rien ne se répète tant que la batterie n'a pas été rechargée.")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    Button("Tester") { monitor.testNotification() }
                }
                if monitor.notificationsBlocked {
                    HStack {
                        Label("Notifications refusées pour cette app", systemImage: "exclamationmark.triangle.fill")
                            .foregroundStyle(.orange)
                        Spacer()
                        Button("Réglages Système…") {
                            if let url = URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension") {
                                NSWorkspace.shared.open(url)
                            }
                        }
                    }
                }
            } header: {
                Text("Notifications")
            }

            Section {
                Picker("Affichage", selection: binding(\.menuBarStyle)) {
                    ForEach(MenuBarStyle.allCases, id: \.self) { Text($0.label).tag($0) }
                }
                .pickerStyle(.segmented)
                Picker("Appareil affiché", selection: binding(\.primaryDeviceID)) {
                    Text("Automatique (trackpad en priorité)").tag(String?.none)
                    ForEach(monitor.devices) { device in
                        Text(device.displayName + (device.connected ? "" : " — déconnecté")).tag(String?.some(device.id))
                    }
                }
            } header: {
                Text("Barre des menus")
            }

            Section {
                Toggle("Ouvrir à la connexion", isOn: Binding(
                    get: { monitor.launchAtLogin == .enabled || monitor.launchAtLogin == .requiresApproval },
                    set: { monitor.setLaunchAtLogin($0) }))
                    .disabled(monitor.launchAtLogin == .unavailable)
                if monitor.launchAtLogin == .requiresApproval {
                    HStack {
                        Text("À autoriser dans Réglages Système › Général › Ouverture").font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button("Ouvrir…") { LaunchAtLogin.openSystemSettings() }
                    }
                }
                Picker("Lecture du niveau", selection: binding(\.refreshIntervalSeconds)) {
                    Text("Toutes les 30 s").tag(30)
                    Text("Toutes les minutes").tag(60)
                    Text("Toutes les 2 min").tag(120)
                    Text("Toutes les 5 min").tag(300)
                }
            } header: {
                Text("Général")
            } footer: {
                Text("macOS mesure lui-même la batterie de vos appareils ; l'application relit simplement cette valeur, sans aucune activité Bluetooth supplémentaire. Les connexions et déconnexions sont détectées instantanément.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }

            Section {
                Button("Exporter un diagnostic sur le Bureau") { Diagnostics.export(monitor: monitor) }
                Button("Ouvrir les réglages Bluetooth") { openBluetoothSettings() }
            } header: {
                Text("Assistance")
            }

            Section {
                LabeledContent("Version", value: Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "développement")
                Text("Logiciel indépendant, non affilié à Apple Inc. Magic Trackpad est une marque d'Apple Inc.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            } header: {
                Text("À propos")
            }
        }
        .formStyle(.grouped)
        .frame(width: 480)
        .fixedSize(horizontal: false, vertical: true)
        .onAppear {
            monitor.reloadLaunchAtLoginStatus()
            monitor.refreshNotificationStatus()
        }
    }

    private func binding<T>(_ path: WritableKeyPath<AppSettings, T>) -> Binding<T> {
        Binding(get: { monitor.settings[keyPath: path] }, set: { value in monitor.update { $0[keyPath: path] = value } })
    }
}

/// One notification threshold: colour dot, name, value stepper, on/off.
struct ThresholdRow: View {
    @EnvironmentObject private var monitor: Monitor
    let level: AlertLevel
    let title: String
    let subtitle: String
    let color: Color

    private var keyPath: WritableKeyPath<NotificationSettings, Threshold> {
        switch level {
        case .warning: \.warning
        case .important: \.important
        case .critical: \.critical
        }
    }

    var body: some View {
        let threshold = monitor.settings.notifications[keyPath: keyPath]
        HStack(spacing: 10) {
            Circle().fill(color).frame(width: 8, height: 8)
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                Text(subtitle).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            HStack(spacing: 4) {
                Text("\(threshold.percent) %").monospacedDigit().frame(minWidth: 38, alignment: .trailing)
                Stepper("Seuil \(title)", value: Binding(
                    get: { threshold.percent },
                    set: { value in monitor.update { $0.notifications[keyPath: keyPath].percent = value } }),
                        in: monitor.settings.range(for: level))
                    .labelsHidden()
            }
            .opacity(threshold.enabled ? 1 : 0.4)
            Toggle("", isOn: Binding(
                get: { threshold.enabled },
                set: { value in monitor.update { $0.notifications[keyPath: keyPath].enabled = value } }))
                .labelsHidden()
                .toggleStyle(.switch)
                .controlSize(.small)
        }
        .disabled(!monitor.settings.notifications.enabled)
    }
}

/// The preferences window, created on demand (a menu bar app has no main window).
@MainActor
enum SettingsWindow {
    private static var window: NSWindow?

    static func show(monitor: Monitor) {
        if window == nil {
            let host = NSHostingController(rootView: SettingsView().environmentObject(monitor))
            let window = NSWindow(contentViewController: host)
            window.title = "Réglages — Apple Battery Monitor"
            window.styleMask = [.titled, .closable, .miniaturizable]
            window.isReleasedWhenClosed = false
            window.center()
            self.window = window
        }

        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}
