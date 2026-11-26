using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Diagnostics;

namespace AppleBatteryMonitor.Core.Tests;

public class BatteryReportTests
{
    [Fact]
    public void Decodes_measured_windows_report()
    {
        // Measured on Windows 11 (PeripheralBatteryMonitor issue #9): 90 04 64 = 100 %, on battery.
        var r = AppleBatteryReport.Decode([0x90, 0x04, 0x64]);
        Assert.True(r.IsValid);
        Assert.Equal(100, r.Percent);
        Assert.Equal(PowerState.OnBattery, r.Power);
    }

    [Fact]
    public void Reads_level_from_third_byte_not_flags()
    {
        // The Linux bug: reading byte 1 gave "3 %" or "4 %". Byte 2 is the level.
        var r = AppleBatteryReport.Decode([0x90, 0x03, 0x4A]);
        Assert.Equal(74, r.Percent);
    }

    [Theory]
    [InlineData(0x02, 55, PowerState.Charging)]
    [InlineData(0x03, 100, PowerState.Charged)]
    [InlineData(0x02, 100, PowerState.Charged)]
    [InlineData(0x04, 55, PowerState.OnBattery)]
    [InlineData(0x01, 55, PowerState.OnBattery)]
    [InlineData(0x00, 99, PowerState.OnBattery)]
    public void Charging_comes_only_from_external_power_bit(byte flags, byte level, PowerState expected)
    {
        Assert.Equal(expected, AppleBatteryReport.Decode([0x90, flags, level]).Power);
    }

    [Fact]
    public void Zero_level_is_never_a_reading()
    {
        var r = AppleBatteryReport.Decode([0x90, 0x04, 0x00]);
        Assert.False(r.IsValid);
        Assert.Equal(ReportDecodeStatus.EmptyLevel, r.Status);
    }

    [Theory]
    [InlineData(new byte[] { 0x90, 0x04, 101 }, ReportDecodeStatus.OutOfRange)]
    [InlineData(new byte[] { 0x90, 0x04, 255 }, ReportDecodeStatus.OutOfRange)]
    [InlineData(new byte[] { 0x91, 0x04, 50 }, ReportDecodeStatus.Malformed)]
    [InlineData(new byte[] { 0x90, 0x04 }, ReportDecodeStatus.Malformed)]
    [InlineData(new byte[] { }, ReportDecodeStatus.Malformed)]
    public void Rejects_invalid_reports(byte[] bytes, ReportDecodeStatus expected)
    {
        var r = AppleBatteryReport.Decode(bytes);
        Assert.False(r.IsValid);
        Assert.Equal(expected, r.Status);
    }

    [Fact]
    public void Accepts_longer_buffers()
    {
        // Report 0x9b-style longer buffers: only the first three bytes matter.
        Assert.Equal(42, AppleBatteryReport.Decode([0x90, 0x00, 42, 7, 7, 7]).Percent);
    }

    [Fact]
    public void Hex_dump()
    {
        Assert.Equal("90 04 64", AppleBatteryReport.Hex([0x90, 0x04, 0x64]));
        Assert.Equal("", AppleBatteryReport.Hex([]));
    }
}

public class DevicePathTests
{
    [Theory]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0324&col02#9&1&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}", Transport.Bluetooth)]
    [InlineData(@"\\?\hid#vid_05ac&pid_0265&mi_01&col02#8&abc&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}", Transport.Usb)]
    [InlineData(@"\\?\hid#{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&01004c_pid&0324_rev&0100#a&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", Transport.BluetoothLowEnergy)]
    [InlineData("", Transport.Unknown)]
    [InlineData(null, Transport.Unknown)]
    public void Detects_transport(string? path, Transport expected) => Assert.Equal(expected, DevicePaths.GetTransport(path));

