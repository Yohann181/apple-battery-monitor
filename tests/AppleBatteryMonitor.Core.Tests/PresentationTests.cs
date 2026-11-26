using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Platform;
using AppleBatteryMonitor.Core.Presentation;
using AppleBatteryMonitor.Core.Rendering;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Tests;

public class PresentationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 22, 0, 0, TimeSpan.Zero);

    private static DeviceSnapshot Device(Freshness freshness, int? percent, ConnectionState connection = ConnectionState.Connected,
        PowerState power = PowerState.OnBattery, BatteryBand band = BatteryBand.Normal, DeviceIssue issue = DeviceIssue.None, TimeSpan? age = null) => new()
    {
        Id = "bt-1",
        ModelName = "Magic Trackpad (USB‑C)",
        DisplayName = "Magic Trackpad de Yohann",
        Kind = DeviceKind.Trackpad,
        Connection = connection,
        Freshness = freshness,
        Band = band,
        Issue = issue,
        Reading = percent is { } p ? new BatteryReading(p, power, BatterySource.HidReport, Now - (age ?? TimeSpan.FromSeconds(30))) : null,
    };

    private static MonitorSnapshot Snapshot(DeviceSnapshot? device, RadioState radio = RadioState.On) => new()
    {
        Devices = device is null ? [] : [device],
        PrimaryDeviceId = device?.Id,
        Radio = radio,
    };

    [Fact]
    public void Live_level_is_drawn_and_described()
    {
        var d = Device(Freshness.Live, 76);
        Assert.Equal(new TrayIconState(76, BatteryBand.Normal, false, false), TrayPresentation.IconState(d));
        Assert.Equal("Magic Trackpad de Yohann\n76 % — mesuré à 21:59", TrayPresentation.Tooltip(Snapshot(d), Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Charging_is_shown()
    {
        var d = Device(Freshness.Live, 40, power: PowerState.Charging);
        Assert.True(TrayPresentation.IconState(d).Charging);
        Assert.Contains("en charge", TrayPresentation.Tooltip(Snapshot(d), Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Disconnected_value_never_appears_on_the_icon()
    {
        var d = Device(Freshness.LastKnown, 76, ConnectionState.Disconnected, age: TimeSpan.FromHours(2));
        var icon = TrayPresentation.IconState(d);
        Assert.Null(icon.Percent);
        Assert.True(icon.Muted);
        Assert.Equal("Magic Trackpad de Yohann\nDéconnecté — dernière valeur 76 % (à 20:00)", TrayPresentation.Tooltip(Snapshot(d), Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Stale_value_is_faded_and_dated()
    {
        var d = Device(Freshness.Stale, 60, age: TimeSpan.FromMinutes(13));
        var icon = TrayPresentation.IconState(d);
        Assert.Equal(60, icon.Percent);
        Assert.True(icon.Muted);
        Assert.False(icon.Charging);
        Assert.Contains("à 21:47", TrayPresentation.Tooltip(Snapshot(d), Now, TimeZoneInfo.Utc));
        Assert.Contains("pas de mesure récente", TrayPresentation.Tooltip(Snapshot(d), Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Previous_session_value_is_not_shown_while_connected()
    {
        var d = Device(Freshness.LastKnown, 50);
        Assert.Null(TrayPresentation.IconState(d).Percent);
        Assert.EndsWith("Mesure en cours…", TrayPresentation.Tooltip(Snapshot(d), Now));
    }

    [Theory]
    [InlineData(RadioState.On, "Aucun Magic Trackpad détecté")]
    [InlineData(RadioState.Off, "Bluetooth désactivé")]
    [InlineData(RadioState.Missing, "Aucun adaptateur Bluetooth")]
    public void No_device(RadioState radio, string expected) =>
        Assert.Equal("Apple Battery Monitor\n" + expected, TrayPresentation.Tooltip(Snapshot(null, radio), Now));

    [Fact]
    public void Issues_are_explained()
    {
        var d = Device(Freshness.None, null, issue: DeviceIssue.BatteryReportUnavailable);
        Assert.Contains("non accessible", TrayPresentation.Tooltip(Snapshot(d), Now));
    }

    [Fact]
    public void Tooltip_never_exceeds_windows_limit()
    {
        var d = Device(Freshness.LastKnown, 76, ConnectionState.Disconnected) with { DisplayName = new string('x', 300) };
        var text = TrayPresentation.Tooltip(Snapshot(d), Now);
        Assert.True(text.Length <= TrayPresentation.MaxTooltipLength, $"{text.Length}");
        Assert.Contains("dernière valeur 76 %", text);
    }

    [Theory]
    [InlineData(0, "à 22:00")]
    [InlineData(21 * 3600, "à 01:00")]
    [InlineData(23 * 3600, "hier à 23:00")]
    [InlineData(4 * 86400, "le 22/11 à 22:00")]
    public void Absolute_times(int secondsAgo, string expected) =>
        Assert.Equal(expected, TrayPresentation.When(Now.AddSeconds(-secondsAgo), Now, TimeZoneInfo.Utc));

    [Fact]
    public void Absolute_times_use_local_zone()
    {
        var paris = TimeZoneInfo.CreateCustomTimeZone("test+1", TimeSpan.FromHours(1), "test", "test");
        Assert.Equal("à 23:00", TrayPresentation.When(Now, Now, paris));
    }

    [Theory]
    [InlineData(5, "à l'instant")]
    [InlineData(42, "il y a 42 s")]
    [InlineData(600, "il y a 10 min")]
    [InlineData(7200, "il y a 2 h")]
    [InlineData(200000, "il y a 2 j")]
    public void Ages(int seconds, string expected) => Assert.Equal(expected, TrayPresentation.Age(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Icons_render_at_every_scale_without_error()
    {
        foreach (var size in new[] { 16, 20, 24, 30, 32, 40, 48, 64 })
        {
            foreach (var style in new[] { TrayIconStyle.Battery, TrayIconStyle.Percentage })
            {
                foreach (var percent in new int?[] { null, 1, 5, 50, 99, 100 })
                {
                    var c = TrayIconRenderer.Render(new TrayIconSpec(size, style, percent, BatteryBand.Normal, percent is > 50, false, size % 2 == 0));
                    var pixels = c.ToBgra();
                    Assert.Equal(size * size * 4, pixels.Length);
                    Assert.Contains(pixels, b => b != 0); // something visible was drawn
                }
            }
        }
    }

    [Fact]
    public void Ico_file_is_well_formed()
    {
        var ico = AppIconRenderer.BuildIco();
        Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        Assert.Equal(AppIconRenderer.IcoSizes.Length, BitConverter.ToUInt16(ico, 4));
        var firstOffset = BitConverter.ToInt32(ico, 6 + 12);
        Assert.Equal(0x89, ico[firstOffset]); // PNG signature
        Assert.Equal((byte)'P', ico[firstOffset + 1]);
    }
}
