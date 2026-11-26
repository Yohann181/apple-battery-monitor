import Foundation

/// Peripheral family: drives the illustration and the wording.
public enum PeripheralKind: String, Codable, Sendable, CaseIterable {
    case trackpad, mouse, keyboard, other

    public var label: String {
        switch self {
        case .trackpad: "Trackpad"
        case .mouse: "Souris"
        case .keyboard: "Clavier"
        case .other: "Appareil"
        }
    }
}

/// How the peripheral is attached to the Mac.
public enum PeripheralTransport: String, Codable, Sendable {
    case bluetooth, bluetoothLE, usb, other

    public init(registryValue: String?) {
        switch registryValue?.lowercased() {
        case "bluetooth": self = .bluetooth
        case "bluetooth low energy", "bluetoothle", "btle": self = .bluetoothLE
        case "usb": self = .usb
        default: self = .other
        }
    }

    public var label: String {
        switch self {
        case .bluetooth: "Bluetooth"
        case .bluetoothLE: "Bluetooth LE"
        case .usb: "USB"
        case .other: "Connecté"
        }
    }
}

/// One battery value published by macOS for a connected peripheral.
public struct PeripheralReading: Sendable, Equatable {
    /// Stable identity (Bluetooth address when available).
    public var id: String
    /// Name macOS gives the product ("Magic Trackpad").
    public var product: String
    public var vendorID: Int
    public var productID: Int
    public var kind: PeripheralKind
    public var transport: PeripheralTransport
    /// 1–100.
    public var percent: Int
    /// Raw status flags from the registry, kept for diagnostics only (their meaning is not documented).
    public var statusFlags: Int?

    /// Plugged into the Mac by cable: it is being powered. The only charging signal that is certain.
    public var isCharging: Bool { transport == .usb }

    public init(id: String, product: String, vendorID: Int, productID: Int, kind: PeripheralKind,
                transport: PeripheralTransport, percent: Int, statusFlags: Int? = nil) {
        self.id = id
        self.product = product
        self.vendorID = vendorID
        self.productID = productID
        self.kind = kind
        self.transport = transport
        self.percent = percent
        self.statusFlags = statusFlags
    }
}

/// Apple peripherals with a battery, by product id (numeric facts from Linux's hid-ids.h).
public enum PeripheralCatalog {
    public static let appleVendorIDs: Set<Int> = [0x004C, 0x05AC]

    private static let models: [Int: (name: String, kind: PeripheralKind)] = [
        0x0265: ("Magic Trackpad 2", .trackpad),
        0x0324: ("Magic Trackpad (USB‑C)", .trackpad),
        0x030E: ("Magic Trackpad", .trackpad),
        0x0269: ("Magic Mouse 2", .mouse),
        0x0323: ("Magic Mouse (USB‑C)", .mouse),
        0x030D: ("Magic Mouse", .mouse),
        0x0267: ("Magic Keyboard", .keyboard),
        0x026C: ("Magic Keyboard avec pavé numérique", .keyboard),
        0x029C: ("Magic Keyboard", .keyboard),
        0x029A: ("Magic Keyboard avec Touch ID", .keyboard),
        0x029F: ("Magic Keyboard avec Touch ID et pavé numérique", .keyboard),
        0x0320: ("Magic Keyboard (USB‑C)", .keyboard),
        0x0321: ("Magic Keyboard avec Touch ID (USB‑C)", .keyboard),
        0x0322: ("Magic Keyboard avec Touch ID et pavé numérique (USB‑C)", .keyboard),
    ]

    public static func model(productID: Int) -> (name: String, kind: PeripheralKind)? { models[productID] }

    /// Kind from the product id, then from the name macOS reports.
    public static func kind(productID: Int, product: String) -> PeripheralKind {
        if let model = models[productID] { return model.kind }
        let name = product.lowercased()
        if name.contains("trackpad") { return .trackpad }
        if name.contains("mouse") || name.contains("souris") { return .mouse }
        if name.contains("keyboard") || name.contains("clavier") { return .keyboard }
        return .other
    }
}
