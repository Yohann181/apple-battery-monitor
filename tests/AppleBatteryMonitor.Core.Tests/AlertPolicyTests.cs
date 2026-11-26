using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Tests;

public class AlertPolicyTests
{
    private static readonly NotificationSettings Defaults = new();
    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 22, 0, 0, TimeSpan.Zero);

    /// <summary>Feeds a sequence of on-battery readings, one minute apart, and returns the levels notified.</summary>
    private static List<(int Percent, AlertLevel Level)> Run(IEnumerable<int> levels, NotificationSettings? settings = null, AlertMemory? memory = null)
    {
        var notified = new List<(int, AlertLevel)>();
        var mem = memory ?? AlertMemory.Empty;
        var now = T0;
        foreach (var level in levels)
        {
            (mem, var decision) = AlertPolicy.Evaluate(mem, level, PowerState.OnBattery, settings ?? Defaults, now);
            if (decision is not null)
            {
                notified.Add((level, decision.Level));
            }

            now += TimeSpan.FromMinutes(1);
        }

        return notified;
    }

    [Fact]
    public void Slow_discharge_notifies_each_threshold_once()
    {
        var notified = Run(Enumerable.Range(1, 30).Reverse()); // 30 → 1
        Assert.Equal([(20, AlertLevel.Warning), (10, AlertLevel.Important), (5, AlertLevel.Critical)], notified);
    }

    [Fact]
    public void Staying_below_a_threshold_never_repeats()
    {
        var notified = Run([19, 19, 18, 19, 18, 17, 19, 18]);
        Assert.Single(notified);
    }

    [Fact]
    public void Jitter_around_threshold_does_not_renotify()
    {
        // 20 → 21 → 20 → 22 → 20 : re-arming needs 23 (threshold + 3).
        var notified = Run([21, 20, 21, 20, 22, 20, 21]);
        Assert.Single(notified);
    }

    [Fact]
    public void Recovery_above_hysteresis_rearms_but_cooldown_protects()
    {
        // Back to 23 re-arms the warning; dropping again within the hour is the same episode noise.
        var notified = Run([20, 23, 20]);
        Assert.Single(notified);
    }

    [Fact]
    public void Recovery_then_new_discharge_after_cooldown_notifies_again()
    {
        var mem = AlertMemory.Empty;
        (mem, var first) = AlertPolicy.Evaluate(mem, 20, PowerState.OnBattery, Defaults, T0);
        (mem, _) = AlertPolicy.Evaluate(mem, 80, PowerState.OnBattery, Defaults, T0.AddHours(1));
        (_, var second) = AlertPolicy.Evaluate(mem, 20, PowerState.OnBattery, Defaults, T0.AddHours(30));
        Assert.NotNull(first);
        Assert.NotNull(second);
    }

    [Fact]
    public void Big_drop_notifies_only_most_severe_level()
    {
        // Device off overnight: 25 % yesterday, 8 % this morning.
        var notified = Run([25, 8, 7, 6]);
        Assert.Equal([(8, AlertLevel.Important)], notified);
    }

    [Fact]
    public void Milder_level_never_follows_a_severe_one()
    {
        var notified = Run([4, 9, 15, 19]);
        Assert.Equal([(4, AlertLevel.Critical)], notified);
    }

    [Fact]
    public void Charging_resets_and_suppresses()
    {
        var mem = AlertMemory.Empty;
        (mem, _) = AlertPolicy.Evaluate(mem, 15, PowerState.OnBattery, Defaults, T0);
        Assert.Equal(AlertLevel.Warning, mem.HighestFired);

        (mem, var whileCharging) = AlertPolicy.Evaluate(mem, 4, PowerState.Charging, Defaults, T0.AddMinutes(1));
        Assert.Null(whileCharging);
        Assert.Null(mem.HighestFired);

        // Unplugged two hours later at a low level: notified again (cooldown expired).
        (_, var after) = AlertPolicy.Evaluate(mem, 18, PowerState.OnBattery, Defaults, T0.AddHours(2));
        Assert.Equal(AlertLevel.Warning, after?.Level);
    }

    [Fact]
    public void Loose_cable_does_not_spam()
    {
        var mem = AlertMemory.Empty;
        var shown = 0;
        var now = T0;
        foreach (var power in new[] { PowerState.OnBattery, PowerState.Charging, PowerState.OnBattery, PowerState.Charging, PowerState.OnBattery })
        {
            (mem, var d) = AlertPolicy.Evaluate(mem, 18, power, Defaults, now);
            shown += d is null ? 0 : 1;
            now = now.AddMinutes(2);
        }

        Assert.Equal(1, shown);
    }

    [Fact]
    public void Disabled_master_switch_shows_nothing_and_keeps_memory()
    {
        var settings = Defaults with { Enabled = false };
        var (mem, d) = AlertPolicy.Evaluate(AlertMemory.Empty, 3, PowerState.OnBattery, settings, T0);
        Assert.Null(d);
        Assert.Same(AlertMemory.Empty, mem);
    }

    [Fact]
    public void Disabled_level_is_skipped()
    {
        var settings = Defaults with { Important = new ThresholdSetting(false, 10) };
        var notified = Run(Enumerable.Range(1, 25).Reverse(), settings);
        Assert.Equal([(20, AlertLevel.Warning), (5, AlertLevel.Critical)], notified);
    }

    [Fact]
    public void Custom_thresholds_are_honoured()
    {
        var settings = new NotificationSettings
        {
            Warning = new ThresholdSetting(true, 30),
            Important = new ThresholdSetting(true, 15),
            Critical = new ThresholdSetting(true, 8),
        };
        var notified = Run(Enumerable.Range(1, 40).Reverse(), settings);
        Assert.Equal([(30, AlertLevel.Warning), (15, AlertLevel.Important), (8, AlertLevel.Critical)], notified);
    }

    [Fact]
    public void Exactly_at_threshold_notifies()
    {
        Assert.Equal([(20, AlertLevel.Warning)], Run([20]));
    }

    [Fact]
    public void Memory_survives_restart()
    {
        // Warning shown before the restart; after the restart the battery is still at 17 %.
        var restored = new AlertMemory { HighestFired = AlertLevel.Warning, LastNotifiedLevel = AlertLevel.Warning, LastNotifiedAt = T0.AddHours(-5) };
        Assert.Empty(Run([17, 16], memory: restored));
    }

    [Fact]
    public void Clock_going_backwards_does_not_block_notifications_forever()
    {
        var mem = new AlertMemory { LastNotifiedLevel = AlertLevel.Warning, LastNotifiedAt = T0.AddDays(3) };
        var (_, d) = AlertPolicy.Evaluate(mem, 19, PowerState.OnBattery, Defaults, T0);
        Assert.NotNull(d);
    }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_match_specification()
    {
        var s = new AppSettings().Normalize();
        Assert.Equal(20, s.Notifications.Warning.Percent);
        Assert.Equal(10, s.Notifications.Important.Percent);
        Assert.Equal(5, s.Notifications.Critical.Percent);
        Assert.Equal(60, s.PollIntervalSeconds);
        Assert.False(s.ShowExperimentalDevices);
    }

    [Fact]
    public void Normalize_forces_strictly_decreasing_thresholds()
    {
        var s = new AppSettings
        {
            Notifications = new NotificationSettings
            {
                Warning = new ThresholdSetting(true, 10),
                Important = new ThresholdSetting(true, 10),
                Critical = new ThresholdSetting(true, 30),
            },
        }.Normalize();

        Assert.Equal(10, s.Notifications.Warning.Percent);
        Assert.Equal(9, s.Notifications.Important.Percent);
        Assert.Equal(8, s.Notifications.Critical.Percent);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(-5, 3)]
    [InlineData(99, 50)]
    public void Normalize_clamps_warning(int input, int expected)
    {
        var s = new AppSettings { Notifications = new NotificationSettings { Warning = new ThresholdSetting(true, input) } }.Normalize();
        Assert.Equal(expected, s.Notifications.Warning.Percent);
        Assert.True(s.Notifications.Important.Percent < s.Notifications.Warning.Percent);
        Assert.True(s.Notifications.Critical.Percent < s.Notifications.Important.Percent);
        Assert.True(s.Notifications.Critical.Percent >= 1);
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(45, 30)]
    [InlineData(61, 60)]
    [InlineData(100, 120)]
    [InlineData(10_000, 300)]
    public void Normalize_snaps_interval(int input, int expected) =>
        Assert.Equal(expected, new AppSettings { PollIntervalSeconds = input }.Normalize().PollIntervalSeconds);

    [Fact]
    public void Normalize_repairs_nulls_from_hand_edited_files()
    {
        var s = new AppSettings { Notifications = null!, PrimaryDeviceId = "  " }.Normalize();
        Assert.NotNull(s.Notifications);
        Assert.Null(s.PrimaryDeviceId);
    }

    [Fact]
    public void Bands_follow_thresholds()
    {
        Assert.Equal(BatteryBand.Normal, BatteryBands.Classify(21, 20, 10));
        Assert.Equal(BatteryBand.Low, BatteryBands.Classify(20, 20, 10));
        Assert.Equal(BatteryBand.Low, BatteryBands.Classify(11, 20, 10));
        Assert.Equal(BatteryBand.Critical, BatteryBands.Classify(10, 20, 10));
        Assert.Equal(BatteryBand.Critical, BatteryBands.Classify(1, 20, 10));
    }
}
