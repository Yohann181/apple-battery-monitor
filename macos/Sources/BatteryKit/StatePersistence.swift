import Foundation

/// Saves the device store (last known levels, alert memory) in Application Support, atomically.
public struct StatePersistence {
    public let url: URL

    public init(directory: URL? = nil) {
        let base = directory ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("AppleBatteryMonitor", isDirectory: true)
        url = base.appendingPathComponent("state.json")
    }

    public func load() -> StoreState? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        if let state = try? decoder.decode(StoreState.self, from: data) { return state }

        // Unreadable: set aside rather than silently overwritten.
        let aside = url.deletingLastPathComponent().appendingPathComponent("state.corrompu-\(Int(Date().timeIntervalSince1970)).json")
        try? FileManager.default.moveItem(at: url, to: aside)
        return nil
    }

    @discardableResult
    public func save(_ state: StoreState) -> Bool {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try encoder.encode(state).write(to: url, options: .atomic)
            return true
        } catch {
            return false
        }
    }
}
