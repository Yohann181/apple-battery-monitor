import AppKit
import Foundation
import Testing
@testable import BatteryKit

// Registry dictionaries shaped like `ioreg -l -c AppleDeviceManagementHIDEventService`.
private func trackpad(_ percent: Int, transport: String = "Bluetooth", address: String? = "d0-c0-50-aa-bb-cc") -> [String: Any] {
    var p: [String: Any] = [
        "Product": "Magic Trackpad",
        "ProductID": 0x0324,
        "VendorID": 0x004C,
        "Transport": transport,
        "BatteryPercent": percent,
        "BatteryStatusFlags": 0,
    ]
    if let address { p["DeviceAddress"] = address }
    return p
}

@Suite struct RegistryParserTests {
    @Test func readsMagicTrackpad() throws {
        let r = try #require(RegistryParser.reading(from: trackpad(76), registryID: 42))
        #expect(r.id == "bt-d0c050aabbcc")
        #expect(r.product == "Magic Trackpad")
        #expect(r.kind == .trackpad)
        #expect(r.transport == .bluetooth)
        #expect(r.percent == 76)
        #expect(!r.isCharging)
    }

    @Test func ignoresBuiltInKeyboardAndTrackpad() {
        // The MacBook's own keyboard/trackpad: same class, no battery of its own.
        let builtIn: [String: Any] = ["Product": "Apple Internal Keyboard / Trackpad", "Built-In": true, "Transport": "FIFO", "ProductID": 860]
        #expect(RegistryParser.reading(from: builtIn, registryID: 1) == nil)
        var withBattery = builtIn
        withBattery["BatteryPercent"] = 80
        #expect(RegistryParser.reading(from: withBattery, registryID: 1) == nil)
    }

    @Test(arguments: [0, -1, 101, 255])
    func rejectsInvalidLevels(_ value: Int) {
        #expect(RegistryParser.reading(from: trackpad(value), registryID: 1) == nil)
    }

    @Test func usbMeansCharging() throws {
        let r = try #require(RegistryParser.reading(from: trackpad(40, transport: "USB"), registryID: 1))
        #expect(r.transport == .usb)
        #expect(r.isCharging)
    }

    @Test func identityFallsBackToSerialThenRegistry() {
        var p = trackpad(50, address: nil)
        p["SerialNumber"] = "D0:C0:50:AA:BB:CC"
        #expect(RegistryParser.identity(p, registryID: 7) == "bt-d0c050aabbcc")
        p["SerialNumber"] = "C02XK0ABJHD3"
        #expect(RegistryParser.identity(p, registryID: 7) == "sn-c02xk0abjhd3")
        p["SerialNumber"] = nil
        #expect(RegistryParser.identity(p, registryID: 7) == "reg-7")
    }

    @Test func kindFromCatalogThenName() {
        #expect(PeripheralCatalog.kind(productID: 0x0265, product: "x") == .trackpad)
        #expect(PeripheralCatalog.kind(productID: 0x0269, product: "x") == .mouse)
        #expect(PeripheralCatalog.kind(productID: 0x9999, product: "Magic Keyboard") == .keyboard)
        #expect(PeripheralCatalog.kind(productID: 0x9999, product: "Something") == .other)
    }

    @Test func numbersFromRegistryAreNSNumbers() throws {
        var p = trackpad(76)
        p["BatteryPercent"] = NSNumber(value: 76)
        p["Built-In"] = NSNumber(value: false)
        #expect(try #require(RegistryParser.reading(from: p, registryID: 1)).percent == 76)
    }

    @Test func readsTheRealRegistryWithoutCrashing() {
        // On this Mac there may be no Magic peripheral; the call must simply work.
        let readings = RegistryMonitor.readAll()
        #expect(readings.allSatisfy { (1...100).contains($0.percent) })
    }
}

@Suite struct AlertPolicyTests {
    let t0 = Date(timeIntervalSince1970: 1_800_000_000)

    func run(_ levels: [Int], settings: NotificationSettings = NotificationSettings(), memory: AlertMemory = AlertMemory()) -> [(Int, AlertLevel)] {
        var mem = memory
        var shown: [(Int, AlertLevel)] = []
        for (i, level) in levels.enumerated() {
            let (m, d) = AlertPolicy.evaluate(memory: mem, percent: level, charging: false, settings: settings, now: t0.addingTimeInterval(Double(i) * 60))
            mem = m
            if let d { shown.append((level, d.level)) }
        }
        return shown
    }

    @Test func slowDischargeNotifiesEachThresholdOnce() {
        let shown = run(Array((1...30).reversed()))
        #expect(shown.map(\.0) == [20, 10, 5])
        #expect(shown.map(\.1) == [.warning, .important, .critical])
    }

