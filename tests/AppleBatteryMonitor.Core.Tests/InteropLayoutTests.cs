using System.Runtime.InteropServices;
using AppleBatteryMonitor.Core.Platform;
using AppleBatteryMonitor.Core.Platform.Windows;

namespace AppleBatteryMonitor.Core.Tests;

/// <summary>
/// Native structure layouts checked against the Windows SDK, on 64-bit (x64 and ARM64 share the
/// layout). A wrong layout would corrupt memory on Windows; these tests catch it on any OS.
/// </summary>
public class InteropLayoutTests
{
    [Fact]
    public void Runs_as_64_bit() => Assert.Equal(8, IntPtr.Size);

    [Fact]
    public unsafe void Hid_structures_match_sdk()
    {
        Assert.Equal(12, sizeof(HIDD_ATTRIBUTES));
        Assert.Equal(64, sizeof(HIDP_CAPS));
        Assert.Equal(72, sizeof(HIDP_VALUE_CAPS));
        Assert.Equal(72, sizeof(HIDP_BUTTON_CAPS));

        Assert.Equal(2, (int)Marshal.OffsetOf<HIDP_VALUE_CAPS>(nameof(HIDP_VALUE_CAPS.ReportID)));
        Assert.Equal(2, (int)Marshal.OffsetOf<HIDP_BUTTON_CAPS>(nameof(HIDP_BUTTON_CAPS.ReportID)));
        Assert.Equal(18, (int)Marshal.OffsetOf<HIDP_VALUE_CAPS>(nameof(HIDP_VALUE_CAPS.BitSize)));
        Assert.Equal(40, (int)Marshal.OffsetOf<HIDP_VALUE_CAPS>(nameof(HIDP_VALUE_CAPS.LogicalMin)));
        Assert.Equal(56, (int)Marshal.OffsetOf<HIDP_VALUE_CAPS>(nameof(HIDP_VALUE_CAPS.UsageMin)));
        Assert.Equal(56, (int)Marshal.OffsetOf<HIDP_BUTTON_CAPS>(nameof(HIDP_BUTTON_CAPS.UsageMin)));
        Assert.Equal(4, (int)Marshal.OffsetOf<HIDP_CAPS>(nameof(HIDP_CAPS.InputReportByteLength)));
        Assert.Equal(44, (int)Marshal.OffsetOf<HIDP_CAPS>(nameof(HIDP_CAPS.NumberLinkCollectionNodes)));
        Assert.Equal(48, (int)Marshal.OffsetOf<HIDP_CAPS>(nameof(HIDP_CAPS.NumberInputValueCaps)));
    }

    [Fact]
    public unsafe void SetupApi_structures_match_sdk()
    {
        Assert.Equal(32, sizeof(SP_DEVICE_INTERFACE_DATA));
        Assert.Equal(32, sizeof(SP_DEVINFO_DATA));
        Assert.Equal(20, sizeof(DEVPROPKEY));
        Assert.Equal(32, sizeof(OVERLAPPED));
        Assert.Equal(24, (int)Marshal.OffsetOf<OVERLAPPED>(nameof(OVERLAPPED.hEvent)));
        Assert.Equal(20, (int)Marshal.OffsetOf<SP_DEVINFO_DATA>(nameof(SP_DEVINFO_DATA.DevInst)));
    }

    [Fact]
    public void Ioctl_code_matches_hidclass_h() => Assert.Equal(0x000B01A2u, Native.IOCTL_HID_GET_INPUT_REPORT);

    [Fact]
    public void Property_keys_match_published_values()
    {
        Assert.Equal(Guid.Parse("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), DevPropKeys.BluetoothBattery.fmtid);
        Assert.Equal(2u, DevPropKeys.BluetoothBattery.pid);
        Assert.Equal(Guid.Parse("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), DevPropKeys.BatteryLife.fmtid);
        Assert.Equal(10u, DevPropKeys.BatteryLife.pid);
        Assert.Equal(Guid.Parse("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), DevPropKeys.ContainerId.fmtid);
    }

    [Theory]
    [InlineData(21, HidRequestStatus.NotReady)]     // sleeping Magic device (measured)
    [InlineData(1, HidRequestStatus.NotSupported)]  // Col01 answer (measured)
    [InlineData(87, HidRequestStatus.NotSupported)]
    [InlineData(1167, HidRequestStatus.Disconnected)]
    [InlineData(2, HidRequestStatus.Disconnected)]
    [InlineData(5, HidRequestStatus.AccessDenied)]
    [InlineData(995, HidRequestStatus.Timeout)]
    [InlineData(31, HidRequestStatus.Failed)]
    [InlineData(12345, HidRequestStatus.Failed)]
    public void Win32_errors_are_classified(int error, HidRequestStatus expected) =>
        Assert.Equal(expected, WindowsHidPlatform.Classify(error));
}
