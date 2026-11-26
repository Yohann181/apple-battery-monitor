import Foundation

/// Notification severity, in increasing order.
public enum AlertLevel: Int, Codable, Sendable, Comparable, CaseIterable {
    case warning = 1, important = 2, critical = 3

    public static func < (a: Self, b: Self) -> Bool { a.rawValue < b.rawValue }
}

public struct Threshold: Codable, Sendable, Equatable {
    public var enabled: Bool
    public var percent: Int

    public init(enabled: Bool = true, percent: Int) {
        self.enabled = enabled
        self.percent = percent
    }
}

/// Low-battery notification settings. Defaults follow the specification: 20 / 10 / 5 %.
public struct NotificationSettings: Codable, Sendable, Equatable {
    public var enabled = true
    public var warning = Threshold(percent: 20)
    public var important = Threshold(percent: 10)
    public var critical = Threshold(percent: 5)

    public init() {}

    public func threshold(_ level: AlertLevel) -> Threshold {
        switch level {
        case .warning: warning
        case .important: important
        case .critical: critical
        }
    }
}

/// What is remembered about one device between readings and between launches.
public struct AlertMemory: Codable, Sendable, Equatable {
    /// Most severe level already shown in the current discharge episode (milder ones count as shown).
    public var highestFired: AlertLevel?
    public var lastNotifiedLevel: AlertLevel?
    public var lastNotifiedAt: Date?

    public init(highestFired: AlertLevel? = nil, lastNotifiedLevel: AlertLevel? = nil, lastNotifiedAt: Date? = nil) {
        self.highestFired = highestFired
        self.lastNotifiedLevel = lastNotifiedLevel
        self.lastNotifiedAt = lastNotifiedAt
    }
}

/// A notification to show.
public struct AlertDecision: Sendable, Equatable {
    public var level: AlertLevel
    public var percent: Int
    public var threshold: Int
}

/// Same rules as the Windows version (see docs/ARCHITECTURE.md):
/// charging resets the episode; a fired level re-arms 3 points above its threshold; only the most
/// severe newly crossed level is shown; the same level is never shown twice within an hour.
public enum AlertPolicy {
    public static let hysteresis = 3
    public static let cooldown: TimeInterval = 3600

    public static func evaluate(memory: AlertMemory, percent: Int, charging: Bool,
                                settings: NotificationSettings, now: Date) -> (AlertMemory, AlertDecision?) {
        guard settings.enabled else { return (memory, nil) }

        var updated = memory
        if charging {
            updated.highestFired = nil
            return (updated, nil)
        }

        // Re-arm the levels the battery has recovered from (fired levels form a prefix).
        var highest = memory.highestFired
        while let level = highest, percent >= settings.threshold(level).percent + hysteresis {
            highest = AlertLevel(rawValue: level.rawValue - 1)
        }

        // The most severe crossed level decides; milder ones are implied.
        var candidate: AlertLevel?
        for level in AlertLevel.allCases.reversed() {
            let t = settings.threshold(level)
            guard t.enabled, percent <= t.percent else { continue }
            if highest == nil || level > highest! { candidate = level }
            break
        }

        updated.highestFired = candidate ?? highest
        guard let level = candidate else { return (updated, nil) }

        if memory.lastNotifiedLevel == level, let last = memory.lastNotifiedAt,
           now >= last, now.timeIntervalSince(last) < cooldown {
            return (updated, nil)
        }

        updated.lastNotifiedLevel = level
        updated.lastNotifiedAt = now
        return (updated, AlertDecision(level: level, percent: percent, threshold: settings.threshold(level).percent))
    }
}