    [Fact]
    public void Extracts_address_from_bthenum_instance_id()
    {
        Assert.Equal(0xD0C050AABBCCUL, DevicePaths.TryGetBluetoothAddress(Devices.NodeId));
        Assert.Null(DevicePaths.TryGetBluetoothAddress(@"HID\VID_05AC&PID_0265&MI_01\8&ABC&0&0000"));
    }

    [Theory]
    [InlineData("d0:c0:50:aa:bb:cc")]
    [InlineData("D0C050AABBCC")]
    [InlineData("d0-c0-50-aa-bb-cc")]
    [InlineData(" d0c050aabbcc ")]
    public void Parses_addresses(string text) => Assert.Equal(0xD0C050AABBCCUL, DevicePaths.TryParseBluetoothAddress(text));

    [Theory]
    [InlineData("C02XK0ABJHD3")] // a real-looking Apple serial number (not hex)
    [InlineData("d0c050aabbccdd")]
    [InlineData("000000000000")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_non_addresses(string? text) => Assert.Null(DevicePaths.TryParseBluetoothAddress(text));

    [Theory]
    [InlineData(@"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0324", 0x004C, 0x0324)]
    [InlineData(@"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&000205ac_PID&0265", 0x05AC, 0x0265)]
    [InlineData(@"USB\VID_05AC&PID_0265&MI_01", 0x05AC, 0x0265)]
    [InlineData(@"HID\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&01004c_PID&0324_REV&0100", 0x004C, 0x0324)]
    public void Parses_vid_pid(string id, int vid, int pid)
    {
        var parsed = DevicePaths.TryGetVidPid(id);
        Assert.NotNull(parsed);
        Assert.Equal((ushort)vid, parsed.Value.VendorId);
        Assert.Equal((ushort)pid, parsed.Value.ProductId);
    }

    [Fact]
    public void Formats_address() => Assert.Equal("D0:C0:50:AA:BB:CC", DevicePaths.FormatAddress(0xD0C050AABBCC));

    [Fact]
    public void Catalog_knows_both_trackpads_as_supported()
    {
        Assert.Equal(SupportLevel.Supported, AppleDeviceCatalog.Find(0x05AC, 0x0265)!.Support);
        Assert.Equal(SupportLevel.Supported, AppleDeviceCatalog.Find(0x004C, 0x0324)!.Support);
        Assert.Equal(DeviceKind.Trackpad, AppleDeviceCatalog.Find(0x004C, 0x0265)!.Kind);
        Assert.Null(AppleDeviceCatalog.Find(0x046D, 0x0265)); // Logitech vendor id
        Assert.Null(AppleDeviceCatalog.Find(0x05AC, 0x030E)); // first Magic Trackpad: no 0x90 report
    }

    [Fact]
    public void Only_trackpads_are_supported_by_default()
    {
        foreach (var model in AppleDeviceCatalog.All)
        {
            var expected = model.Kind == DeviceKind.Trackpad;
            Assert.Equal(expected, AppleDeviceCatalog.IsEnabled(model, includeExperimental: false));
            Assert.True(AppleDeviceCatalog.IsEnabled(model, includeExperimental: true));
        }
    }
}

public class RedactionTests
{
    [Fact]
    public void Masks_separated_addresses() =>
        Assert.Equal("addr xx:xx:xx:xx:BB:CC ok", Redaction.MaskAddresses("addr D0:C0:50:AA:BB:CC ok"));

    [Fact]
    public void Masks_addresses_inside_instance_ids()
    {
        var masked = Redaction.MaskAddresses(Devices.NodeId);
        Assert.DoesNotContain("D0C050AA", masked, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("xxxxxxxxBBCC_C00000000", masked);
    }

    [Fact]
    public void Leaves_guids_alone()
    {
        const string text = "{4d1e55b2-f16f-11cf-88cb-001111000030}";
        Assert.Equal(text, Redaction.MaskAddresses(text));
    }

    [Fact]
    public void Masks_serial_numbers_in_text() =>
        Assert.Equal("serial=xxxxxxxxbbcc", Redaction.MaskAddresses("serial=d0c050aabbcc"));
}
