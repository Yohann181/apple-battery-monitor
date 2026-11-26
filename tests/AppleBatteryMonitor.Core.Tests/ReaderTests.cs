using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Platform;

namespace AppleBatteryMonitor.Core.Tests;

public class ReaderTests
{
    private readonly FakeHid _hid = new();

    private ReadResult Read(string? preferred = null) => new AppleBatteryReader(_hid).Read(_hid.Interfaces, preferred);

    [Fact]
    public void Stock_windows_layout_reads_vendor_collection_only()
    {
        // Windows 11 + stock driver: Col01 (mouse, reserved) + Col02 (vendor, report 0x90).
        _hid.Interfaces.Add(Devices.MouseCollection());
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.AnswerLevel(Devices.Col02, 64);

        var r = Read();

        Assert.True(r.Succeeded);
        Assert.Equal(64, r.Report!.Value.Percent);
        Assert.Equal(Devices.Col02, r.SuccessfulPath);
        Assert.Equal([Devices.Col02], _hid.Requests); // the reserved mouse collection is never asked
    }

    [Fact]
    public void Vendor_collection_is_tried_even_when_caps_are_unknown()
    {
        _hid.Interfaces.Add(Devices.VendorCollection(declares90: false));
        _hid.AnswerLevel(Devices.Col02, 30);
        Assert.Equal(30, Read().Report!.Value.Percent);
    }

    [Fact]
    public void Asleep_device_stops_the_round()
    {
        const string other = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0324&col03#9&1a2b3c4d&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Interfaces.Add(Devices.VendorCollection(other, declares90: false));
        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.NotReady, 21));

        var r = Read();

        Assert.Equal(ReadFailure.NotReady, r.Failure);
        Assert.Single(_hid.Requests); // no point asking the other collections of a sleeping device
    }

    [Fact]
    public void Timeout_counts_as_not_ready()
    {
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.Timeout, 1460));
        Assert.Equal(ReadFailure.NotReady, Read().Failure);
    }

    [Fact]
    public void Empty_level_means_retry_later()
    {
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Answer(Devices.Col02, HidRequestResult.Ok([0x90, 0x04, 0x00]));
        var r = Read();
        Assert.False(r.Succeeded);
        Assert.Equal(ReadFailure.NotReady, r.Failure);
    }

    [Fact]
    public void Descriptor_replaced_by_third_party_driver_is_diagnosed()
    {
        // Filter driver: a single mouse collection, no vendor collection.
        _hid.Interfaces.Add(Devices.MouseCollection());
        var r = Read();
        Assert.Equal(ReadFailure.NoReadableCollection, r.Failure);
        Assert.Empty(_hid.Requests);
    }

    [Fact]
    public void Unsupported_collection_falls_through_to_next()
    {
        const string first = @"\\?\hid#vid_05ac&pid_0265&mi_01&col02#8&1&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        const string second = @"\\?\hid#vid_05ac&pid_0265&mi_01&col03#8&1&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(Devices.VendorCollection(first, pid: 0x0265, declares90: false));
        _hid.Interfaces.Add(Devices.VendorCollection(second, pid: 0x0265, declares90: false));
        _hid.Answer(first, HidRequestResult.Fail(HidRequestStatus.NotSupported, 1));
        _hid.AnswerLevel(second, 12);

        var r = Read();

        Assert.Equal(12, r.Report!.Value.Percent);
        Assert.Equal(2, r.Attempts.Count);
    }

    [Fact]
    public void Preferred_path_goes_first()
    {
        const string other = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0324&col03#9&1a2b3c4d&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Interfaces.Add(Devices.VendorCollection(other));
        _hid.AnswerLevel(other, 50);
        _hid.AnswerLevel(Devices.Col02, 51);

        Assert.Equal(50, Read(preferred: other).Report!.Value.Percent);
    }

    [Fact]
    public void Disconnected_is_reported()
    {
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.Disconnected, 1167));
        Assert.Equal(ReadFailure.Disconnected, Read().Failure);
    }

    [Fact]
    public void Garbage_answer_is_invalid_data()
    {
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.Answer(Devices.Col02, HidRequestResult.Ok([0x90, 0x04, 0xC8]));
        var r = Read();
        Assert.Equal(ReadFailure.InvalidData, r.Failure);
        Assert.Equal("90 04 c8", r.Attempts[0].Bytes);
    }

    [Fact]
    public void No_interfaces()
    {
        Assert.Equal(ReadFailure.NoInterfaces, Read().Failure);
    }

    [Fact]
    public void Too_short_collections_are_skipped()
    {
        _hid.Interfaces.Add(Devices.VendorCollection(declares90: false) with { InputReportLength = 2 });
        Assert.Equal(ReadFailure.NoReadableCollection, Read().Failure);
    }

    [Fact]
    public void Request_uses_collection_report_length()
    {
        var hid = new LengthRecordingHid();
        hid.Interfaces.Add(Devices.VendorCollection() with { InputReportLength = 15 });
        new AppleBatteryReader(hid).Read(hid.Interfaces, null);
        Assert.Equal(15, hid.LastLength);
    }

    private sealed class LengthRecordingHid : IHidPlatform
    {
        public List<HidInterfaceInfo> Interfaces { get; } = [];

        public int LastLength { get; private set; }

        public IReadOnlyList<HidInterfaceInfo> EnumerateAppleInterfaces() => Interfaces;

        public HidRequestResult GetInputReport(string path, byte reportId, int reportLength, TimeSpan timeout)
        {
            LastLength = reportLength;
            Assert.Equal(0x90, reportId);
            Assert.True(timeout > TimeSpan.Zero);
            return FakeHid.Level(77);
        }
    }
}
