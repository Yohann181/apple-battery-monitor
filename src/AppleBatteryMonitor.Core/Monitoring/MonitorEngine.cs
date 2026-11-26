using System.Globalization;
using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Platform;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Monitoring;

/// <summary>
/// The monitoring logic: discovery, connection tracking, poll scheduling, freshness and alerts.
/// <para>Deliberately single-threaded and clock-free: every method takes "now" as a parameter and
/// is called from one thread (<see cref="BatteryMonitor"/>), which makes the whole behaviour —
/// disconnections, reconnections, sleeping devices, stale values — testable without hardware and
/// without waiting.</para>
/// </summary>
public sealed class MonitorEngine
{
    /// <summary>Delay before the first read after a connection, so Windows can finish setting up the HID stack.</summary>
    public static readonly TimeSpan ConnectSettleDelay = TimeSpan.FromSeconds(2);

    /// <summary>Retry delays after "not ready"/errors; the regular interval applies after the last one.</summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays =
        [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(48)];

    /// <summary>Retry delay when no collection can be read (nothing will change until the setup changes).</summary>
    public static readonly TimeSpan UnreadableRetryDelay = TimeSpan.FromMinutes(5);

    /// <summary>Safety-net rediscovery period (device notifications normally trigger it).</summary>
    public static readonly TimeSpan RediscoveryPeriod = TimeSpan.FromMinutes(5);

    /// <summary>Two refresh requests closer than this are merged.</summary>
    public static readonly TimeSpan RefreshDebounce = TimeSpan.FromSeconds(2);

    /// <summary>Minimum time between two discoveries (device notifications come in bursts).</summary>
    public static readonly TimeSpan DiscoveryDebounce = TimeSpan.FromSeconds(2);

    private const int MaxPersistedDevices = 16;

    private readonly IHidPlatform _hid;
    private readonly IPnpPlatform _pnp;
    private readonly AppleBatteryReader _reader;
    private readonly ILog _log;
    private readonly Dictionary<string, TrackedDevice> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PersistedDevice> _persisted = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, BluetoothLink> _links = [];
    private readonly List<BatteryAlert> _pendingAlerts = [];
    private AppSettings _settings;
    private RadioState _radio = RadioState.Unknown;
    private bool _linkWatcherAvailable;
    private DateTimeOffset _lastDiscovery = DateTimeOffset.MinValue;
    private bool _discoveryRequested = true;

    public MonitorEngine(IHidPlatform hid, IPnpPlatform pnp, AppSettings settings, AppState? state, ILog? log = null)
    {
        _hid = hid;
        _pnp = pnp;
        _reader = new AppleBatteryReader(hid);
        _settings = settings.Normalize();
        _log = log ?? NullLog.Instance;

        foreach (var device in state?.Devices ?? [])
        {
            if (!string.IsNullOrEmpty(device.Id))
            {
                _persisted[device.Id] = device;
            }
        }
    }

    /// <summary>True when something worth saving changed since the last <see cref="ExportState"/>.</summary>
    public bool StateDirty { get; private set; }

    public AppSettings Settings => _settings;

    private TimeSpan Interval => _settings.PollInterval;

    /// <summary>Age after which a measurement on a connected device is no longer presented as current.</summary>
    public TimeSpan StaleAfter => (Interval * 2) + TimeSpan.FromSeconds(30);

    // ------------------------------------------------------------------ inputs

    /// <summary>Asks for a rediscovery at the next <see cref="RunDuePolls"/> (device plugged/unplugged…).</summary>
    public void RequestDiscovery() => _discoveryRequested = true;

    /// <summary>Applies a connection update from Windows' Bluetooth device watcher.</summary>
    public void ApplyLink(BluetoothLink link, DateTimeOffset now)
    {
        _links.TryGetValue(link.Address, out var previous);
        _links[link.Address] = link;

        var device = FindByLink(link);
        if (device is null)
        {
            // Possibly an Apple device we do not track yet (just paired, or its nodes were not
            // enumerable). Rediscover when it connects; other paired devices (headphones, phones…)
            // come and go without costing anything.
            if (link.IsConnected && previous is not { IsConnected: true })
            {
                _discoveryRequested = true;
            }

            return;
        }

        UpdateConnectionFromLink(device, link, now);
    }

