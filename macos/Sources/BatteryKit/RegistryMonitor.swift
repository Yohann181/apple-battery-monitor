import Foundation
import IOKit

/// Reads the battery levels macOS publishes in the I/O Registry and reports, through IOKit
/// notifications, the moment a peripheral connects or disconnects. Reading the registry costs a
/// few milliseconds and causes no Bluetooth traffic: macOS itself talks to the devices.
@MainActor
public final class RegistryMonitor {
    /// Called on the main thread when a peripheral appears or disappears.
    public var onDevicesChanged: (() -> Void)?

    private var port: IONotificationPortRef?
    private var addedIterator: io_iterator_t = 0
    private var removedIterator: io_iterator_t = 0

    public init() {}

    /// Starts the connection/disconnection notifications on the main run loop.
    public func start() {
        guard port == nil, let port = IONotificationPortCreate(kIOMainPortDefault) else { return }
        self.port = port
        CFRunLoopAddSource(CFRunLoopGetMain(), IONotificationPortGetRunLoopSource(port).takeUnretainedValue(), .defaultMode)

        let context = Unmanaged.passUnretained(self).toOpaque()
        let callback: IOServiceMatchingCallback = { refcon, iterator in
            RegistryMonitor.drain(iterator)
            guard let refcon else { return }
            let monitor = Unmanaged<RegistryMonitor>.fromOpaque(refcon).takeUnretainedValue()
            MainActor.assumeIsolated {
                monitor.onDevicesChanged?()
            }
        }

        // Each matching dictionary is consumed by the call, so one per notification type.
        IOServiceAddMatchingNotification(port, kIOFirstMatchNotification,
                                         IOServiceMatching(RegistryParser.serviceClass), callback, context, &addedIterator)
        IOServiceAddMatchingNotification(port, kIOTerminatedNotification,
                                         IOServiceMatching(RegistryParser.serviceClass), callback, context, &removedIterator)

        // The iterators must be emptied once to arm the notifications.
        Self.drain(addedIterator)
        Self.drain(removedIterator)
    }

    public func stop() {
        if addedIterator != 0 { IOObjectRelease(addedIterator); addedIterator = 0 }
        if removedIterator != 0 { IOObjectRelease(removedIterator); removedIterator = 0 }
        if let port {
            IONotificationPortDestroy(port)
            self.port = nil
        }
    }

    /// Every connected peripheral with a battery level.
    public nonisolated static func readAll() -> [PeripheralReading] {
        rawEntries().compactMap { RegistryParser.reading(from: $0.properties, registryID: $0.registryID) }
    }

    /// Raw registry properties of every entry of the class (for the diagnostic report).
    public nonisolated static func rawEntries() -> [(registryID: UInt64, properties: [String: Any])] {
        var iterator: io_iterator_t = 0
        guard IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching(RegistryParser.serviceClass), &iterator) == KERN_SUCCESS else {
            return []
        }
        defer { IOObjectRelease(iterator) }

        var entries: [(UInt64, [String: Any])] = []
        while case let service = IOIteratorNext(iterator), service != 0 {
            defer { IOObjectRelease(service) }
            var id: UInt64 = 0
            IORegistryEntryGetRegistryEntryID(service, &id)
            var unmanaged: Unmanaged<CFMutableDictionary>?
            guard IORegistryEntryCreateCFProperties(service, &unmanaged, kCFAllocatorDefault, 0) == KERN_SUCCESS,
                  let dictionary = unmanaged?.takeRetainedValue() as? [String: Any] else {
                continue
            }
            entries.append((id, dictionary))
        }

        return entries
    }

    private nonisolated static func drain(_ iterator: io_iterator_t) {
        while case let object = IOIteratorNext(iterator), object != 0 {
            IOObjectRelease(object)
        }
    }
}