    @Test func jitterDoesNotRenotify() {
        #expect(run([21, 20, 21, 20, 22, 20, 21]).count == 1)
    }

    @Test func bigDropShowsOnlyMostSevere() {
        #expect(run([25, 8, 7]).map(\.1) == [.important])
    }

    @Test func chargingResets() {
        var (mem, _) = AlertPolicy.evaluate(memory: AlertMemory(), percent: 15, charging: false, settings: NotificationSettings(), now: t0)
        #expect(mem.highestFired == .warning)
        (mem, _) = AlertPolicy.evaluate(memory: mem, percent: 4, charging: true, settings: NotificationSettings(), now: t0.addingTimeInterval(60))
        #expect(mem.highestFired == nil)
        let (_, d) = AlertPolicy.evaluate(memory: mem, percent: 18, charging: false, settings: NotificationSettings(), now: t0.addingTimeInterval(7200))
        #expect(d?.level == .warning)
    }

    @Test func cooldownProtectsAgainstLooseCable() {
        var mem = AlertMemory()
        var count = 0
        for (i, charging) in [false, true, false, true, false].enumerated() {
            let (m, d) = AlertPolicy.evaluate(memory: mem, percent: 18, charging: charging, settings: NotificationSettings(), now: t0.addingTimeInterval(Double(i) * 120))
            mem = m
            count += d == nil ? 0 : 1
        }
        #expect(count == 1)
    }

    @Test func disabledSwitchAndLevels() {
        var s = NotificationSettings()
        s.enabled = false
        #expect(run([3], settings: s).isEmpty)
        s = NotificationSettings()
        s.important.enabled = false
        #expect(run(Array((1...25).reversed()), settings: s).map(\.0) == [20, 5])
    }

    @Test func memorySurvivesRestart() {
        let restored = AlertMemory(highestFired: .warning, lastNotifiedLevel: .warning, lastNotifiedAt: t0.addingTimeInterval(-5 * 3600))
        #expect(run([17, 16], memory: restored).isEmpty)
    }
}

@Suite struct DeviceStoreTests {
    let t0 = Date(timeIntervalSince1970: 1_800_000_000)

    func reading(_ percent: Int, transport: String = "Bluetooth") -> PeripheralReading {
        RegistryParser.reading(from: trackpad(percent, transport: transport), registryID: 1)!
    }

    @Test func connectedDeviceIsCurrent() {
        let store = DeviceStore()
        store.apply([reading(76)], at: t0, notifications: NotificationSettings())
        let d = store.ordered.first!
        #expect(d.connected)
        #expect(d.currentPercent == 76)
    }

    @Test func disconnectionKeepsLastKnownButNotAsCurrent() {
        let store = DeviceStore()
        store.apply([reading(76)], at: t0, notifications: NotificationSettings())
        store.apply([], at: t0.addingTimeInterval(60), notifications: NotificationSettings())
        let d = store.ordered.first!
        #expect(!d.connected)
        #expect(d.currentPercent == nil)
        #expect(d.percent == 76)
        #expect(d.lastSeen == t0)
    }

    @Test func restoredDevicesStartDisconnected() {
        let store = DeviceStore()
        store.apply([reading(55)], at: t0, notifications: NotificationSettings())
        let restored = DeviceStore(state: store.export())
        #expect(restored.ordered.first?.connected == false)
        #expect(restored.ordered.first?.currentPercent == nil)
    }

    @Test func alertsFireOnceAcrossReadsAndRestarts() {
        let store = DeviceStore()
        var alerts = store.apply([reading(19)], at: t0, notifications: NotificationSettings())
        #expect(alerts.count == 1)
        alerts = store.apply([reading(19)], at: t0.addingTimeInterval(60), notifications: NotificationSettings())
        #expect(alerts.isEmpty)
        let restarted = DeviceStore(state: store.export())
        alerts = restarted.apply([reading(18)], at: t0.addingTimeInterval(120), notifications: NotificationSettings())
        #expect(alerts.isEmpty)
    }

    @Test func changedAtTracksLevelChanges() {
        let store = DeviceStore()
        store.apply([reading(80)], at: t0, notifications: NotificationSettings())
        store.apply([reading(80)], at: t0.addingTimeInterval(600), notifications: NotificationSettings())
        #expect(store.ordered.first?.changedAt == t0)
        store.apply([reading(79)], at: t0.addingTimeInterval(1200), notifications: NotificationSettings())
        #expect(store.ordered.first?.changedAt == t0.addingTimeInterval(1200))
    }

