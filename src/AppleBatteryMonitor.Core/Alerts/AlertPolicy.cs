using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Alerts;

/// <summary>Notification severity, in increasing order.</summary>
public enum AlertLevel
{
    /// <summary>20 % by default.</summary>
    Warning = 1,

    /// <summary>10 % by default.</summary>
    Important = 2,

    /// <summary>5 % by default.</summary>
    Critical = 3,
}

/// <summary>
/// What the policy remembers about one device between readings (and between application runs,
/// so a restart never repeats a warning already shown).
/// </summary>
public sealed record AlertMemory
{
    /// <summary>
    /// Most severe level already fired in the current discharge episode. Every less severe level
    /// counts as fired too: after the 10 % notification the 20 % one must not follow.
    /// </summary>
    public AlertLevel? HighestFired { get; init; }

    public AlertLevel? LastNotifiedLevel { get; init; }

    public DateTimeOffset? LastNotifiedAt { get; init; }

    public static AlertMemory Empty { get; } = new();
}

/// <summary>A notification to show.</summary>
public sealed record AlertDecision(AlertLevel Level, int Percent, int Threshold);

/// <summary>
/// Decides when to notify. Rules, in order:
/// <list type="number">
/// <item>Only fresh readings taken while the device is connected are evaluated (the caller
/// guarantees it); unknown, stale or failed readings never trigger anything.</item>
/// <item>External power resets the episode: nothing is shown while charging.</item>
/// <item>A level that is already fired is re-armed only once the battery is back
/// <see cref="Hysteresis"/> points above its threshold, so a level jittering around 20 % does
/// not notify twice.</item>
/// <item>If several thresholds are crossed at once (e.g. 25 % → 8 % after a night off), only the
/// most severe one is shown, and the milder ones are marked as fired.</item>
/// <item>The same level is never shown twice within <see cref="Cooldown"/> (protects against a
/// loose cable re-arming and re-firing the same warning).</item>
/// </list>
/// </summary>
public static class AlertPolicy
{
    /// <summary>Points above a threshold needed to re-arm it.</summary>
    public const int Hysteresis = 3;

    /// <summary>Minimum time between two notifications of the same level.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(60);

    /// <summary>Evaluates one fresh reading.</summary>
    /// <returns>The updated memory and, when one is due, the notification to show.</returns>
    public static (AlertMemory Memory, AlertDecision? Decision) Evaluate(
        AlertMemory memory,
        int percent,
        PowerState power,
        NotificationSettings settings,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return (memory, null);
        }

        if (power is PowerState.Charging or PowerState.Charged)
        {
            return (memory with { HighestFired = null }, null);
        }

        // 1) Re-arm the levels the battery has recovered from.
        var highest = Rearm(memory.HighestFired, percent, settings);

        // 2) Find the most severe newly crossed level.
        AlertLevel? candidate = null;
        for (var level = AlertLevel.Critical; level >= AlertLevel.Warning; level--)
        {
            var threshold = ThresholdOf(level, settings);
            if (!threshold.Enabled || percent > threshold.Percent)
            {
                continue;
            }

            if (highest is null || level > highest)
            {
                candidate = level;
            }

            break; // the most severe crossed level decides; milder ones are implied
        }

        if (candidate is null)
        {
            return (memory with { HighestFired = highest }, null);
        }

        var updated = memory with { HighestFired = candidate };

        var inCooldown = memory.LastNotifiedLevel == candidate
            && memory.LastNotifiedAt is { } last
            && now - last < Cooldown
            && now >= last;
        if (inCooldown)
        {
            return (updated, null);
        }

        updated = updated with { LastNotifiedLevel = candidate, LastNotifiedAt = now };
        return (updated, new AlertDecision(candidate.Value, percent, ThresholdOf(candidate.Value, settings).Percent));
    }

    /// <summary>Threshold configured for a level.</summary>
    public static ThresholdSetting ThresholdOf(AlertLevel level, NotificationSettings settings) => level switch
    {
        AlertLevel.Warning => settings.Warning,
        AlertLevel.Important => settings.Important,
        AlertLevel.Critical => settings.Critical,
        _ => throw new ArgumentOutOfRangeException(nameof(level)),
    };

    private static AlertLevel? Rearm(AlertLevel? highest, int percent, NotificationSettings settings)
    {
        // Fired levels form a prefix Warning..highest. A level stays fired while the battery is
        // below threshold + hysteresis; thresholds decrease with severity, so the levels that stay
        // fired are again a prefix and we only need to walk down from the most severe.
        for (var level = highest; level is not null && level >= AlertLevel.Warning; level = level == AlertLevel.Warning ? null : level - 1)
        {
            if (percent < ThresholdOf(level.Value, settings).Percent + Hysteresis)
            {
                return level;
            }
        }

        return null;
    }
}
