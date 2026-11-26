using AppleBatteryMonitor.Core.Devices;

namespace AppleBatteryMonitor.Core.Platform;

/// <summary>One HID top-level collection, as Windows exposes it (one device path per collection).</summary>
public sealed record HidInterfaceInfo
{
    public required string Path { get; init; }

    public ushort VendorId { get; init; }

    public ushort ProductId { get; init; }

    public ushort UsagePage { get; init; }

    public ushort Usage { get; init; }

    /// <summary>Largest input report of the collection, report id byte included.</summary>
    public int InputReportLength { get; init; }

    public int FeatureReportLength { get; init; }

    /// <summary>
    /// Input report ids the collection declares (from its preparsed data). Empty when they could
    /// not be read — then nothing is assumed.
    /// </summary>
    public IReadOnlyList<byte> InputReportIds { get; init; } = [];

    /// <summary>HID serial number. Apple peripherals put their Bluetooth address here.</summary>
    public string? SerialNumber { get; init; }

    public string? ProductName { get; init; }

    /// <summary>Windows container id: identical for every node of one physical device.</summary>
    public Guid? ContainerId { get; init; }

    public string? InstanceId { get; init; }

    public Transport Transport => DevicePaths.GetTransport(Path);

    /// <summary>Vendor-defined usage page: where Apple puts the battery report.</summary>
    public bool IsVendorDefined => UsagePage >= 0xFF00;

    /// <summary>
    /// Mouse and keyboard collections: Windows reserves them for itself and refuses report
    /// requests from applications.
    /// </summary>
    public bool IsSystemReserved => UsagePage == 0x01 && Usage is 0x02 or 0x06;

    public bool DeclaresInputReport(byte reportId) => InputReportIds.Contains(reportId);
}

/// <summary>Result category of a HID request.</summary>
public enum HidRequestStatus
{
    Success,

    /// <summary>The device is asleep or busy (ERROR_NOT_READY…): try again a bit later.</summary>
    NotReady,

    /// <summary>No answer within the time limit; the request was cancelled.</summary>
    Timeout,

    /// <summary>This collection does not support the request (wrong collection, unknown report id).</summary>
    NotSupported,

    AccessDenied,

    /// <summary>The device is gone (unplugged, out of range, switched off).</summary>
    Disconnected,

    /// <summary>Any other failure.</summary>
    Failed,
}

/// <summary>Outcome of a HID request. <see cref="Data"/> is empty unless <see cref="Status"/> is Success.</summary>
public readonly record struct HidRequestResult(HidRequestStatus Status, byte[] Data, int Win32Error)
{
    public static HidRequestResult Ok(byte[] data) => new(HidRequestStatus.Success, data, 0);

    public static HidRequestResult Fail(HidRequestStatus status, int win32Error) => new(status, [], win32Error);
}

/// <summary>Access to HID collections. Implemented with Win32 on Windows, faked in tests.</summary>
public interface IHidPlatform
{
    /// <summary>Lists the HID collections of Apple devices currently present.</summary>
    IReadOnlyList<HidInterfaceInfo> EnumerateAppleInterfaces();

    /// <summary>
    /// Asks the device for an input report (HID GET_REPORT). Must never block longer than
    /// <paramref name="timeout"/> (plus a small margin for cancellation).
    /// </summary>
    HidRequestResult GetInputReport(string path, byte reportId, int reportLength, TimeSpan timeout);
}

/// <summary>
/// A Bluetooth HID service node of an Apple peripheral (<c>BTHENUM\{00001124-…}</c>), present or not.
/// </summary>
public sealed record PnpDeviceNode
{
    public required string InstanceId { get; init; }

    public ushort VendorId { get; init; }

    public ushort ProductId { get; init; }

    public ulong? BluetoothAddress { get; init; }

    public Guid? ContainerId { get; init; }

    public string? FriendlyName { get; init; }

    /// <summary>Windows considers the node present (paired and radio on), not "connected".</summary>
    public bool IsPresent { get; init; }

    /// <summary>
    /// Battery percentage published in the node's properties by a third-party driver, if any
    /// (<c>{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2</c>).
    /// </summary>
    public int? DriverBatteryPercent { get; init; }

    /// <summary>Filter drivers on the node, for diagnostics (a filter can hide the battery report).</summary>
    public IReadOnlyList<string> Filters { get; init; } = [];
}

/// <summary>Plug and Play queries. Implemented with SetupAPI on Windows, faked in tests.</summary>
public interface IPnpPlatform
{
    /// <summary>Bluetooth HID nodes of Apple peripherals, including non-present ones.</summary>
    IReadOnlyList<PnpDeviceNode> EnumerateAppleBluetoothNodes();

    /// <summary>Re-reads the driver-published battery property of one node.</summary>
    int? ReadDriverBatteryPercent(string instanceId);
}

/// <summary>State of the PC's Bluetooth radio.</summary>
public enum RadioState
{
    Unknown,
    On,
    Off,

    /// <summary>No Bluetooth adapter at all.</summary>
    Missing,
}

/// <summary>Connection information for one paired Bluetooth device, from Windows' device watcher.</summary>
/// <param name="Address">Bluetooth address.</param>
/// <param name="ContainerId">Container id, to match the device's HID nodes.</param>
/// <param name="Name">Name shown in Windows' Bluetooth settings (can be renamed by the user).</param>
/// <param name="IsConnected">Live connection state.</param>
/// <param name="BatteryPercent">
/// Battery level Windows itself associates with the device (the value its Bluetooth settings
/// show), when a driver provides one. Windows clears it while the device is disconnected.
/// </param>
public sealed record BluetoothLink(ulong Address, Guid? ContainerId, string? Name, bool IsConnected, int? BatteryPercent = null);
