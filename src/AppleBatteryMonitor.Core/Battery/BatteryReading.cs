namespace AppleBatteryMonitor.Core.Battery;

/// <summary>Where a battery level came from.</summary>
public enum BatterySource
{
    /// <summary>Asked the peripheral directly (HID report 0x90). The reference source.</summary>
    HidReport,

    /// <summary>
    /// Read from the device property a third-party driver publishes (e.g. MagicTrackpad2ForWindows).
    /// The driver refreshes it about once a minute, but Windows does not timestamp it.
    /// </summary>
    DriverProperty,
}

/// <summary>One successful battery measurement.</summary>
/// <param name="Percent">1–100.</param>
/// <param name="Power">Power state reported alongside, if any.</param>
/// <param name="Source">See <see cref="BatterySource"/>.</param>
/// <param name="Timestamp">When the measurement was obtained (UTC).</param>
public sealed record BatteryReading(int Percent, PowerState Power, BatterySource Source, DateTimeOffset Timestamp)
{
    public bool IsOnExternalPower => Power is PowerState.Charging or PowerState.Charged;
}

/// <summary>Visual severity of a level, derived from the user's notification thresholds.</summary>
public enum BatteryBand
{
    Normal,

    /// <summary>At or below the "warning" threshold (20 % by default).</summary>
    Low,

    /// <summary>At or below the "important" threshold (10 % by default).</summary>
    Critical,
}

public static class BatteryBands
{
    /// <summary>
    /// Classifies a level. <paramref name="lowThreshold"/> and <paramref name="criticalThreshold"/>
    /// are the warning and important notification thresholds, so the icon turns amber and red
    /// exactly when the matching notifications fire.
    /// </summary>
    public static BatteryBand Classify(int percent, int lowThreshold, int criticalThreshold)
    {
        if (percent <= criticalThreshold)
        {
            return BatteryBand.Critical;
        }

        return percent <= lowThreshold ? BatteryBand.Low : BatteryBand.Normal;
    }
}