    /// <summary>The device watcher reports a device as removed (unpaired).</summary>
    public void RemoveLink(ulong address, DateTimeOffset now)
    {
        if (_links.Remove(address))
        {
            _discoveryRequested = true;
            foreach (var device in _devices.Values.Where(d => d.Address == address))
            {
                SetConnection(device, ConnectionState.Disconnected, inferred: false, now);
            }
        }
    }

    /// <summary>Whether Windows' Bluetooth device watcher is running (otherwise connection is inferred).</summary>
    public void SetLinkWatcherAvailable(bool available, DateTimeOffset now)
    {
        if (_linkWatcherAvailable == available)
        {
            return;
        }

        _linkWatcherAvailable = available;
        if (available)
        {
            // The watcher has listed every paired device: paired-but-off trackpads can now be shown.
            _discoveryRequested = true;
        }
        else
        {
            _links.Clear();
            foreach (var device in _devices.Values.Where(d => d.Transport != Transport.Usb))
            {
                // Without the watcher we only know what read results tell us.
                device.ConnectionInferred = true;
                device.NextPollAt ??= now;
            }
        }
    }

    public void SetRadio(RadioState state, DateTimeOffset now)
    {
        if (_radio == state)
        {
            return;
        }

        var wasOff = _radio is RadioState.Off or RadioState.Missing;
        _radio = state;
        var isOff = state is RadioState.Off or RadioState.Missing;

        foreach (var device in _devices.Values.Where(d => d.Transport != Transport.Usb))
        {
            if (isOff)
            {
                SetConnection(device, ConnectionState.Disconnected, inferred: false, now);
            }
            else if (wasOff)
            {
                // Back on: the watcher will report reconnections; meanwhile we do not know.
                if (device.Address is { } address && _links.TryGetValue(address, out var link))
                {
                    SetConnection(device, link.IsConnected ? ConnectionState.Connected : ConnectionState.Disconnected, inferred: false, now);
                }
                else
                {
                    SetConnection(device, ConnectionState.Unknown, inferred: true, now);
                }
            }
        }
    }

    public void ApplySettings(AppSettings settings, DateTimeOffset now)
    {
        var previous = _settings;
        _settings = settings.Normalize();

        if (previous.ShowExperimentalDevices != _settings.ShowExperimentalDevices)
        {
            _discoveryRequested = true;
        }

        if (previous.PollIntervalSeconds != _settings.PollIntervalSeconds)
        {
            foreach (var device in _devices.Values)
            {
                if (device.NextPollAt is { } next && device.Reading is { } reading && device.LastFailure == ReadFailure.None)
                {
                    var candidate = reading.Timestamp + Interval;
                    device.NextPollAt = candidate < next ? (candidate < now ? now : candidate) : next;
                }
            }
        }
    }

    /// <summary>User asked for a refresh (one device or all).</summary>
    public void RequestRefresh(string? deviceId, DateTimeOffset now)
    {
        foreach (var device in _devices.Values)
        {
            if (deviceId is not null && device.Id != deviceId)
            {
                continue;
            }

            if (device.LastAttemptAt is { } last && now - last < RefreshDebounce && now >= last)
            {
                continue;
            }

            if (IsPollable(device))
            {
                device.NextPollAt = now;
            }
        }

        _discoveryRequested = true;
    }

    /// <summary>Refreshes devices whose reading is older than <paramref name="maxAge"/> (used when the window opens).</summary>
    public void RefreshIfOlderThan(TimeSpan maxAge, DateTimeOffset now)
    {
        foreach (var device in _devices.Values)
        {
            var age = device.Reading is { } r && device.ReadingThisSession ? now - r.Timestamp : TimeSpan.MaxValue;
            if (age > maxAge && IsPollable(device) && (device.NextPollAt is null || device.NextPollAt > now))
            {
                if (device.LastAttemptAt is { } last && now - last < RefreshDebounce && now >= last)
                {
                    continue;
                }

                device.NextPollAt = now;
            }
        }
    }

    // ------------------------------------------------------------------ work

    /// <summary>Runs discovery if needed, then every poll that is due.</summary>
    public void RunDuePolls(DateTimeOffset now)
    {
        var sinceDiscovery = now - _lastDiscovery;
        if ((_discoveryRequested && sinceDiscovery >= DiscoveryDebounce) || sinceDiscovery >= RediscoveryPeriod || now < _lastDiscovery)
        {
            Discover(now);
        }

        foreach (var device in _devices.Values.ToList())
        {
            if (device.NextPollAt is { } due && due <= now && IsPollable(device))
            {
                Poll(device, now);
            }
        }
    }

