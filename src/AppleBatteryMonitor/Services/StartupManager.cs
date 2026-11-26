using AppleBatteryMonitor.Core.Diagnostics;
using Microsoft.Win32;

namespace AppleBatteryMonitor.Services;

/// <summary>Start-with-Windows status, as shown in the interface.</summary>
/// <param name="Enabled">The application will start at sign-in.</param>
/// <param name="BlockedByTaskManager">Registered, but the user disabled it in Task Manager › Startup apps.</param>
/// <param name="Available">False when running as a portable copy outside the install folder.</param>
internal sealed record AutostartStatus(bool Enabled, bool BlockedByTaskManager, bool Available);

/// <summary>
/// Start with Windows through the per-user <c>Run</c> key — the standard mechanism, visible and
/// controllable in Task Manager. No administrator rights, no scheduled task.
/// </summary>
internal sealed class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>Command-line flag that tells the application it was started at sign-in.</summary>
    public const string BackgroundFlag = "--background";

    private readonly ILog _log;

    public StartupManager(ILog log)
    {
        _log = log;
    }

    /// <summary>Executable registered for start-up: the installed copy when it exists.</summary>
    public static string TargetExecutable => File.Exists(AppInfo.InstalledExePath) ? AppInfo.InstalledExePath : AppInfo.ExecutablePath;

    private static string Command => $"\"{TargetExecutable}\" {BackgroundFlag}";

    public AutostartStatus GetStatus()
    {
        var available = AppInfo.IsRunningInstalled || File.Exists(AppInfo.InstalledExePath);
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            var value = run?.GetValue(AppInfo.Name) as string;
            var registered = value is not null && PointsTo(value, TargetExecutable);
            var blocked = registered && IsDisabledInTaskManager();
            return new AutostartStatus(registered && !blocked, blocked, available);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Lecture du démarrage automatique impossible : {ex.Message}");
            return new AutostartStatus(false, false, available);
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                run.SetValue(AppInfo.Name, Command, RegistryValueKind.String);

                // The user asked for it explicitly here: lift a Task Manager "Disabled" state.
                using var approved = Registry.CurrentUser.CreateSubKey(ApprovedKey, writable: true);
                approved.SetValue(AppInfo.Name, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            }
            else
            {
                run.DeleteValue(AppInfo.Name, throwOnMissingValue: false);
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                approved?.DeleteValue(AppInfo.Name, throwOnMissingValue: false);
            }

            _log.Info($"Démarrage automatique {(enabled ? "activé" : "désactivé")}");
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            _log.Error("Modification du démarrage automatique impossible", ex);
            return false;
        }
    }

    /// <summary>Re-points an existing registration at the current executable (after an update or a move).</summary>
    public void Repair()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(AppInfo.Name) is string value && !PointsTo(value, TargetExecutable))
            {
                run.SetValue(AppInfo.Name, Command, RegistryValueKind.String);
                _log.Info("Démarrage automatique : chemin mis à jour");
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Mise à jour du démarrage automatique impossible : {ex.Message}");
        }
    }

    private static bool IsDisabledInTaskManager()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        // First byte: even = enabled (0x02, 0x06), odd = disabled by the user (0x03, 0x07).
        return approved?.GetValue(AppInfo.Name) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
    }

    private static bool PointsTo(string command, string exe)
    {
        var trimmed = command.Trim();
        string path;
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            path = end > 1 ? trimmed[1..end] : trimmed.Trim('"');
        }
        else
        {
            var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
            path = space > 0 ? trimmed[..space] : trimmed;
        }

        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
