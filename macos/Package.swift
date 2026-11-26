// swift-tools-version: 6.0
// Apple Battery Monitor for macOS — menu bar app.
// Builds with the Command Line Tools alone (no Xcode needed): see build-app.sh.
import PackageDescription

let package = Package(
    name: "AppleBatteryMonitor",
    defaultLocalization: "fr",
    platforms: [.macOS(.v13)],
    targets: [
        // Everything testable: registry parsing, device tracking, alert policy, settings, icons.
        .target(
            name: "BatteryKit",
            linkerSettings: [.linkedFramework("IOKit"), .linkedFramework("AppKit")]
        ),
        // The menu bar application (SwiftUI).
        .executableTarget(
            name: "AppleBatteryMonitor",
            dependencies: ["BatteryKit"],
            linkerSettings: [.linkedFramework("ServiceManagement"), .linkedFramework("UserNotifications")]
        ),
        .testTarget(name: "BatteryKitTests", dependencies: ["BatteryKit"]),
    ]
)
