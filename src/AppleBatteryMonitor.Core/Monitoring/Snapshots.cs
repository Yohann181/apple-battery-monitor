using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Platform;

namespace AppleBatteryMonitor.Core.Monitoring;

public enum ConnectionState
{
    /// <summary>Not known yet (Windows has not answered, or no source is available).</summary>
    Unknown,
    Connected,
    Disconnected,
}

/// <summary>How much the displayed level can be trusted right now.</summary>
public enum Freshness
{
    /// <summary>No level has ever been obtained.</summary>
    None,

    /// <summary>Measured recently on a connected device: shown as the current level.</summary>
    Live,

    /// <summary>Device connected but the last successful measurement is old: shown with its age, never as current.</summary>
    Stale,

    /// <summary>Device disconnected (or value from a previous session): shown as "last known".</summary>
    LastKnown,
}

/// <summary>Something the user should know about a device, in addition to its level.</summary>
public enum DeviceIssue
{
    None,

    /// <summary>The Bluetooth radio is off.</summary>
    BluetoothOff,

    /// <summary>The device does not answer at the moment (asleep or busy); retrying.</summary>
    NotResponding,

    /// <summary>Repeated errors other than "not ready".</summary>
    ReadFailing,

    /// <summary>Connected, but no HID collection carries the battery report (third-party driver?).</summary>
    BatteryReportUnavailable,

    /// <summary>The level comes from a third-party driver's published value, not from the device.</summary>
    DriverValue,

    /// <summary>Connected by cable: Windows does not expose the battery report over USB here.</summary>
    UsbNotReadable,

    /// <summary>Windows lists the device but exposes no HID collection for it right now.</summary>
    NoHidInterface,
}

/// <summary>Immutable view of one device, for the interface.</summary>
public sealed record DeviceSnapshot
{
    public required string Id { get; init; }

    public ushort ProductId { get; init; }

    public required string ModelName { get; init; }

    public required string DisplayName { get; init; }

    public DeviceKind Kind { get; init; }

    public SupportLevel Support { get; init; }

    public Transport Transport { get; init; }

    /// <summary>Partially masked Bluetooth address (last two bytes only).</summary>
    public string? AddressMasked { get; init; }

    public ConnectionState Connection { get; init; }

    /// <summary>True when the connection state was deduced from read results rather than reported by Windows.</summary>
    public bool ConnectionInferred { get; init; }

    public DateTimeOffset? ConnectionChangedAt { get; init; }

    /// <summary>Last successful measurement, whatever its age. Check <see cref="Freshness"/> before presenting it.</summary>
    public BatteryReading? Reading { get; init; }

    public Freshness Freshness { get; init; }

    public BatteryBand Band { get; init; }

    public DeviceIssue Issue { get; init; }

    public DateTimeOffset? LastAttemptAt { get; init; }

    public DateTimeOffset? NextPollAt { get; init; }

    public int ConsecutiveFailures { get; init; }

    /// <summary>The level to present as current, or null. Encodes the "never show an old value as current" rule.</summary>
    public int? CurrentPercent => Freshness == Freshness.Live ? Reading?.Percent : null;
}

/// <summary>Immutable view of everything the monitor knows.</summary>
public sealed record MonitorSnapshot
{
    public DateTimeOffset GeneratedAt { get; init; }

    public IReadOnlyList<DeviceSnapshot> Devices { get; init; } = [];

    public string? PrimaryDeviceId { get; init; }

    public RadioState Radio { get; init; }

    public bool LinkWatcherAvailable { get; init; }

    public int PollIntervalSeconds { get; init; }

    public DeviceSnapshot? Primary => PrimaryDeviceId is null ? null : Devices.FirstOrDefault(d => d.Id == PrimaryDeviceId);

    public static MonitorSnapshot Empty { get; } = new();
}

/// <summary>A notification the interface must show.</summary>
public sealed record BatteryAlert(string DeviceId, string DeviceName, DeviceKind Kind, AlertLevel Level, int Percent, int Threshold);

/// <summary>Last reading saved between runs (shown as "last known", never as current).</summary>
public sealed record PersistedReading(int Percent, PowerState Power, BatterySource Source, DateTimeOffset Timestamp);

/// <summary>What is remembered about a device between runs.</summary>
public sealed record PersistedDevice
{
    public required string Id { get; init; }

    public ushort ProductId { get; init; }

    public string? DisplayName { get; init; }

    public PersistedReading? LastReading { get; init; }

    public AlertMemory Alerts { get; init; } = AlertMemory.Empty;

    public DateTimeOffset LastSeen { get; init; }
}

/// <summary>Runtime state persisted between runs (separate from user settings).</summary>
public sealed record AppState
{
    public int SchemaVersion { get; init; } = 1;

    public IReadOnlyList<PersistedDevice> Devices { get; init; } = [];
}
