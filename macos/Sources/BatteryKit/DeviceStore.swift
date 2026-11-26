import Foundation

/// Everything known about one peripheral, connected or not.
public struct DeviceState: Codable, Sendable, Equatable, Identifiable {
    public var id: String
    public var product: String
    public var productID: Int
    public var kind: PeripheralKind
    public var transport: PeripheralTransport
    /// Last level macOS reported.
    public var percent: Int
    public var charging: Bool
    public var statusFlags: Int?
    /// When this application last read the level (macOS refreshes it on its own schedule).
    public var readAt: Date
    /// When the level last changed.
    public var changedAt: Date
    public var connected: Bool
    /// When the device was last seen connected.
    public var lastSeen: Date
    public var alerts: AlertMemory

    public init(id: String, product: String, productID: Int, kind: PeripheralKind, transport: PeripheralTransport,
                percent: Int, charging: Bool, statusFlags: Int?, readAt: Date, changedAt: Date, connected: Bool,
                lastSeen: Date, alerts: AlertMemory) {
        self.id = id
        self.product = product
        self.productID = productID
        self.kind = kind
        self.transport = transport
        self.percent = percent
        self.charging = charging
        self.statusFlags = statusFlags
        self.readAt = readAt
        self.changedAt = changedAt
        self.connected = connected
        self.lastSeen = lastSeen
        self.alerts = alerts
    }

    /// Name shown to the user: what macOS reports for the product.
    public var displayName: String { product }

    public var modelName: String { PeripheralCatalog.model(productID: productID)?.name ?? product }

    /// The level to present as current, or nil. While disconnected the last value is only "last known".
    public var currentPercent: Int? { connected ? percent : nil }
}

/// A notification the application must show.
public struct BatteryAlert: Sendable, Equatable {
    public var deviceID: String
    public var deviceName: String
    public var kind: PeripheralKind
    public var decision: AlertDecision
}

/// Persisted between launches: last known levels and alert memory.
public struct StoreState: Codable, Sendable, Equatable {
    public var devices: [DeviceState]

    public init(devices: [DeviceState] = []) {
        self.devices = devices
    }
}

/// Tracks peripherals across registry reads: connections, disconnections, last known values and
/// alerts. Pure logic (time is a parameter), unit-tested.
public final class DeviceStore {
    public static let maxRemembered = 8

    public private(set) var devices: [String: DeviceState] = [:]

    public init(state: StoreState? = nil) {
        for device in state?.devices ?? [] {
            var restored = device
            restored.connected = false // only a fresh registry read can say it is connected
            devices[device.id] = restored
        }
    }

    /// Applies one complete registry read (every peripheral currently connected).
    /// - Returns: the notifications to show.
    @discardableResult
    public func apply(_ readings: [PeripheralReading], at now: Date, notifications: NotificationSettings) -> [BatteryAlert] {
        var alerts: [BatteryAlert] = []
        let present = Set(readings.map(\.id))

        for id in devices.keys where !present.contains(id) {
            devices[id]?.connected = false
        }

        for reading in readings {
            var device = devices[reading.id] ?? DeviceState(
                id: reading.id, product: reading.product, productID: reading.productID, kind: reading.kind,
                transport: reading.transport, percent: reading.percent, charging: reading.isCharging,
                statusFlags: reading.statusFlags, readAt: now, changedAt: now, connected: true, lastSeen: now,
                alerts: AlertMemory())

            if device.percent != reading.percent || device.charging != reading.isCharging {
                device.changedAt = now
            }

            device.product = reading.product
            device.productID = reading.productID
            device.kind = reading.kind
            device.transport = reading.transport
            device.percent = reading.percent
            device.charging = reading.isCharging
            device.statusFlags = reading.statusFlags
            device.readAt = now
            device.lastSeen = now
            device.connected = true

            let (memory, decision) = AlertPolicy.evaluate(
                memory: device.alerts, percent: reading.percent, charging: reading.isCharging,
                settings: notifications, now: now)
            device.alerts = memory
            if let decision {
                alerts.append(BatteryAlert(deviceID: device.id, deviceName: device.displayName, kind: device.kind, decision: decision))
            }

            devices[reading.id] = device
        }

        forgetOldest()
        return alerts
    }

    /// Devices in display order: trackpads first, connected first, then by name.
    public var ordered: [DeviceState] {
        devices.values.sorted { a, b in
            if (a.kind == .trackpad) != (b.kind == .trackpad) { return a.kind == .trackpad }
            if a.connected != b.connected { return a.connected }
            return a.displayName.localizedStandardCompare(b.displayName) == .orderedAscending
        }
    }

    /// The device the menu bar represents.
    public func primary(preferred: String?) -> DeviceState? {
        if let preferred, let device = devices[preferred] { return device }
        return ordered.first
    }

    public func forget(_ id: String) {
        devices[id] = nil
    }

    public func export() -> StoreState {
        StoreState(devices: devices.values.sorted { $0.lastSeen > $1.lastSeen })
    }

    private func forgetOldest() {
        guard devices.count > Self.maxRemembered else { return }
        let stale = devices.values.filter { !$0.connected }.sorted { $0.lastSeen < $1.lastSeen }
        for device in stale.prefix(devices.count - Self.maxRemembered) {
            devices[device.id] = nil
        }
    }
}
