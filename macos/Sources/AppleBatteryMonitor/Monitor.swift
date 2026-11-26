import AppKit
import BatteryKit
import Combine
import Foundation

/// The application's state: reads the registry, tracks devices, fires notifications, persists.
/// Everything runs on the main thread — a registry read takes a few milliseconds.
@MainActor
final class Monitor: ObservableObject {
    static let shared = Monitor()

    @Published private(set) var devices: [DeviceState] = []
    @Published private(set) var lastRefresh: Date?
    @Published private(set) var settings: AppSettings
    @Published private(set) var launchAtLogin = LaunchAtLogin.status()

    private let settingsStore = SettingsStore()
    private let persistence = StatePersistence()
    private let registry = RegistryMonitor()
    private let store: DeviceStore
    private let notifier = Notifier()
    private var timer: Timer?
    private var pendingRefresh: DispatchWorkItem?
    private var lastSaved: StoreState?
    private var observers: [NSObjectProtocol] = []
    private var started = false
    private let isPreview: Bool

    private init() {
        isPreview = false
        settings = settingsStore.load()
        store = DeviceStore(state: persistence.load())
        devices = store.ordered
    }

    /// Preview instance with fixed data (never reads the registry, never saves).
    init(preview devices: [DeviceState], settings: AppSettings = AppSettings(), refreshedAt: Date) {
        isPreview = true
        self.settings = settings
        store = DeviceStore(state: StoreState(devices: devices))
        self.devices = devices
        lastRefresh = refreshedAt
        started = true // keep it inert
    }

    /// The device the menu bar shows.
    var primary: DeviceState? {
        if let id = settings.primaryDeviceID, let device = devices.first(where: { $0.id == id }) { return device }
        return devices.first
    }

    func band(for device: DeviceState) -> BatteryBand {
        BatteryBand.classify(device.percent, settings: settings.notifications)
    }

    // MARK: - Lifecycle

    func start() {
        guard !started, !isPreview else { return }
        started = true

        registry.onDevicesChanged = { [weak self] in
            // Connections come in bursts (several services per device): coalesce.
            self?.scheduleRefresh(after: 0.8)
        }
        registry.start()

        let workspace = NSWorkspace.shared.notificationCenter
        observers.append(workspace.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.scheduleRefresh(after: 5) }
        })

        refresh()
        restartTimer()
    }

    func refresh() {
        guard !isPreview else { return }
        pendingRefresh?.cancel()
        pendingRefresh = nil

        let now = Date()
        let alerts = store.apply(RegistryMonitor.readAll(), at: now, notifications: settings.notifications)
        devices = store.ordered
        lastRefresh = now

        for alert in alerts {
            notifier.show(alert)
        }

        let state = store.export()
        if state != lastSaved {
            persistence.save(state)
            lastSaved = state
        }
    }

    private func scheduleRefresh(after delay: TimeInterval) {
        pendingRefresh?.cancel()
        let item = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated { self?.refresh() }
        }
        pendingRefresh = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
    }

    private func restartTimer() {
        timer?.invalidate()
        let interval = TimeInterval(settings.refreshIntervalSeconds)
        let timer = Timer(timeInterval: interval, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
        timer.tolerance = interval * 0.2 // lets macOS group wake-ups: lower energy impact
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    // MARK: - Settings

    func update(_ change: (inout AppSettings) -> Void) {
        var copy = settings
        change(&copy)
        copy = copy.normalized()
        guard copy != settings else { return }
        let intervalChanged = copy.refreshIntervalSeconds != settings.refreshIntervalSeconds
        settings = copy
        guard !isPreview else { return }
        settingsStore.save(copy)
        if intervalChanged { restartTimer() }
    }

    func setLaunchAtLogin(_ enabled: Bool) {
        LaunchAtLogin.set(enabled)
        launchAtLogin = LaunchAtLogin.status()
    }

    func reloadLaunchAtLoginStatus() {
        launchAtLogin = LaunchAtLogin.status()
    }

    func forget(_ device: DeviceState) {
        store.forget(device.id)
        devices = store.ordered
        persistence.save(store.export())
        if settings.primaryDeviceID == device.id { update { $0.primaryDeviceID = nil } }
    }

    func testNotification() {
        notifier.showTest()
    }

    var notificationsBlocked: Bool { notifier.isDenied }

    func refreshNotificationStatus() {
        notifier.refreshStatus { [weak self] in self?.objectWillChange.send() }
    }
}
