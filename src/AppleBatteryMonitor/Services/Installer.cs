using System.Diagnostics;
using System.Globalization;
using AppleBatteryMonitor.Core.Diagnostics;
using Microsoft.Win32;

namespace AppleBatteryMonitor.Services;

/// <summary>
/// Per-user installation without administrator rights: the executable is copied to
/// %LOCALAPPDATA%\Programs, a Start menu shortcut is created and the application appears in
/// Settings › Apps (with a working "Uninstall" button). Uninstalling removes every trace.
/// </summary>
internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Id;

    public const string UninstallFlag = "--uninstall";
    public const string QuietFlag = "--quiet";
    public const string InstalledFlag = "--installed";

    /// <summary>Version of the installed copy, or null when not installed.</summary>
    public static Version? InstalledVersion
    {
        get
        {
            if (!File.Exists(AppInfo.InstalledExePath))
            {
                return null;
            }

            var info = FileVersionInfo.GetVersionInfo(AppInfo.InstalledExePath);
            return Version.TryParse(info.ProductVersion?.Split('+')[0], out var v) ? v : new Version(0, 0);
        }
    }

    public static Version CurrentVersion => Version.TryParse(AppInfo.Version, out var v) ? v : new Version(0, 0);

    /// <summary>
    /// Installs (or updates) the running executable for the current user. The caller starts the
    /// installed copy, after releasing its single-instance lock (otherwise the new process would
    /// believe another copy is already running and quit).
    /// </summary>
    /// <remarks>
    /// No running instance can exist at this point: this code only runs in the process that owns
    /// the single-instance lock, so it never has to stop one.
    /// </remarks>
    public static bool Install(bool launchAtStartup, ILog log)
    {
        try
        {
            Directory.CreateDirectory(AppInfo.InstallDirectory);
            CopyWithRetry(AppInfo.ExecutablePath, AppInfo.InstalledExePath);
            log.Info($"Installé dans {AppInfo.InstallDirectory}");

            WriteUninstallEntry();
            try
            {
                ShellLink.Create(AppInfo.StartMenuShortcutPath, AppInfo.InstalledExePath, string.Empty,
                    "Batterie du Magic Trackpad dans la zone de notification", AppInfo.AppUserModelId);
            }
            catch (Exception ex)
            {
                log.Warn($"Raccourci du menu Démarrer non créé : {ex.Message}");
            }

            new StartupManager(log).SetEnabled(launchAtStartup);
            return true;
        }
        catch (Exception ex)
        {
            log.Error("Installation impossible", ex);
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = AppInfo.Name,
                Heading = "L'installation a échoué",
                Text = ex.Message,
                Icon = TaskDialogIcon.Error,
            });
            return false;
        }
    }

    /// <summary>Removes the application. Returns the process exit code.</summary>
    public static int Uninstall(bool quiet, FileLog log)
    {
        var removeData = true;
        if (!quiet)
        {
            var keepSettings = new TaskDialogVerificationCheckBox("Conserver mes réglages et l'historique", false);
            var uninstall = new TaskDialogButton("Désinstaller");
            var page = new TaskDialogPage
            {
                Caption = AppInfo.Name,
                Heading = $"Désinstaller {AppInfo.Name} ?",
                Text = "L'application, son raccourci, son lancement au démarrage et ses enregistrements Windows seront supprimés.",
                Icon = TaskDialogIcon.Information,
                Verification = keepSettings,
                Buttons = { uninstall, TaskDialogButton.Cancel },
                DefaultButton = uninstall,
            };
            if (TaskDialog.ShowDialog(page) != uninstall)
            {
                return 1;
            }

            removeData = !keepSettings.Checked;
        }

        log.Info("Désinstallation");
        SingleInstance.StopRunningInstance(TimeSpan.FromSeconds(8));

        new StartupManager(log).SetEnabled(false);
        TryDelete(() => File.Delete(AppInfo.StartMenuShortcutPath), log);
        Registration.Remove(log);
        TryDelete(() => Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false), log);

        log.Dispose(); // release the log file before removing the data folder
        if (removeData)
        {
            TryDelete(() => Directory.Delete(AppInfo.DataDirectory, recursive: true), null);
        }

        // Native libraries the single-file executable extracted at start-up (WebView2 loader).
        TryDelete(() => Directory.Delete(Path.Combine(Path.GetTempPath(), ".net", Path.GetFileNameWithoutExtension(AppInfo.ExeName)), recursive: true), null);

        if (!quiet)
        {
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = AppInfo.Name,
                Heading = "Désinstallation terminée",
                Text = removeData ? "Toutes les données ont été supprimées." : "Vos réglages ont été conservés.",
                Icon = TaskDialogIcon.ShieldSuccessGreenBar,
            });
        }

        // Last: the executable deleting the folder is this very process, which must be gone first.
        ScheduleFolderRemoval(AppInfo.InstallDirectory);
        return 0;
    }

    private static void WriteUninstallEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey, writable: true);
        var exe = AppInfo.InstalledExePath;
        key.SetValue("DisplayName", AppInfo.Name);
        key.SetValue("DisplayVersion", AppInfo.Version);
        key.SetValue("Publisher", AppInfo.Publisher);
        key.SetValue("DisplayIcon", $"\"{exe}\",0");
        key.SetValue("InstallLocation", AppInfo.InstallDirectory);
        key.SetValue("UninstallString", $"\"{exe}\" {UninstallFlag}");
        key.SetValue("QuietUninstallString", $"\"{exe}\" {UninstallFlag} {QuietFlag}");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        var sizeKb = (int)Math.Min(int.MaxValue, new FileInfo(exe).Length / 1024);
        key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
    }

    private static void CopyWithRetry(string source, string target)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var temp = target + ".new";
                File.Copy(source, temp, overwrite: true);
                File.Move(temp, target, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 15)
            {
                Thread.Sleep(400); // the previous version may still be closing
            }
        }
    }

    /// <summary>A running program cannot delete its own folder: a hidden command does it once we have exited.</summary>
    private static void ScheduleFolderRemoval(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        var command = $"/d /c ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"{folder}\"";
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    private static void TryDelete(Action action, ILog? log)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log?.Warn($"Suppression incomplète : {ex.Message}");
        }
    }
}