    @Test func trackpadIsPrimaryAndOrderedFirst() {
        var mouse = trackpad(50, address: "aa-bb-cc-dd-ee-01")
        mouse["Product"] = "Magic Mouse"
        mouse["ProductID"] = 0x0323
        let store = DeviceStore()
        store.apply([RegistryParser.reading(from: mouse, registryID: 2)!, reading(70)], at: t0, notifications: NotificationSettings())
        #expect(store.primary(preferred: nil)?.kind == .trackpad)
        #expect(store.primary(preferred: "bt-aabbccddee01")?.kind == .mouse)
        #expect(store.ordered.map(\.kind) == [.trackpad, .mouse])
    }

    @Test func remembersAtMostEightDevices() {
        let store = DeviceStore()
        for i in 0..<12 {
            var p = trackpad(50, address: String(format: "aa-bb-cc-dd-ee-%02x", i))
            p["Product"] = "Magic Mouse \(i)"
            store.apply([RegistryParser.reading(from: p, registryID: UInt64(i))!], at: t0.addingTimeInterval(Double(i)), notifications: NotificationSettings())
        }
        #expect(store.devices.count == DeviceStore.maxRemembered)
        #expect(store.devices["bt-aabbccddee0b"]?.connected == true)
    }

    @Test func persistenceRoundTrip() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let persistence = StatePersistence(directory: dir)
        let store = DeviceStore()
        store.apply([reading(19)], at: t0, notifications: NotificationSettings())
        #expect(persistence.save(store.export()))
        let loaded = try #require(persistence.load())
        #expect(loaded.devices.first?.percent == 19)
        #expect(loaded.devices.first?.alerts.highestFired == .warning)

        try Data("{ nope".utf8).write(to: persistence.url)
        #expect(persistence.load() == nil)
        #expect(!FileManager.default.fileExists(atPath: persistence.url.path))
    }
}

@Suite struct SettingsAndFormattingTests {
    @Test func defaultsMatchSpecification() {
        let s = AppSettings().normalized()
        #expect(s.notifications.warning.percent == 20)
        #expect(s.notifications.important.percent == 10)
        #expect(s.notifications.critical.percent == 5)
        #expect(s.refreshIntervalSeconds == 60)
    }

    @Test func normalizeForcesDecreasingThresholds() {
        var s = AppSettings()
        s.notifications.warning.percent = 10
        s.notifications.important.percent = 10
        s.notifications.critical.percent = 30
        s = s.normalized()
        let values: [Int] = [s.notifications.warning.percent, s.notifications.important.percent, s.notifications.critical.percent]
        #expect(values == [10, 9, 8])
    }

    @Test func tolerantDecoding() throws {
        let s = try JSONDecoder().decode(AppSettings.self, from: Data(#"{"menuBarStyle":"icon","unknown":1}"#.utf8))
        #expect(s.menuBarStyle == .icon)
        #expect(s.notifications.warning.percent == 20)
    }

    @Test func storeRoundTrip() {
        let defaults = UserDefaults(suiteName: "abm-tests-\(UUID().uuidString)")!
        let store = SettingsStore(defaults: defaults)
        var s = AppSettings()
        s.menuBarStyle = .percent
        s.notifications.warning.percent = 25
        store.save(s)
        #expect(store.load() == s.normalized())
    }

    @Test func bands() {
        let n = NotificationSettings()
        #expect(BatteryBand.classify(21, settings: n) == .normal)
        #expect(BatteryBand.classify(20, settings: n) == .low)
        #expect(BatteryBand.classify(10, settings: n) == .critical)
    }

    @Test func relativeTimes() {
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        #expect(Formatting.relative(now.addingTimeInterval(-2), now: now) == "à l'instant")
        #expect(Formatting.relative(now.addingTimeInterval(-42), now: now) == "il y a 42 s")
        #expect(Formatting.relative(now.addingTimeInterval(-600), now: now) == "il y a 10 min")
        #expect(Formatting.relative(now.addingTimeInterval(-3 * 86400), now: now).hasPrefix("le "))
    }

    @Test func iconsRender() throws {
        for percent in [nil, 1, 15, 50, 100] as [Int?] {
            for charging in [false, true] {
                let image = BatteryIcon.image(percent: percent, band: percent.map { BatteryBand.classify($0, settings: NotificationSettings()) } ?? .normal, charging: charging)
                let png = try #require(BatteryIcon.pngData(image))
                #expect(png.count > 100)
            }
        }
        #expect(BatteryIcon.image(percent: 50, band: .normal, charging: false).isTemplate)
        #expect(!BatteryIcon.image(percent: 8, band: .critical, charging: false).isTemplate)
    }
}
