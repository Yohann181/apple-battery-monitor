using System.Globalization;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Platform;

namespace AppleBatteryMonitor.Core.Presentation;

/// <summary>What the tray icon draws for the primary device.</summary>
public readonly record struct TrayIconState(int? Percent, BatteryBand Band, bool Charging, bool Muted);

/// <summary>
/// Turns a snapshot into the tray icon and its tooltip. Pure functions, unit-tested: this is where
/// "never show an old value as if it were current" is enforced for the most visible surface.
/// </summary>
public static class TrayPresentation
{
    /// <summary>Windows truncates notification-area tooltips at 127 characters.</summary>
    public const int MaxTooltipLength = 127;

    public static TrayIconState IconState(DeviceSnapshot? device)
    {
        if (device?.Reading is not { } reading)
        {
            return new TrayIconState(null, BatteryBand.Normal, false, true);
        }

        return device.Freshness switch
        {
            Freshness.Live => new TrayIconState(reading.Percent, device.Band, reading.IsOnExternalPower, false),

            // Connected but no recent measurement: faded level (the tooltip gives its age).
            Freshness.Stale => new TrayIconState(reading.Percent, device.Band, false, true),

            // Disconnected / previous session: no level at all on the icon.
            _ => new TrayIconState(null, BatteryBand.Normal, false, true),
        };
    }

    /// <summary>
    /// Tooltip text. Times are absolute ("mesuré à 22:14"): the tooltip is only refreshed when the
    /// monitor publishes, and a relative age ("il y a 10 s") would silently go stale in between.
    /// </summary>
    public static string Tooltip(MonitorSnapshot snapshot, DateTimeOffset now) => Tooltip(snapshot, now, TimeZoneInfo.Local);

    public static string Tooltip(MonitorSnapshot snapshot, DateTimeOffset now, TimeZoneInfo zone)
    {
        var device = snapshot.Primary;
        if (device is null)
        {
            var reason = snapshot.Radio switch
            {
                RadioState.Off => "Bluetooth désactivé",
                RadioState.Missing => "Aucun adaptateur Bluetooth",
                _ => "Aucun Magic Trackpad détecté",
            };
            return Fit("Apple Battery Monitor", reason);
        }

        var name = device.DisplayName;
        var reading = device.Reading;

        if (device.Issue == DeviceIssue.BluetoothOff)
        {
            return Fit(name, "Bluetooth désactivé");
        }

        switch (device.Freshness)
        {
            case Freshness.Live:
            {
                var power = reading!.Power switch
                {
                    PowerState.Charging => " · en charge",
                    PowerState.Charged => " · chargé",
                    _ => string.Empty,
                };
                return Fit(name, $"{reading.Percent} %{power} — mesuré {When(reading.Timestamp, now, zone)}");
            }

            case Freshness.Stale:
                return Fit(name, $"{reading!.Percent} % {When(reading.Timestamp, now, zone)} — pas de mesure récente");

            case Freshness.LastKnown when device.Connection == ConnectionState.Disconnected:
                return Fit(name, $"Déconnecté — dernière valeur {reading!.Percent} % ({When(reading.Timestamp, now, zone)})");

            case Freshness.LastKnown:
                return Fit(name, "Mesure en cours…");

            default:
                if (device.Connection == ConnectionState.Disconnected)
                {
                    return Fit(name, "Déconnecté");
                }

                return Fit(name, device.Issue switch
                {
                    DeviceIssue.BatteryReportUnavailable => "Batterie non accessible (pilote tiers ?)",
                    DeviceIssue.UsbNotReadable => "Branché en USB — niveau non lisible",
                    DeviceIssue.ReadFailing => "Lecture impossible pour le moment",
                    DeviceIssue.NotResponding => "Ne répond pas (en veille ?)",
                    _ => "Lecture du niveau en cours…",
                });
        }
    }

    /// <summary>"à 22:14", "hier à 22:14", "le 24/11 à 22:14" (local time).</summary>
    public static string When(DateTimeOffset timestamp, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(timestamp, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today)
        {
            return "à " + time;
        }

        if (local.Date == today.AddDays(-1))
        {
            return "hier à " + time;
        }

        return "le " + local.ToString("dd/MM", CultureInfo.InvariantCulture) + " à " + time;
    }

    /// <summary>"à l'instant", "il y a 3 min", "il y a 2 h", "il y a 4 j".</summary>
    public static string Age(TimeSpan age) => age < TimeSpan.FromSeconds(10) ? "à l'instant" : "il y a " + Duration(age);

    public static string Duration(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        if (age < TimeSpan.FromMinutes(1))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalSeconds} s");
        }

        if (age < TimeSpan.FromHours(1))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes} min");
        }

        if (age < TimeSpan.FromDays(1))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours} h");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalDays} j");
    }

    /// <summary>Two lines, the name shortened if needed so the whole text fits Windows' limit.</summary>
    private static string Fit(string title, string detail)
    {
        if (detail.Length > MaxTooltipLength - 4)
        {
            detail = detail[..(MaxTooltipLength - 5)] + "…";
        }

        var room = MaxTooltipLength - detail.Length - 1;
        if (title.Length > room)
        {
            title = title[..Math.Max(1, room - 1)] + "…";
        }

        return title + "\n" + detail;
    }
}
