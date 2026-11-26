// Development preview only: simulates the C# host so the interface can be designed and reviewed
// in an ordinary browser. Not embedded in the application (see the .csproj).
"use strict";

(() => {
  const params = new URLSearchParams(location.search);
  const scenario = params.get("scenario") || "live";
  const theme = params.get("theme") || "System";
  const page = params.get("page");
  const iso = (secondsAgo) => new Date(Date.now() - secondsAgo * 1000).toISOString();
  const inSeconds = (s) => new Date(Date.now() + s * 1000).toISOString();

  const trackpad = (over = {}) => ({
    id: "bt-d0c050aabbcc",
    name: "Magic Trackpad de Yohann",
    model: "Magic Trackpad (USB‑C)",
    kind: "Trackpad",
    support: "Supported",
    transport: "Bluetooth",
    address: "xx:xx:xx:xx:BB:CC",
    connection: "Connected",
    connectionInferred: false,
    connectionChangedAt: iso(3600),
    reading: { percent: 76, power: "OnBattery", source: "HidReport", at: iso(12) },
    freshness: "Live",
    band: "Normal",
    issue: "None",
    lastAttemptAt: iso(12),
    nextPollAt: inSeconds(48),
    ...over,
  });

  const scenarios = {
    live: [trackpad()],
    charging: [trackpad({ reading: { percent: 54, power: "Charging", source: "HidReport", at: iso(4) } })],
    charged: [trackpad({ reading: { percent: 100, power: "Charged", source: "HidReport", at: iso(30) } })],
    low: [trackpad({ band: "Low", reading: { percent: 18, power: "OnBattery", source: "HidReport", at: iso(20) } })],
    critical: [trackpad({ band: "Critical", reading: { percent: 4, power: "OnBattery", source: "HidReport", at: iso(8) } })],
    stale: [trackpad({ freshness: "Stale", issue: "NotResponding", reading: { percent: 60, power: "OnBattery", source: "HidReport", at: iso(780) }, nextPollAt: inSeconds(6) })],
    disconnected: [trackpad({ connection: "Disconnected", freshness: "LastKnown", nextPollAt: null, reading: { percent: 76, power: "OnBattery", source: "HidReport", at: iso(7600) } })],
    reading: [trackpad({ freshness: "None", reading: null, nextPollAt: inSeconds(2) })],
    driver: [trackpad({ issue: "DriverValue", reading: { percent: 63, power: "Unknown", source: "DriverProperty", at: iso(25) } })],
    unavailable: [trackpad({ issue: "BatteryReportUnavailable", freshness: "None", reading: null, nextPollAt: inSeconds(270) })],
    usb: [trackpad({ transport: "Usb", issue: "UsbNotReadable", freshness: "LastKnown", reading: { percent: 41, power: "OnBattery", source: "HidReport", at: iso(5400) } })],
    btoff: [trackpad({ connection: "Disconnected", issue: "BluetoothOff", freshness: "LastKnown", nextPollAt: null, reading: { percent: 76, power: "OnBattery", source: "HidReport", at: iso(900) } })],
    none: [],
    multi: [
      trackpad(),
      trackpad({ id: "bt-mouse", name: "Magic Mouse", model: "Magic Mouse (USB‑C)", kind: "Mouse", support: "Experimental", band: "Low", reading: { percent: 17, power: "OnBattery", source: "HidReport", at: iso(40) } }),
      trackpad({ id: "bt-kbd", name: "Magic Keyboard", model: "Magic Keyboard avec Touch ID", kind: "Keyboard", support: "Experimental", connection: "Disconnected", freshness: "LastKnown", reading: { percent: 88, power: "OnBattery", source: "HidReport", at: iso(86400 * 2) } }),
    ],
  };

  let settings = {
    schemaVersion: 1,
    notifications: { enabled: true, warning: { enabled: true, percent: 20 }, important: { enabled: true, percent: 10 }, critical: { enabled: true, percent: 5 } },
    theme,
    trayIcon: "Battery",
    pollIntervalSeconds: 60,
    showExperimentalDevices: scenario === "multi",
  };
  let autostart = { enabled: true, blockedByTaskManager: false, available: true };
  let primaryId = null;

  function push() {
    const devices = scenarios[scenario] || scenarios.live;
    window.__abmReceive({
      type: "state",
      now: new Date().toISOString(),
      app: { version: "1.0.0", portable: false },
      settings,
      autostart,
      radio: scenario === "btoff" ? "Off" : "On",
      watcher: true,
      notificationsBlocked: params.get("blocked") ? "désactivées dans les paramètres Windows" : null,
      pollIntervalSeconds: settings.pollIntervalSeconds,
      primaryId: primaryId || (devices[0] && devices[0].id),
      devices,
    });
  }

  window.__abmMock = {
    receive(command) {
      console.log("→ host", command);
      switch (command.type) {
        case "setSettings": settings = command.settings; setTimeout(push, 60); break;
        case "setAutostart": autostart = { ...autostart, enabled: command.enabled }; setTimeout(push, 60); break;
        case "setPrimary": primaryId = command.id; push(); break;
        case "refresh": window.__abmReceive({ type: "toast", text: "Mesure demandée" }); break;
        case "size": break;
        case "testNotification": window.__abmReceive({ type: "toast", text: "Notification de test envoyée" }); break;
        case "exportDiagnostics": window.__abmReceive({ type: "toast", text: "Diagnostic enregistré sur le Bureau" }); break;
        default: break;
      }
    },
  };

  push();
  window.__abmReceive({ type: "shown" });
  if (page === "settings") setTimeout(() => document.getElementById("btn-settings").click(), 50);
})();