    /// <summary>When <see cref="RunDuePolls"/> should run next.</summary>
    public DateTimeOffset NextWakeAt(DateTimeOffset now)
    {
        var next = _lastDiscovery + (_discoveryRequested ? DiscoveryDebounce : RediscoveryPeriod);
        foreach (var device in _devices.Values)
        {
            if (device.NextPollAt is { } due && IsPollable(device) && due < next)
            {
                next = due;
            }

            // Wake when a live value turns stale so the interface stops presenting it as current.
            if (device.Reading is { } reading && device.ReadingThisSession)
            {
                var staleAt = reading.Timestamp + StaleAfter;
                if (staleAt > now && staleAt < next)
                {
                    next = staleAt;
                }
            }
        }

        return next < now ? now : next;
    }

    /// <summary>Notifications produced since the last call.</summary>
    public IReadOnlyList<BatteryAlert> DrainAlerts()
    {
        if (_pendingAlerts.Count == 0)
        {
            return [];
        }

        var alerts = _pendingAlerts.ToList();
        _pendingAlerts.Clear();
        return alerts;
    }

    // ------------------------------------------------------------------ outputs

    public MonitorSnapshot BuildSnapshot(DateTimeOffset now)
    {
        var devices = _devices.Values
            .Select(d => ToSnapshot(d, now))
            .OrderBy(d => d.Support)
            .ThenBy(d => d.Kind)
            .ThenBy(d => d.Connection == ConnectionState.Connected ? 0 : 1)
            .ThenBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new MonitorSnapshot
        {
            GeneratedAt = now,
            Devices = devices,
            PrimaryDeviceId = ChoosePrimary(devices),
            Radio = _radio,
            LinkWatcherAvailable = _linkWatcherAvailable,
            PollIntervalSeconds = (int)Interval.TotalSeconds,
        };
    }

    /// <summary>State to persist; clears <see cref="StateDirty"/>.</summary>
    public AppState ExportState()
    {
        foreach (var device in _devices.Values)
        {
            _persisted[device.Id] = new PersistedDevice
            {
                Id = device.Id,
                ProductId = device.Model.ProductId,
                DisplayName = DisplayNameOf(device),
                LastReading = device.Reading is { } r ? new PersistedReading(r.Percent, r.Power, r.Source, r.Timestamp) : null,
                Alerts = device.Alerts,
                LastSeen = device.LastSeen,
            };
        }

        StateDirty = false;
        return new AppState
        {
            Devices = _persisted.Values
                .OrderByDescending(d => d.LastSeen)
                .Take(MaxPersistedDevices)
                .ToList(),
        };
    }

    /// <summary>Everything known about each device, for the diagnostic report.</summary>
    public IReadOnlyList<DeviceDiagnostics> GetDiagnostics()
    {
        return _devices.Values.Select(d => new DeviceDiagnostics(
            d.Id,
            d.Model.Name,
            d.Model.ProductId,
            d.Transport,
            d.PnpInstanceId,
            d.PnpPresent,
            d.DriverBatteryPercent,
            d.Filters,
            d.Interfaces.ToList(),
            d.PreferredPath,
            d.LastResult,
            d.Address is { } a && _links.TryGetValue(a, out var link) ? link.IsConnected : null)).ToList();
    }

    // ------------------------------------------------------------------ discovery

