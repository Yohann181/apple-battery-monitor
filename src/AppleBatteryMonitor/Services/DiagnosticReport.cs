using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Services;

/// <summary>
/// A plain-text report of everything needed to understand a battery reading problem on a machine
/// the developer cannot access: Windows version, HID collections (usage pages, report ids,
/// lengths), driver filters, the raw bytes of the last reads and the end of the log.
/// Bluetooth addresses are masked.
/// </summary>
internal static class DiagnosticReport
{
    public static string Build(
        MonitorSnapshot snapshot,
        IReadOnlyList<DeviceDiagnostics> devices,
        AppSettings settings,
        AutostartStatus autostart,
        string? notificationsBlocked)
    {
        var sb = new StringBuilder();
        void Line(string text = "") => sb.AppendLine(text);
        string Time(DateTimeOffset? t) => t is { } v ? v.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "—";

        Line($"{AppInfo.Name} — rapport de diagnostic");
        Line($"Généré le {DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        Line();
        Line("== Système");
        Line($"Application     : {AppInfo.Version} ({(AppInfo.IsRunningInstalled ? "installée" : "portable")})");
        Line($"Windows         : {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})");
        Line($".NET            : {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})");
        Line($"Radio Bluetooth : {snapshot.Radio}");
        Line($"Observateur BT  : {(snapshot.LinkWatcherAvailable ? "actif" : "indisponible")}");
        Line($"Notifications   : {notificationsBlocked ?? "autorisées"}");
        Line($"Démarrage auto. : {(autostart.Enabled ? "oui" : "non")}{(autostart.BlockedByTaskManager ? " (bloqué dans le Gestionnaire des tâches)" : "")}");
        Line($"Mesure toutes   : {settings.PollIntervalSeconds} s");
        Line($"Seuils          : {Threshold(settings.Notifications.Warning)} / {Threshold(settings.Notifications.Important)} / {Threshold(settings.Notifications.Critical)}{(settings.Notifications.Enabled ? "" : " (alertes désactivées)")}");
        Line($"Expérimental    : {(settings.ShowExperimentalDevices ? "oui" : "non")}");
        Line();

        Line($"== Appareils suivis ({snapshot.Devices.Count})");
        foreach (var d in snapshot.Devices)
        {
            Line($"- {d.ModelName} [{d.Id}] « {d.DisplayName} »");
            Line($"    PID 0x{d.ProductId:X4}, {d.Support}, {d.Transport}, adresse {d.AddressMasked ?? "—"}");
            Line($"    Connexion : {d.Connection}{(d.ConnectionInferred ? " (déduite)" : "")} depuis {Time(d.ConnectionChangedAt)}");
            Line($"    Niveau    : {(d.Reading is { } r ? $"{r.Percent} % {r.Power} via {r.Source} à {Time(r.Timestamp)}" : "aucun")} → {d.Freshness}, {d.Band}");
            Line($"    Problème  : {d.Issue}, échecs consécutifs {d.ConsecutiveFailures}, dernier essai {Time(d.LastAttemptAt)}, prochain {Time(d.NextPollAt)}");
        }

        Line();
        Line("== Détails techniques");
        foreach (var d in devices)
        {
            Line($"- {d.Model} [{d.Id}] PID 0x{d.ProductId:X4} {d.Transport}");
            Line($"    Nœud PnP      : {Redaction.MaskAddresses(d.PnpInstanceId ?? "—")} (présent : {d.PnpPresent})");
            Line($"    Filtres       : {(d.Filters.Count == 0 ? "aucun" : string.Join(", ", d.Filters))}");
            Line($"    Valeur pilote : {(d.DriverBatteryPercent is { } p ? p + " %" : "aucune")}");
            Line($"    Observateur   : {(d.WatcherConnected is { } c ? (c ? "connecté" : "déconnecté") : "inconnu")}");
            Line($"    Collections HID ({d.Interfaces.Count}) :");
            foreach (var i in d.Interfaces)
            {
                var preferred = string.Equals(i.Path, d.PreferredPath, StringComparison.OrdinalIgnoreCase) ? "  ← utilisée" : "";
                Line($"      UP=0x{i.UsagePage:X4} U=0x{i.Usage:X4} in={i.InputReportLength} feat={i.FeatureReportLength} ids=[{string.Join(",", i.InputReportIds.Select(x => "0x" + x.ToString("X2", CultureInfo.InvariantCulture)))}] VID=0x{i.VendorId:X4} {i.Transport}{preferred}");
                Line($"        {Redaction.MaskAddresses(i.Path)}");
            }

            if (d.LastResult is { } result)
            {
                Line($"    Dernière lecture : {result.Failure}{(result.Report is { } rep ? $" ({rep.Status}, {rep.Percent} %, état 0x{rep.StatusFlags:X2})" : "")}");
                foreach (var a in result.Attempts)
                {
                    Line($"      UP=0x{a.UsagePage:X4}/U=0x{a.Usage:X4} len={a.ReportLength} → {a.Status} (Win32 {a.Win32Error}){(a.Bytes is null ? "" : " [" + a.Bytes + "]")}{(a.Decode is { } dec ? " " + dec : "")}");
                }
            }
        }

        Line();
        Line("== Fin du journal");
        foreach (var line in TailLog(200))
        {
            Line(line);
        }

        return Redaction.MaskAddresses(sb.ToString());
    }

    private static string Threshold(ThresholdSetting t) => t.Enabled ? $"{t.Percent} %" : $"({t.Percent} % désactivé)";

    private static IEnumerable<string> TailLog(int lines)
    {
        try
        {
            if (!File.Exists(AppInfo.LogFile))
            {
                return ["(journal vide)"];
            }

            using var stream = new FileStream(AppInfo.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var all = new Queue<string>(lines);
            while (reader.ReadLine() is { } line)
            {
                if (all.Count == lines)
                {
                    all.Dequeue();
                }

                all.Enqueue(line);
            }

            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [$"(journal illisible : {ex.Message})"];
        }
    }
}
