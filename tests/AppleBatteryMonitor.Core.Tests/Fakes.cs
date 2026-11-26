using AppleBatteryMonitor.Core.Platform;

namespace AppleBatteryMonitor.Core.Tests;

/// <summary>
/// Scriptable HID platform. Each path answers from a queue of scripted results; when the queue is
/// empty it repeats <see cref="DefaultAnswer"/> (if set) or answers NotSupported.
/// </summary>
internal sealed class FakeHid : IHidPlatform
{
    private readonly Dictionary<string, Queue<HidRequestResult>> _scripts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HidRequestResult> _defaults = new(StringComparer.OrdinalIgnoreCase);

    public List<HidInterfaceInfo> Interfaces { get; } = [];

    public List<string> Requests { get; } = [];

    public int EnumerationCount { get; private set; }

    public bool ThrowOnEnumerate { get; set; }

    public IReadOnlyList<HidInterfaceInfo> EnumerateAppleInterfaces()
    {
        EnumerationCount++;
        if (ThrowOnEnumerate)
        {
            throw new InvalidOperationException("boom");
        }

        return Interfaces.ToList();
    }

    public HidRequestResult GetInputReport(string path, byte reportId, int reportLength, TimeSpan timeout)
    {
        Requests.Add(path);
        if (!Interfaces.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return HidRequestResult.Fail(HidRequestStatus.Disconnected, 2);
        }

        if (_scripts.TryGetValue(path, out var queue) && queue.Count > 0)
        {
            return queue.Dequeue();
        }

        return _defaults.TryGetValue(path, out var answer) ? answer : HidRequestResult.Fail(HidRequestStatus.NotSupported, 1);
    }

    public void Script(string path, params HidRequestResult[] results)
    {
        if (!_scripts.TryGetValue(path, out var queue))
        {
            queue = new Queue<HidRequestResult>();
            _scripts[path] = queue;
        }

        foreach (var r in results)
        {
            queue.Enqueue(r);
        }
    }

    public void Answer(string path, HidRequestResult result) => _defaults[path] = result;

    public void AnswerLevel(string path, byte percent, byte flags = 0x04) => Answer(path, Level(percent, flags));

    public static HidRequestResult Level(byte percent, byte flags = 0x04) => HidRequestResult.Ok([0x90, flags, percent]);
}

internal sealed class FakePnp : IPnpPlatform
{
    public List<PnpDeviceNode> Nodes { get; } = [];

    public Dictionary<string, int?> DriverValues { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<PnpDeviceNode> EnumerateAppleBluetoothNodes() => Nodes.ToList();

    public int? ReadDriverBatteryPercent(string instanceId) => DriverValues.TryGetValue(instanceId, out var v) ? v : null;
}

/// <summary>Builders for realistic Windows objects (paths and ids as measured on Windows 11).</summary>
internal static class Devices
{
    public const ulong TrackpadAddress = 0xD0C050AABBCC;
    public static readonly Guid TrackpadContainer = Guid.Parse("6a1c2f3e-1111-2222-3333-444455556666");

    public const string Col01 = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0324&col01#9&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    public const string Col02 = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0324&col02#9&1a2b3c4d&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    public const string NodeId = @"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0324\8&2f1e0c1&0&D0C050AABBCC_C00000000";

    public static HidInterfaceInfo MouseCollection(string path = Col01, ushort pid = 0x0324, Guid? container = null) => new()
    {
        Path = path,
        VendorId = 0x004C,
        ProductId = pid,
        UsagePage = 0x0001,
        Usage = 0x0002,
        InputReportLength = 8,
        InputReportIds = [0x02],
        SerialNumber = "d0c050aabbcc",
        ContainerId = container ?? TrackpadContainer,
    };

    public static HidInterfaceInfo VendorCollection(string path = Col02, ushort pid = 0x0324, Guid? container = null, bool declares90 = true) => new()
    {
        Path = path,
        VendorId = 0x004C,
        ProductId = pid,
        UsagePage = 0xFF00,
        Usage = 0x0014,
        InputReportLength = 3,
        InputReportIds = declares90 ? [0x90] : [],
        SerialNumber = "d0c050aabbcc",
        ContainerId = container ?? TrackpadContainer,
    };

    public static PnpDeviceNode TrackpadNode(bool present = true, int? driverBattery = null) => new()
    {
        InstanceId = NodeId,
        VendorId = 0x004C,
        ProductId = 0x0324,
        BluetoothAddress = TrackpadAddress,
        ContainerId = TrackpadContainer,
        FriendlyName = "Périphérique HID Bluetooth",
        IsPresent = present,
        DriverBatteryPercent = driverBattery,
    };
}