    private void Discover(DateTimeOffset now)
    {
        _discoveryRequested = false;
        _lastDiscovery = now;

        IReadOnlyList<PnpDeviceNode> nodes;
        IReadOnlyList<HidInterfaceInfo> interfaces;
        try
        {
            nodes = _pnp.EnumerateAppleBluetoothNodes();
        }
        catch (Exception ex)
        {
            _log.Error("Énumération PnP impossible", ex);
            nodes = [];
        }

        try
        {
            interfaces = _hid.EnumerateAppleInterfaces();
        }
        catch (Exception ex)
        {
            _log.Error("Énumération HID impossible", ex);
            return; // keep what we had rather than dropping every device
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in nodes)
        {
            var model = AppleDeviceCatalog.Find(node.VendorId, node.ProductId);
            if (model is null || !AppleDeviceCatalog.IsEnabled(model, _settings.ShowExperimentalDevices))
            {
                continue;
            }

            // Non-present nodes are leftovers unless Windows still lists the device as paired.
            var knownByWatcher = node.BluetoothAddress is { } addr && _links.ContainsKey(addr);
            if (!node.IsPresent && !knownByWatcher)
            {
                continue;
            }

            var id = node.BluetoothAddress is { } address
                ? "bt-" + address.ToString("x12", CultureInfo.InvariantCulture)
                : node.ContainerId is { } container ? "bt-" + container.ToString("N") : null;
            if (id is null || seen.Contains(id))
            {
                continue;
            }

            var mine = interfaces.Where(i => !claimed.Contains(i.Path) && Belongs(i, node)).ToList();
            foreach (var i in mine)
            {
                claimed.Add(i.Path);
            }

            var device = GetOrCreate(id, model, now);
            device.Address = node.BluetoothAddress;
            device.ContainerId = node.ContainerId;
            device.PnpInstanceId = node.InstanceId;
            device.PnpPresent = node.IsPresent;
            device.DriverBatteryPercent = node.DriverBatteryPercent;
            device.Filters = node.Filters;
            AssignInterfaces(device, mine, now);
            var previousTransport = device.Transport;
            device.Transport = mine.Any(i => i.Transport == Transport.Usb) ? Transport.Usb : Transport.Bluetooth;

            if (device.Transport == Transport.Usb)
            {
                // Plugged into the PC: the cable is the connection, whatever Bluetooth says.
                SetConnection(device, ConnectionState.Connected, inferred: false, now);
            }
            else if (device.Address is { } a && _links.TryGetValue(a, out var link))
            {
                UpdateConnectionFromLink(device, link, now);
            }
            else if (previousTransport == Transport.Usb)
            {
                // Cable removed and Bluetooth has not reported yet.
                SetConnection(device, ConnectionState.Unknown, inferred: true, now);
            }

            seen.Add(id);
        }

        // Collections not attached to a Bluetooth node: USB-connected devices, or Bluetooth ones
        // whose node could not be enumerated.
        var orphanGroups = interfaces
            .Where(i => !claimed.Contains(i.Path))
            .Select(i => (Info: i, Model: AppleDeviceCatalog.Find(i.VendorId, i.ProductId)))
            .Where(x => x.Model is not null && AppleDeviceCatalog.IsEnabled(x.Model, _settings.ShowExperimentalDevices))
            .GroupBy(x => OrphanKey(x.Info));

        foreach (var group in orphanGroups)
        {
            var id = group.Key;
            if (seen.Contains(id))
            {
                continue;
            }

            var first = group.First();
            var device = GetOrCreate(id, first.Model!, now);
            device.Address ??= DevicePaths.TryParseBluetoothAddress(first.Info.SerialNumber);
            device.ContainerId = first.Info.ContainerId;
            AssignInterfaces(device, group.Select(x => x.Info).ToList(), now);
            device.Transport = first.Info.Transport == Transport.Usb ? Transport.Usb : Transport.Bluetooth;
            if (device.Transport == Transport.Usb)
            {
                SetConnection(device, ConnectionState.Connected, inferred: false, now);
            }
            else if (device.Address is { } a && _links.TryGetValue(a, out var link))
            {
                UpdateConnectionFromLink(device, link, now);
            }

            seen.Add(id);
        }

        foreach (var gone in _devices.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            var device = _devices[gone];
            _log.Info($"Périphérique retiré : {device.Model.Name} ({gone})");
            _persisted[gone] = new PersistedDevice
            {
                Id = gone,
                ProductId = device.Model.ProductId,
                DisplayName = DisplayNameOf(device),
                LastReading = device.Reading is { } r ? new PersistedReading(r.Percent, r.Power, r.Source, r.Timestamp) : null,
                Alerts = device.Alerts,
                LastSeen = device.LastSeen,
            };
            _devices.Remove(gone);
            StateDirty = true;
        }
    }

    private static string OrphanKey(HidInterfaceInfo info)
    {
        var transport = info.Transport == Transport.Usb ? "usb" : "hid";
        if (info.Transport != Transport.Usb && DevicePaths.TryParseBluetoothAddress(info.SerialNumber) is { } address)
        {
            return "bt-" + address.ToString("x12", CultureInfo.InvariantCulture);
        }

        if (info.ContainerId is { } container)
        {
            return $"{transport}-{info.ProductId:x4}-{container:N}";
        }

        if (!string.IsNullOrWhiteSpace(info.SerialNumber))
        {
            return $"{transport}-{info.ProductId:x4}-{info.SerialNumber.Trim().ToLowerInvariant()}";
        }

        return $"{transport}-{info.ProductId:x4}";
    }

