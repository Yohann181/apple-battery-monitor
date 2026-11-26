namespace AppleBatteryMonitor.Core.Battery;

/// <summary>What the peripheral says about its power supply.</summary>
public enum PowerState
{
    /// <summary>The source did not say (e.g. a value published by a third-party driver).</summary>
    Unknown,

    /// <summary>Running on its internal battery.</summary>
    OnBattery,

    /// <summary>External power connected and the battery is not full.</summary>
    Charging,

    /// <summary>External power connected and the battery is full.</summary>
    Charged,
}

/// <summary>Outcome of decoding one HID input report.</summary>
public enum ReportDecodeStatus
{
    Ok,

    /// <summary>Fewer than three bytes, or not report 0x90.</summary>
    Malformed,

    /// <summary>
    /// A well-formed report whose level byte is 0. Published measurements show this comes from a
    /// report the firmware has not filled yet or from a phantom interface — a connected device at
    /// 0 % would be switched off. Never shown as a level.
    /// </summary>
    EmptyLevel,

    /// <summary>Level byte above 100.</summary>
    OutOfRange,
}

/// <summary>A decoded battery report.</summary>
public readonly record struct DecodedBatteryReport(ReportDecodeStatus Status, int Percent, byte StatusFlags, PowerState Power)
{
    public bool IsValid => Status == ReportDecodeStatus.Ok;
}

/// <summary>
/// Decoder for Apple's battery input report: <c>[0x90][status flags][level 0–100]</c>.
/// </summary>
/// <remarks>
/// <para>The layout is documented by the Linux <c>hid-magicmouse</c> patches of 2026 and by the
/// published code of the MagicTrackpad2ForWindows driver, and has been measured on Windows 11
/// (e.g. <c>90 04 64</c> = 100 %).</para>
/// <para>Status flags: the only bit all sources agree on is <c>0x02</c>, "external power
/// connected". Bits <c>0x01</c> and <c>0x04</c> are interpreted differently by different authors
/// and a real trackpad at 74 % off the charger reported <c>0x04</c>, so they are deliberately
/// ignored. Charging is therefore reported only from <c>0x02</c>; "charged" means
/// <c>0x02</c> + 100 %.</para>
/// </remarks>
public static class AppleBatteryReport
{
    /// <summary>HID report id of the battery report.</summary>
    public const byte ReportId = 0x90;

    /// <summary>Minimum number of bytes the report carries (id, flags, level).</summary>
    public const int MinimumLength = 3;

    /// <summary>Flag bit meaning external power is connected.</summary>
    public const byte ExternalPowerFlag = 0x02;

    /// <summary>Decodes a report buffer as returned by <c>HidD_GetInputReport</c>.</summary>
    public static DecodedBatteryReport Decode(ReadOnlySpan<byte> report)
    {
        if (report.Length < MinimumLength || report[0] != ReportId)
        {
            return new DecodedBatteryReport(ReportDecodeStatus.Malformed, 0, 0, PowerState.Unknown);
        }

        var flags = report[1];
        int level = report[2];

        if (level == 0)
        {
            return new DecodedBatteryReport(ReportDecodeStatus.EmptyLevel, 0, flags, PowerState.Unknown);
        }

        if (level > 100)
        {
            return new DecodedBatteryReport(ReportDecodeStatus.OutOfRange, 0, flags, PowerState.Unknown);
        }

        return new DecodedBatteryReport(ReportDecodeStatus.Ok, level, flags, PowerFromFlags(flags, level));
    }

    /// <summary>Maps the status byte to a power state (see class remarks).</summary>
    public static PowerState PowerFromFlags(byte flags, int percent)
    {
        if ((flags & ExternalPowerFlag) == 0)
        {
            return PowerState.OnBattery;
        }

        return percent >= 100 ? PowerState.Charged : PowerState.Charging;
    }

    /// <summary>Hex dump of the first bytes, for logs and diagnostics.</summary>
    public static string Hex(ReadOnlySpan<byte> bytes, int max = 8)
    {
        var n = Math.Min(bytes.Length, max);
        var sb = new System.Text.StringBuilder(n * 3);
        for (var i = 0; i < n; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(bytes[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
