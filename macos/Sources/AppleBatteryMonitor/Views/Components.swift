import BatteryKit
import SwiftUI

/// Drawing of the peripheral (trackpad, mouse or keyboard), light and dark versions.
struct DeviceIllustration: View {
    let kind: PeripheralKind
    var muted = false
    @Environment(\.colorScheme) private var scheme

    private var top: Color { scheme == .dark ? Color(white: 0.29) : Color(white: 0.993) }
    private var bottom: Color { scheme == .dark ? Color(white: 0.19) : Color(red: 0.89, green: 0.89, blue: 0.91) }
    private var edge: Color { scheme == .dark ? Color(white: 0.12) : Color(red: 0.79, green: 0.79, blue: 0.81) }
    private var rim: Color { scheme == .dark ? .white.opacity(0.09) : .black.opacity(0.08) }

    var body: some View {
        ZStack {
            switch kind {
            case .mouse: mouse
            case .keyboard: keyboard
            default: trackpad
            }
        }
        .frame(width: 150, height: 112)
        .saturation(muted ? 0 : 1)
        .opacity(muted ? 0.55 : 1)
        .accessibilityHidden(true)
    }

    private var surface: LinearGradient {
        LinearGradient(colors: [top, bottom], startPoint: .top, endPoint: .bottom)
    }

    private func shadow(width: CGFloat) -> some View {
        Ellipse()
            .fill(.black.opacity(scheme == .dark ? 0.4 : 0.14))
            .frame(width: width, height: 10)
            .blur(radius: 6)
    }

    private var trackpad: some View {
        ZStack {
            shadow(width: 140).offset(y: 50)
            RoundedRectangle(cornerRadius: 11, style: .continuous).fill(edge).frame(width: 136, height: 94).offset(y: 4)
            RoundedRectangle(cornerRadius: 11, style: .continuous).fill(surface).frame(width: 136, height: 95)
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .fill(LinearGradient(colors: [.white.opacity(scheme == .dark ? 0.1 : 0.55), .clear], startPoint: .topLeading, endPoint: .center))
                .frame(width: 136, height: 95)
            RoundedRectangle(cornerRadius: 11, style: .continuous).strokeBorder(rim, lineWidth: 1).frame(width: 136, height: 95)
        }
    }

    private var mouse: some View {
        ZStack {
            shadow(width: 70).offset(y: 52)
            Capsule().fill(edge).frame(width: 60, height: 100).offset(y: 4)
            Capsule().fill(LinearGradient(colors: [bottom, top, bottom], startPoint: .leading, endPoint: .trailing)).frame(width: 60, height: 100)
            Capsule().strokeBorder(rim, lineWidth: 1).frame(width: 60, height: 100)
            Rectangle().fill(rim).frame(width: 1, height: 34).offset(y: -30)
        }
    }

    private var keyboard: some View {
        ZStack {
            shadow(width: 150).offset(y: 34)
            RoundedRectangle(cornerRadius: 8, style: .continuous).fill(edge).frame(width: 150, height: 58).offset(y: 4)
            RoundedRectangle(cornerRadius: 8, style: .continuous).fill(surface).frame(width: 150, height: 58)
            VStack(spacing: 3) {
                ForEach(0..<4, id: \.self) { _ in
                    HStack(spacing: 3) {
                        ForEach(0..<12, id: \.self) { _ in
                            RoundedRectangle(cornerRadius: 2).fill(rim).frame(width: 8.5, height: 9)
                        }
                    }
                }
            }
            RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(rim, lineWidth: 1).frame(width: 150, height: 58)
        }
    }
}

/// Connection state chip.
struct StatusPill: View {
    let device: DeviceState

    var body: some View {
        HStack(spacing: 6) {
            Circle()
                .fill(device.connected ? Color.green : Color.secondary.opacity(0.6))
                .frame(width: 7, height: 7)
                .overlay(Circle().stroke(Color.green.opacity(device.connected ? 0.25 : 0), lineWidth: 4))
            Text(device.connected ? "Connecté · \(device.transport.label)" : "Déconnecté")
                .font(.system(size: 11.5, weight: .medium))
                .foregroundStyle(device.connected ? .primary : .secondary)
        }
        .padding(.horizontal, 10)
        .frame(height: 24)
        .background(Capsule().fill(.background.opacity(0.7)))
        .overlay(Capsule().strokeBorder(.separator.opacity(0.6), lineWidth: 0.5))
    }
}

/// Horizontal battery gauge.
struct BatteryMeter: View {
    let percent: Int?
    let color: Color

    var body: some View {
        GeometryReader { proxy in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.secondary.opacity(0.18))
                if let percent {
                    Capsule()
                        .fill(color.gradient)
                        .frame(width: max(5, proxy.size.width * CGFloat(percent) / 100))
                        .animation(.spring(response: 0.7, dampingFraction: 0.85), value: percent)
                }
            }
        }
        .frame(height: 10)
        .accessibilityElement()
        .accessibilityLabel("Niveau de batterie")
        .accessibilityValue(percent.map { "\($0) %" } ?? "inconnu")
    }
}

/// One "label — value" line of a card.
struct FactRow: View {
    let label: String
    let value: String

    var body: some View {
        HStack {
            Text(label).foregroundStyle(.secondary)
            Spacer()
            Text(value).fontWeight(.medium).monospacedDigit()
        }
        .font(.system(size: 12.5))
    }
}

/// Small battery used in device lists.
struct MiniBattery: View {
    let percent: Int
    let color: Color
    let current: Bool

    var body: some View {
        HStack(spacing: 6) {
            Text("\(percent) %").font(.system(size: 12, weight: .semibold)).monospacedDigit()
                .foregroundStyle(current ? .primary : .secondary)
            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: 3.5).strokeBorder(Color.secondary.opacity(0.7), lineWidth: 1.2).frame(width: 25, height: 12)
                RoundedRectangle(cornerRadius: 1.8).fill(current ? color : Color.secondary.opacity(0.6))
                    .frame(width: max(2, 21 * CGFloat(percent) / 100), height: 8).offset(x: 2)
            }
        }
    }
}

extension BatteryBand {
    var color: Color {
        switch self {
        case .normal: .green
        case .low: .orange
        case .critical: .red
        }
    }
}