    private static bool Belongs(HidInterfaceInfo info, PnpDeviceNode node)
    {
        if (info.ProductId != node.ProductId)
        {
            return false;
        }

        if (info.ContainerId is { } c && node.ContainerId is { } n && c == n)
        {
            return true;
        }

        return node.BluetoothAddress is { } address
            && DevicePaths.TryParseBluetoothAddress(info.SerialNumber) == address;
    }

    private TrackedDevice GetOrCreate(string id, AppleDeviceModel model, DateTimeOffset now)
    {
        if (_devices.TryGetValue(id, out var existing))
        {
            existing.Model = model;
            existing.LastSeen = now;
            return existing;
        }

        var device = new TrackedDevice { Id = id, Model = model, LastSeen = now, NextPollAt = now };
        if (_persisted.TryGetValue(id, out var saved))
        {
            device.Alerts = saved.Alerts ?? AlertMemory.Empty;
            device.SavedName = saved.DisplayName;
            if (saved.LastReading is { } r && r.Percent is >= 1 and <= 100)
            {
                // Shown as "last known" only; never counts as a current measurement.
                device.Reading = new BatteryReading(r.Percent, r.Power, r.Source, r.Timestamp);
                device.ReadingThisSession = false;
            }
        }

        _devices[id] = device;
        _log.Info($"Périphérique détecté : {model.Name} ({id})");
        return device;
    }

    private void AssignInterfaces(TrackedDevice device, List<HidInterfaceInfo> interfaces, DateTimeOffset now)
    {
        var hadNone = device.Interfaces.Count == 0;
        device.Interfaces = interfaces;
        if (device.PreferredPath is not null && !interfaces.Any(i => string.Equals(i.Path, device.PreferredPath, StringComparison.OrdinalIgnoreCase)))
        {
            device.PreferredPath = null;
        }

        if (hadNone && interfaces.Count > 0 && IsPollable(device))
        {
            var soon = now + TimeSpan.FromSeconds(1);
            if (device.NextPollAt is null || device.NextPollAt > soon)
            {
                device.NextPollAt = soon;
            }
        }
    }

