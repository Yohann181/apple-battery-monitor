using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Tests;

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "abm-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var store = Stores.Settings(_dir, NullLog.Instance);
        Assert.Equal(new AppSettings().PollIntervalSeconds, store.Load(() => new AppSettings()).PollIntervalSeconds);
    }

    [Fact]
    public void Settings_round_trip()
    {
        var store = Stores.Settings(_dir, NullLog.Instance);
        var settings = new AppSettings
        {
            Theme = ThemePreference.Dark,
            TrayIcon = TrayIconStyle.Percentage,
            PollIntervalSeconds = 120,
            ShowExperimentalDevices = true,
            Notifications = new NotificationSettings { Warning = new ThresholdSetting(false, 25) },
        };
        Assert.True(store.Save(settings));

        var loaded = store.Load(() => new AppSettings());
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(TrayIconStyle.Percentage, loaded.TrayIcon);
        Assert.Equal(120, loaded.PollIntervalSeconds);
        Assert.True(loaded.ShowExperimentalDevices);
        Assert.False(loaded.Notifications.Warning.Enabled);
        Assert.Equal(25, loaded.Notifications.Warning.Percent);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void File_is_human_readable_with_enum_names()
    {
        var store = Stores.Settings(_dir, NullLog.Instance);
        store.Save(new AppSettings { Theme = ThemePreference.Light });
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains("\"theme\": \"Light\"", json);
    }

    [Fact]
    public void Corrupt_file_is_set_aside()
    {
        Directory.CreateDirectory(_dir);
        var store = Stores.Settings(_dir, NullLog.Instance);
        File.WriteAllText(store.FilePath, "{ this is not json");

        var loaded = store.Load(() => new AppSettings());

        Assert.Equal(60, loaded.PollIntervalSeconds);
        Assert.False(File.Exists(store.FilePath));
        Assert.Single(Directory.GetFiles(_dir, "settings.json.corrompu-*"));
    }

    [Fact]
    public void State_round_trip()
    {
        var store = Stores.State(_dir, NullLog.Instance);
        var at = new DateTimeOffset(2026, 11, 26, 21, 0, 0, TimeSpan.FromHours(1));
        store.Save(new AppState
        {
            Devices =
            [
                new PersistedDevice
                {
                    Id = "bt-d0c050aabbcc",
                    ProductId = 0x0324,
                    DisplayName = "Trackpad",
                    LastReading = new PersistedReading(42, PowerState.Charging, BatterySource.HidReport, at),
                    Alerts = new AlertMemory { HighestFired = AlertLevel.Important, LastNotifiedLevel = AlertLevel.Important, LastNotifiedAt = at },
                    LastSeen = at,
                },
            ],
        });

        var d = Assert.Single(store.Load(() => new AppState()).Devices);
        Assert.Equal(42, d.LastReading!.Percent);
        Assert.Equal(PowerState.Charging, d.LastReading.Power);
        Assert.Equal(at, d.LastReading.Timestamp);
        Assert.Equal(AlertLevel.Important, d.Alerts.HighestFired);
    }

    [Fact]
    public void Log_masks_addresses_and_rotates()
    {
        var path = Path.Combine(_dir, "logs", "app.log");
        using (var log = new FileLog(path, maxBytes: 2_000))
        {
            for (var i = 0; i < 100; i++)
            {
                log.Info($"device D0:C0:50:AA:BB:CC line {i}");
            }
        }

        Assert.True(File.Exists(path + ".1"));
        var text = File.ReadAllText(path) + File.ReadAllText(path + ".1");
        Assert.DoesNotContain("D0:C0:50:AA", text);
        Assert.Contains("xx:xx:xx:xx:BB:CC", text);
    }
}
