import Foundation

/// What the menu bar item shows.
public enum MenuBarStyle: String, Codable, Sendable, CaseIterable {
    case iconAndPercent, icon, percent

    public var label: String {
        switch self {
        case .iconAndPercent: "Icône et %"
        case .icon: "Icône"
        case .percent: "%"
        }
    }
}

/// User preferences, stored as JSON in UserDefaults.
public struct AppSettings: Codable, Sendable, Equatable {
    public static let allowedIntervals = [30, 60, 120, 300]

    public var notifications = NotificationSettings()
    public var menuBarStyle = MenuBarStyle.iconAndPercent
    /// How often the registry is read again (macOS refreshes the value itself; reading it costs nothing).
    public var refreshIntervalSeconds = 60
    /// Device shown in the menu bar; nil = the first connected trackpad.
    public var primaryDeviceID: String?

    public init() {}

    /// Every value in range, thresholds strictly decreasing (warning > important > critical ≥ 1).
    public func normalized() -> AppSettings {
        var s = self
        let w = min(max(s.notifications.warning.percent, 3), 50)
        let i = min(max(s.notifications.important.percent, 2), w - 1)
        let c = min(max(s.notifications.critical.percent, 1), i - 1)
        s.notifications.warning.percent = w
        s.notifications.important.percent = i
        s.notifications.critical.percent = c
        s.refreshIntervalSeconds = Self.allowedIntervals.min { abs($0 - refreshIntervalSeconds) < abs($1 - refreshIntervalSeconds) } ?? 60
        if s.primaryDeviceID?.trimmingCharacters(in: .whitespaces).isEmpty == true { s.primaryDeviceID = nil }
        return s
    }

    /// Bounds a threshold may take given the others (for the steppers).
    public func range(for level: AlertLevel) -> ClosedRange<Int> {
        let n = notifications
        switch level {
        case .warning: return (n.important.percent + 1)...50
        case .important: return (n.critical.percent + 1)...(n.warning.percent - 1)
        case .critical: return 1...(n.important.percent - 1)
        }
    }

    // Tolerant decoding: a missing key (older or hand-edited file) keeps its default.
    enum CodingKeys: String, CodingKey { case notifications, menuBarStyle, refreshIntervalSeconds, primaryDeviceID }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        notifications = (try? c.decode(NotificationSettings.self, forKey: .notifications)) ?? NotificationSettings()
        menuBarStyle = (try? c.decode(MenuBarStyle.self, forKey: .menuBarStyle)) ?? .iconAndPercent
        refreshIntervalSeconds = (try? c.decode(Int.self, forKey: .refreshIntervalSeconds)) ?? 60
        primaryDeviceID = try? c.decodeIfPresent(String.self, forKey: .primaryDeviceID)
    }
}

/// Loads and saves settings in UserDefaults.
public struct SettingsStore {
    private let defaults: UserDefaults
    private let key = "settings.v1"

    public init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
    }

    public func load() -> AppSettings {
        guard let data = defaults.data(forKey: key),
              let settings = try? JSONDecoder().decode(AppSettings.self, from: data) else {
            return AppSettings()
        }
        return settings.normalized()
    }

    public func save(_ settings: AppSettings) {
        if let data = try? JSONEncoder().encode(settings.normalized()) {
            defaults.set(data, forKey: key)
        }
    }
}