    private TrackedDevice? FindByLink(BluetoothLink link)
    {
        foreach (var device in _devices.Values)
        {
            if (device.Address == link.Address)
            {
                return device;
            }
        }

        if (link.ContainerId is { } container)
        {
            foreach (var device in _devices.Values)
            {
                if (device.ContainerId == container)
                {
                    return device;
                }
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ connection

    private void UpdateConnectionFromLink(TrackedDevice device, BluetoothLink link, DateTimeOffset now)
    {
        device.LinkName = string.IsNullOrWhiteSpace(link.Name) ? device.LinkName : link.Name.Trim();
        if (_radio is RadioState.Off or RadioState.Missing || device.Transport == Transport.Usb)
        {
            return;
        }

        var state = link.IsConnected ? ConnectionState.Connected : ConnectionState.Disconnected;
        SetConnection(device, state, inferred: false, now);
    }

    private void SetConnection(TrackedDevice device, ConnectionState state, bool inferred, DateTimeOffset now)
    {
        var previous = device.Connection;
        device.ConnectionInferred = inferred;
        if (previous == state)
        {
            return;
        }

        device.Connection = state;
        device.ConnectionChangedAt = now;
        _log.Info($"{device.Model.Name} ({device.Id}) : {Describe(previous)} → {Describe(state)}{(inferred ? " (déduit)" : "")}");

        switch (state)
        {
            case ConnectionState.Connected:
                device.ConsecutiveFailures = 0;
                device.LastFailure = ReadFailure.None;
                device.NextPollAt = now + ConnectSettleDelay;
                if (device.Interfaces.Count == 0)
                {
                    _discoveryRequested = true; // HID collections can appear only once connected
                }

                break;
            case ConnectionState.Disconnected:
                device.NextPollAt = inferred ? now + Interval : null;
                device.PreferredPath = null;
                break;
            default:
                device.NextPollAt ??= now + ConnectSettleDelay;
                break;
        }
    }

    private static string Describe(ConnectionState state) => state switch
    {
        ConnectionState.Connected => "connecté",
        ConnectionState.Disconnected => "déconnecté",
        _ => "inconnu",
    };

    private bool IsPollable(TrackedDevice device)
    {
        if (device.Transport == Transport.Usb)
        {
            return device.Interfaces.Count > 0;
        }

        if (_radio is RadioState.Off or RadioState.Missing)
        {
            return false;
        }

        // An authoritative "disconnected" means: wait for the watcher to report the reconnection.
        return device.Connection != ConnectionState.Disconnected || device.ConnectionInferred;
    }

    // ------------------------------------------------------------------ polling

    private void Poll(TrackedDevice device, DateTimeOffset now)
    {
        if (device.Interfaces.Count == 0 && now - _lastDiscovery > TimeSpan.FromSeconds(3))
        {
            Discover(now);
            if (!_devices.ContainsKey(device.Id))
            {
                return;
            }
        }

        device.LastAttemptAt = now;
        ReadResult result;
        try
        {
            result = _reader.Read(device.Interfaces, device.PreferredPath);
        }
        catch (Exception ex)
        {
            _log.Error($"Lecture de {device.Model.Name} impossible", ex);
            result = new ReadResult(null, ReadFailure.Error, null, []);
        }

        device.LastResult = result;

        if (result.Succeeded)
        {
            var report = result.Report!.Value;
            OnReading(device, new BatteryReading(report.Percent, report.Power, BatterySource.HidReport, now), now);
            device.PreferredPath = result.SuccessfulPath;
            return;
        }

        // The device cannot be asked directly: use the value a third-party driver publishes, but
        // only while Windows confirms the device is connected (the property survives disconnections).
        if (result.Failure is ReadFailure.NoReadableCollection or ReadFailure.NoInterfaces
            && device.Connection == ConnectionState.Connected && !device.ConnectionInferred)
        {
            var driverValue = ReadDriverValue(device);
            device.DriverBatteryPercent = driverValue;
            if (driverValue is >= 1 and <= 100)
            {
                OnReading(device, new BatteryReading(driverValue.Value, PowerState.Unknown, BatterySource.DriverProperty, now), now);
                device.LastFailure = result.Failure; // keep the reason visible in diagnostics
                return;
            }
        }

        OnFailure(device, result, now);
    }

    /// <summary>
    /// Level published by a third-party driver: first the value Windows aggregates for the device
    /// (cleared by Windows on disconnection), then the property on the device's own nodes.
    /// </summary>
    private int? ReadDriverValue(TrackedDevice device)
    {
        if (device.Address is { } address && _links.TryGetValue(address, out var link)
            && link.IsConnected && link.BatteryPercent is >= 1 and <= 100)
        {
            return link.BatteryPercent;
        }

        var instanceIds = new List<string>();
        if (device.PnpInstanceId is { } node)
        {
            instanceIds.Add(node);
        }

        instanceIds.AddRange(device.Interfaces.Select(i => i.InstanceId).OfType<string>());
        foreach (var instanceId in instanceIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (_pnp.ReadDriverBatteryPercent(instanceId) is >= 1 and <= 100 and var value)
                {
                    return value;
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"Propriété batterie du pilote illisible : {ex.Message}");
            }
        }

        return null;
    }

    private void OnReading(TrackedDevice device, BatteryReading reading, DateTimeOffset now)
    {
        var previous = device.Reading;
        device.Reading = reading;
        device.ReadingThisSession = true;
        device.LastFailure = ReadFailure.None;
        device.ConsecutiveFailures = 0;
        device.NextPollAt = now + Interval;
        device.LastSeen = now;

        if (device.Transport != Transport.Usb && (device.ConnectionInferred || device.Connection == ConnectionState.Unknown))
        {
            SetConnection(device, ConnectionState.Connected, inferred: true, now);
            device.NextPollAt = now + Interval;
        }

        if (previous is null || previous.Percent != reading.Percent || previous.Power != reading.Power || previous.Source != reading.Source)
        {
            _log.Info($"{device.Model.Name} ({device.Id}) : {reading.Percent} % ({reading.Power}, {reading.Source})");
            StateDirty = true;
        }

        var (memory, decision) = AlertPolicy.Evaluate(device.Alerts, reading.Percent, reading.Power, _settings.Notifications, now);
        if (memory != device.Alerts)
        {
            device.Alerts = memory;
            StateDirty = true;
        }

        if (decision is not null)
        {
            _log.Info($"Alerte {decision.Level} pour {device.Model.Name} ({decision.Percent} %)");
            _pendingAlerts.Add(new BatteryAlert(device.Id, DisplayNameOf(device), device.Model.Kind, decision.Level, decision.Percent, decision.Threshold));
        }
    }

    private void OnFailure(TrackedDevice device, ReadResult result, DateTimeOffset now)
    {
        var changed = device.LastFailure != result.Failure;
        device.LastFailure = result.Failure;
        device.ConsecutiveFailures++;

        if (result.Failure is ReadFailure.Disconnected or ReadFailure.NoInterfaces)
        {
            // The collection paths may have changed (reconnection, driver change): look again.
            _discoveryRequested = true;
        }

        switch (result.Failure)
        {
            case ReadFailure.Disconnected:
                device.PreferredPath = null;
                if (device.Transport != Transport.Usb && (device.ConnectionInferred || device.Connection == ConnectionState.Unknown))
                {
                    SetConnection(device, ConnectionState.Disconnected, inferred: true, now);
                }

                device.NextPollAt = device.Connection == ConnectionState.Disconnected && !device.ConnectionInferred
                    ? null
                    : now + Backoff(device.ConsecutiveFailures);
                break;

            case ReadFailure.NoReadableCollection:
            case ReadFailure.NoInterfaces:
                device.PreferredPath = null;
                device.NextPollAt = now + (Interval > UnreadableRetryDelay ? Interval : UnreadableRetryDelay);
                break;

            default:
                device.NextPollAt = now + Backoff(device.ConsecutiveFailures);
                break;
        }

        if (changed || device.ConsecutiveFailures is 1 or 5 || device.ConsecutiveFailures % 30 == 0)
        {
            var detail = string.Join(" ; ", result.Attempts.Select(a =>
                $"UP=0x{a.UsagePage:X4}/U=0x{a.Usage:X4} len={a.ReportLength} {a.Status} err={a.Win32Error}{(a.Bytes is null ? "" : " [" + a.Bytes + "]")}"));
            _log.Warn($"{device.Model.Name} ({device.Id}) : lecture sans résultat ({result.Failure}, échec n°{device.ConsecutiveFailures}) {detail}");
        }
    }

    private TimeSpan Backoff(int failures)
    {
        var delay = failures <= RetryDelays.Count ? RetryDelays[Math.Max(0, failures - 1)] : Interval;
        return delay < Interval ? delay : Interval;
    }

    // ------------------------------------------------------------------ snapshot

    private DeviceSnapshot ToSnapshot(TrackedDevice d, DateTimeOffset now)
    {
        var freshness = FreshnessOf(d, now);
        var thresholds = _settings.Notifications;
        var band = d.Reading is { } reading
            ? BatteryBands.Classify(reading.Percent, thresholds.Warning.Percent, thresholds.Important.Percent)
            : BatteryBand.Normal;

        return new DeviceSnapshot
        {
            Id = d.Id,
            ProductId = d.Model.ProductId,
            ModelName = d.Model.Name,
            DisplayName = DisplayNameOf(d),
            Kind = d.Model.Kind,
            Support = d.Model.Support,
            Transport = d.Transport,
            AddressMasked = d.Address is { } a ? Redaction.MaskAddress(a) : null,
            Connection = d.Connection,
            ConnectionInferred = d.ConnectionInferred,
            ConnectionChangedAt = d.ConnectionChangedAt,
            Reading = d.Reading,
            Freshness = freshness,
            Band = band,
            Issue = IssueOf(d, freshness),
            LastAttemptAt = d.LastAttemptAt,
            NextPollAt = IsPollable(d) ? d.NextPollAt : null,
            ConsecutiveFailures = d.ConsecutiveFailures,
        };
    }

    private Freshness FreshnessOf(TrackedDevice d, DateTimeOffset now)
    {
        if (d.Reading is not { } reading)
        {
            return Freshness.None;
        }

        if (d.Connection != ConnectionState.Connected || !d.ReadingThisSession)
        {
            // Not confirmed connected right now: whatever we have is a "last known" value.
            return d.Connection == ConnectionState.Disconnected || !d.ReadingThisSession ? Freshness.LastKnown : Freshness.Stale;
        }

        var age = now - reading.Timestamp;
        return age <= StaleAfter && age >= TimeSpan.FromSeconds(-5) ? Freshness.Live : Freshness.Stale;
    }

    private DeviceIssue IssueOf(TrackedDevice d, Freshness freshness)
    {
        if (d.Transport != Transport.Usb && _radio is RadioState.Off or RadioState.Missing)
        {
            return DeviceIssue.BluetoothOff;
        }

        if (d.Connection == ConnectionState.Disconnected)
        {
            return DeviceIssue.None;
        }

        if (d.Reading is { Source: BatterySource.DriverProperty } && freshness == Freshness.Live)
        {
            return DeviceIssue.DriverValue;
        }

        return d.LastFailure switch
        {
            ReadFailure.None => DeviceIssue.None,
            ReadFailure.NotReady when freshness != Freshness.Live => DeviceIssue.NotResponding,
            ReadFailure.NotReady => DeviceIssue.None,
            ReadFailure.NoReadableCollection when d.Transport == Transport.Usb => DeviceIssue.UsbNotReadable,
            ReadFailure.NoReadableCollection => DeviceIssue.BatteryReportUnavailable,
            ReadFailure.NoInterfaces => DeviceIssue.NoHidInterface,
            ReadFailure.Disconnected => DeviceIssue.NotResponding,
            _ when d.ConsecutiveFailures >= 3 && freshness != Freshness.Live => DeviceIssue.ReadFailing,
            _ => DeviceIssue.None,
        };
    }

    private string? ChoosePrimary(IReadOnlyList<DeviceSnapshot> devices)
    {
        if (devices.Count == 0)
        {
            return null;
        }

        if (_settings.PrimaryDeviceId is { } chosen && devices.Any(d => d.Id == chosen))
        {
            return chosen;
        }

        return devices
            .OrderBy(d => d.Support)
            .ThenBy(d => d.Kind == DeviceKind.Trackpad ? 0 : 1)
            .ThenBy(d => d.Connection == ConnectionState.Connected ? 0 : 1)
            .ThenBy(d => d.Freshness == Freshness.Live ? 0 : 1)
            .First().Id;
    }

    private static string DisplayNameOf(TrackedDevice d)
    {
        if (!string.IsNullOrWhiteSpace(d.LinkName))
        {
            return d.LinkName;
        }

        return !string.IsNullOrWhiteSpace(d.SavedName) ? d.SavedName : d.Model.Name;
    }

    private sealed class TrackedDevice
    {
        public required string Id { get; init; }

        public required AppleDeviceModel Model { get; set; }

        public ulong? Address { get; set; }

        public Guid? ContainerId { get; set; }

        public string? PnpInstanceId { get; set; }

        public bool PnpPresent { get; set; }

        public int? DriverBatteryPercent { get; set; }

        public IReadOnlyList<string> Filters { get; set; } = [];

        public List<HidInterfaceInfo> Interfaces { get; set; } = [];

        public string? PreferredPath { get; set; }

        public Transport Transport { get; set; } = Transport.Bluetooth;

        public string? LinkName { get; set; }

        public string? SavedName { get; set; }

        public ConnectionState Connection { get; set; } = ConnectionState.Unknown;

        public bool ConnectionInferred { get; set; } = true;

        public DateTimeOffset? ConnectionChangedAt { get; set; }

        public BatteryReading? Reading { get; set; }

        public bool ReadingThisSession { get; set; }

        public ReadFailure LastFailure { get; set; }

        public ReadResult? LastResult { get; set; }

        public DateTimeOffset? LastAttemptAt { get; set; }

        public int ConsecutiveFailures { get; set; }

        public DateTimeOffset? NextPollAt { get; set; }

        public AlertMemory Alerts { get; set; } = AlertMemory.Empty;

        public DateTimeOffset LastSeen { get; set; }
    }
}

/// <summary>Raw facts about one device for the diagnostic report.</summary>
public sealed record DeviceDiagnostics(
    string Id,
    string Model,
    ushort ProductId,
    Transport Transport,
    string? PnpInstanceId,
    bool PnpPresent,
    int? DriverBatteryPercent,
    IReadOnlyList<string> Filters,
    IReadOnlyList<HidInterfaceInfo> Interfaces,
    string? PreferredPath,
    ReadResult? LastResult,
    bool? WatcherConnected);
