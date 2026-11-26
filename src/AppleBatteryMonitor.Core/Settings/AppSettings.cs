namespace AppleBatteryMonitor.Core.Settings;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public enum TrayIconStyle
{
    /// <summary>A battery glyph whose fill follows the level.</summary>
    Battery,

    /// <summary>The percentage written as digits.</summary>
    Percentage,
}

/// <summary>One notification threshold.</summary>
public sealed record ThresholdSetting(bool Enabled, int Percent);

/// <summary>Low-battery notification settings. Defaults follow the specification: 20 / 10 / 5 %.</summary>
public sealed record NotificationSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>"Batterie faible".</summary>
    public ThresholdSetting Warning { get; init; } = new(true, 20);

    /// <summary>"Batterie très faible".</summary>
    public ThresholdSetting Important { get; init; } = new(true, 10);

    /// <summary>"Batterie critique".</summary>
    public ThresholdSetting Critical { get; init; } = new(true, 5);
}

/// <summary>User preferences, persisted as JSON.</summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>Refresh intervals offered in the interface, in seconds.</summary>
    public static readonly IReadOnlyList<int> AllowedPollIntervals = [30, 60, 120, 300];

    public const int WarningMin = 3;
    public const int WarningMax = 50;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public NotificationSettings Notifications { get; init; } = new();

    public ThemePreference Theme { get; init; } = ThemePreference.System;

    public TrayIconStyle TrayIcon { get; init; } = TrayIconStyle.Battery;

    /// <summary>How often a connected peripheral is asked for its level.</summary>
    public int PollIntervalSeconds { get; init; } = 60;

    /// <summary>Also monitor Apple mice and keyboards (never confirmed on Windows).</summary>
    public bool ShowExperimentalDevices { get; init; }

    /// <summary>The peripheral the tray icon represents; null = first connected trackpad.</summary>
    public string? PrimaryDeviceId { get; init; }

    /// <summary>
    /// Returns a copy where every value is in range and the thresholds are strictly decreasing
    /// (warning &gt; important &gt; critical ≥ 1). Settings files edited by hand or written by a
    /// future version therefore can never put the application in an inconsistent state.
    /// </summary>
    public AppSettings Normalize()
    {
        var n = Notifications ?? new NotificationSettings();
        var warning = Math.Clamp((n.Warning ?? new(true, 20)).Percent, WarningMin, WarningMax);
        var important = Math.Clamp((n.Important ?? new(true, 10)).Percent, 2, warning - 1);
        var critical = Math.Clamp((n.Critical ?? new(true, 5)).Percent, 1, important - 1);

        return this with
        {
            SchemaVersion = CurrentSchemaVersion,
            Notifications = n with
            {
                Warning = new ThresholdSetting(n.Warning?.Enabled ?? true, warning),
                Important = new ThresholdSetting(n.Important?.Enabled ?? true, important),
                Critical = new ThresholdSetting(n.Critical?.Enabled ?? true, critical),
            },
            Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.System,
            TrayIcon = Enum.IsDefined(TrayIcon) ? TrayIcon : TrayIconStyle.Battery,
            PollIntervalSeconds = NearestAllowedInterval(PollIntervalSeconds),
            PrimaryDeviceId = string.IsNullOrWhiteSpace(PrimaryDeviceId) ? null : PrimaryDeviceId,
        };
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public TimeSpan PollInterval => TimeSpan.FromSeconds(NearestAllowedInterval(PollIntervalSeconds));

    private static int NearestAllowedInterval(int seconds)
    {
        var best = AllowedPollIntervals[0];
        foreach (var candidate in AllowedPollIntervals)
        {
            if (Math.Abs(candidate - seconds) < Math.Abs(best - seconds))
            {
                best = candidate;
            }
        }

        return best;
    }
}
