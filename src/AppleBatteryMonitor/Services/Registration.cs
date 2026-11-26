using AppleBatteryMonitor.Core.Diagnostics;
using Microsoft.Win32;

namespace AppleBatteryMonitor.Services;

/// <summary>
/// Per-user shell registrations that notifications need when the application is not packaged:
/// the Application User Model ID (name and icon shown on toasts) and the URL scheme a toast uses
/// to bring the window up. Everything lives under HKCU and is removed by the uninstaller.
/// </summary>
internal static class Registration
{
    private const string AumidKey = @"Software\Classes\AppUserModelId\" + AppInfo.AppUserModelId;
    private const string SchemeKey = @"Software\Classes\" + AppInfo.UrlScheme;

    /// <summary>Icon file referenced by notifications (written next to the settings).</summary>
    public static string IconPath => Path.Combine(AppInfo.DataDirectory, "AppIcon.png");

    public static void Ensure(ILog log)
    {
        try
        {
            WriteIcon();

            using (var aumid = Registry.CurrentUser.CreateSubKey(AumidKey, writable: true))
            {
                aumid.SetValue("DisplayName", AppInfo.Name, RegistryValueKind.String);
                aumid.SetValue("IconUri", IconPath, RegistryValueKind.String);
                aumid.SetValue("IconBackgroundColor", "FF1C1C1E", RegistryValueKind.String);
            }

            var exe = AppInfo.ExecutablePath;
            using (var scheme = Registry.CurrentUser.CreateSubKey(SchemeKey, writable: true))
            {
                scheme.SetValue(string.Empty, "URL:" + AppInfo.Name, RegistryValueKind.String);
                scheme.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);
                using var icon = scheme.CreateSubKey("DefaultIcon", writable: true);
                icon.SetValue(string.Empty, $"\"{exe}\",0", RegistryValueKind.String);
                using var command = scheme.CreateSubKey(@"shell\open\command", writable: true);
                command.SetValue(string.Empty, $"\"{exe}\" \"%1\"", RegistryValueKind.String);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            log.Warn($"Enregistrement des notifications incomplet : {ex.Message}");
        }
    }

    public static void Remove(ILog log)
    {
        foreach (var key in new[] { AumidKey, SchemeKey })
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                log.Warn($"Suppression de {key} impossible : {ex.Message}");
            }
        }
    }

    private static void WriteIcon()
    {
        using var source = typeof(Registration).Assembly.GetManifestResourceStream("Assets/AppIcon-256.png");
        if (source is null)
        {
            return;
        }

        Directory.CreateDirectory(AppInfo.DataDirectory);
        if (File.Exists(IconPath) && new FileInfo(IconPath).Length == source.Length)
        {
            return;
        }

        using var target = new FileStream(IconPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        source.CopyTo(target);
    }
}
