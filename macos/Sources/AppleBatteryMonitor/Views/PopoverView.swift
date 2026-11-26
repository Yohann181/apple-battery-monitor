import AppKit
import BatteryKit
import SwiftUI

/// The window that opens from the menu bar.
struct PopoverView: View {
    @EnvironmentObject private var monitor: Monitor
    // @StateObject rather than @State: with the Command Line Tools alone, SwiftUI's @State macro
    // plugin is not available.
    @StateObject private var spin = SpinState()

    var body: some View {
        VStack(spacing: 0) {
            header
            if let device = monitor.primary {
                VStack(spacing: 12) {
                    hero(device)
                    BatteryCard(device: device, band: monitor.band(for: device))
                    others(excluding: device)
                }
                .padding(.horizontal, 14)
                .padding(.bottom, 14)
            } else {
                EmptyStateView()
            }
            Divider()
            footer
        }
        .frame(width: 320)
    }

    private var header: some View {
        HStack(spacing: 6) {
            Image(systemName: "battery.75percent").foregroundStyle(.secondary)
            Text("Batterie").font(.system(size: 13, weight: .semibold)).foregroundStyle(.secondary)
            Spacer()
            Button {
                withAnimation(.easeInOut(duration: 0.6)) { spin.turns += 1 }
                monitor.refresh()
            } label: {
                Image(systemName: "arrow.clockwise").rotationEffect(.degrees(Double(spin.turns) * 360))
            }
            .buttonStyle(IconButtonStyle())
            .help("Actualiser")
            Button {
                SettingsWindow.show(monitor: monitor)
            } label: {
                Image(systemName: "gearshape")
            }
            .buttonStyle(IconButtonStyle())
            .help("Réglages")
        }
        .padding(.leading, 14)
        .padding(.trailing, 8)
        .frame(height: 40)
    }

    private func hero(_ device: DeviceState) -> some View {
        VStack(spacing: 3) {
            DeviceIllustration(kind: device.kind, muted: !device.connected)
                .padding(.bottom, 6)
            Text(device.displayName)
                .font(.system(size: 17, weight: .semibold))
                .lineLimit(1)
            if device.modelName != device.displayName {
                Text(device.modelName).font(.system(size: 12)).foregroundStyle(.secondary)
            }
            StatusPill(device: device).padding(.top, 6)
        }
    }

    @ViewBuilder
    private func others(excluding primary: DeviceState) -> some View {
        let rest = monitor.devices.filter { $0.id != primary.id }
        if !rest.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Text("AUTRES APPAREILS")
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .padding(.leading, 4)
                VStack(spacing: 0) {
                    ForEach(Array(rest.enumerated()), id: \.element.id) { index, device in
                        if index > 0 { Divider().padding(.leading, 12) }
                        Button {
                            monitor.update { $0.primaryDeviceID = device.id }
                        } label: {
                            HStack {
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(device.displayName).font(.system(size: 12.5, weight: .medium)).lineLimit(1)
                                    Text(device.connected ? device.kind.label : "Déconnecté")
                                        .font(.system(size: 11)).foregroundStyle(.secondary)
                                }
                                Spacer()
                                MiniBattery(percent: device.percent, color: monitor.band(for: device).color, current: device.connected)
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 8)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help("Afficher cet appareil dans la barre des menus")
                    }
                }
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(.background.opacity(0.55)))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(.separator.opacity(0.5), lineWidth: 0.5))
            }
        }
    }

    private var footer: some View {
        HStack {
            Button("Réglages Bluetooth…") { openBluetoothSettings() }
                .buttonStyle(.link)
            Spacer()
            Button("Quitter") { NSApp.terminate(nil) }
                .buttonStyle(.borderless)
                .foregroundStyle(.secondary)
        }
        .font(.system(size: 12.5))
        .padding(.horizontal, 14)
        .frame(height: 38)
    }
}

/// The level card.
struct BatteryCard: View {
    let device: DeviceState
    let band: BatteryBand

    private var color: Color {
        if !device.connected { return .secondary }
        if device.charging { return .green }
        return band.color
    }

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            VStack(alignment: .leading, spacing: 11) {
                HStack(alignment: .lastTextBaseline, spacing: 2) {
                    Text("\(device.percent)")
                        .font(.system(size: 44, weight: .semibold, design: .rounded))
                        .monospacedDigit()
                        .foregroundStyle(device.connected ? (band == .normal || device.charging ? Color.primary : band.color) : Color.secondary)
                    Text("%")
                        .font(.system(size: 21, weight: .medium, design: .rounded))
                        .foregroundStyle(.secondary)
                    Spacer()
                    if device.connected {
                        Label(device.charging ? "Alimenté" : "Sur batterie", systemImage: device.charging ? "bolt.fill" : "battery.50percent")
                            .labelStyle(.titleAndIcon)
                            .font(.system(size: 12, weight: .medium))
                            .foregroundStyle(device.charging ? Color.green : Color.secondary)
                    }
                }

                BatteryMeter(percent: device.percent, color: color)

                if !device.connected {
                    Label("Dernière valeur connue, \(Formatting.relative(device.lastSeen, now: context.date))", systemImage: "clock")
                        .font(.system(size: 11.5))
                        .foregroundStyle(.secondary)
                }

                VStack(spacing: 8) {
                    if device.connected {
                        Divider()
                        FactRow(label: "Lu", value: Formatting.relative(device.readAt, now: context.date))
                    }
                    Divider()
                    FactRow(label: "Niveau modifié", value: Formatting.relative(device.changedAt, now: context.date))
                    Divider()
                    FactRow(label: "Source", value: "macOS")
                }
            }
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(.background.opacity(0.6)))
        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(.separator.opacity(0.5), lineWidth: 0.5))
    }
}

/// Shown when no Apple peripheral has ever reported a battery level.
struct EmptyStateView: View {
    var body: some View {
        VStack(spacing: 8) {
            DeviceIllustration(kind: .trackpad, muted: true)
            Text("Aucun appareil détecté").font(.system(size: 15, weight: .semibold))
            Text("Connectez votre Magic Trackpad en Bluetooth : il apparaîtra ici automatiquement.")
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 250)
            Button("Ouvrir les réglages Bluetooth") { openBluetoothSettings() }
                .buttonStyle(.borderedProminent)
                .controlSize(.regular)
                .padding(.top, 6)
        }
        .padding(.vertical, 22)
        .padding(.horizontal, 14)
    }
}

/// Rotation of the refresh arrow.
final class SpinState: ObservableObject {
    @Published var turns = 0
}

/// Small round button for the header.
struct IconButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 13, weight: .medium))
            .foregroundStyle(.secondary)
            .frame(width: 28, height: 28)
            .background(Circle().fill(Color.primary.opacity(configuration.isPressed ? 0.12 : 0.0001)))
            .contentShape(Circle())
    }
}

func openBluetoothSettings() {
    for path in ["x-apple.systempreferences:com.apple.BluetoothSettings", "x-apple.systempreferences:com.apple.Bluetooth-Settings.extension"] {
        if let url = URL(string: path), NSWorkspace.shared.open(url) { return }
    }
}
