import Foundation

/// Turns the properties of one IORegistry entry into a reading. Pure function, unit-tested with
/// dictionaries shaped like `ioreg -l -c AppleDeviceManagementHIDEventService` output.
public enum RegistryParser {
    /// The IOKit class under which macOS publishes Magic Mouse/Keyboard/Trackpad battery levels.
    public static let serviceClass = "AppleDeviceManagementHIDEventService"

    public static func reading(from properties: [String: Any], registryID: UInt64) -> PeripheralReading? {
        // The Mac's own keyboard/trackpad share the class but have no battery of their own.
        if bool(properties["Built-In"]) == true { return nil }

        guard let percent = int(properties["BatteryPercent"]), (1...100).contains(percent) else {
            // Missing, out of range, or 0 (not computed yet): never shown as a level.
            return nil
        }

        let productID = int(properties["ProductID"]) ?? 0
        let vendorID = int(properties["VendorID"]) ?? 0
        let reported = (properties["Product"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
        let product = (reported?.isEmpty == false ? reported : nil)
            ?? PeripheralCatalog.model(productID: productID)?.name
            ?? "Appareil Bluetooth"

        return PeripheralReading(
            id: identity(properties, registryID: registryID),
            product: product,
            vendorID: vendorID,
            productID: productID,
            kind: PeripheralCatalog.kind(productID: productID, product: product),
            transport: PeripheralTransport(registryValue: properties["Transport"] as? String),
            percent: percent,
            statusFlags: int(properties["BatteryStatusFlags"]))
    }

    /// Bluetooth address first (stable across reconnections), then serial number, then the
    /// registry entry (valid only while connected).
    static func identity(_ properties: [String: Any], registryID: UInt64) -> String {
        if let address = normalizedAddress(properties["DeviceAddress"] as? String) {
            return "bt-" + address
        }

        if let serial = (properties["SerialNumber"] as? String)?.trimmingCharacters(in: .whitespaces), !serial.isEmpty {
            if let address = normalizedAddress(serial) { return "bt-" + address }
            return "sn-" + serial.lowercased()
        }

        return "reg-\(registryID)"
    }

    /// "d0-c0-50-aa-bb-cc", "D0:C0:50:AA:BB:CC" → "d0c050aabbcc"; nil if not an address.
    static func normalizedAddress(_ text: String?) -> String? {
        guard let text else { return nil }
        var hex = ""
        for c in text.lowercased() {
            if c.isHexDigit { hex.append(c) } else if !":- .".contains(c) { return nil }
        }
        return hex.count == 12 && hex != "000000000000" ? hex : nil
    }

    private static func int(_ value: Any?) -> Int? {
        switch value {
        case let n as NSNumber: n.intValue
        case let i as Int: i
        default: nil
        }
    }

    private static func bool(_ value: Any?) -> Bool? {
        switch value {
        case let n as NSNumber: n.boolValue
        case let b as Bool: b
        default: nil
        }
    }
}
