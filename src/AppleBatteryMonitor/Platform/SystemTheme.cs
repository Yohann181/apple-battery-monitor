using Microsoft.Win32;

namespace AppleBatteryMonitor.Platform;

/// <summary>Reads Windows' light/dark preferences (taskbar and applications are separate settings).</summary>
internal static class SystemTheme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>True when the taskbar is light (Windows 10 1903+ "light" Windows mode). Default: dark.</summary>
    public static bool TaskbarIsLight => ReadFlag("SystemUsesLightTheme", fallback: false);

    /// <summary>True when applications use the light theme. Default: light.</summary>
    public static bool AppsUseLight => ReadFlag("AppsUseLightTheme", fallback: true);

    /// <summary>Windows 11 (build 22000+): rounded window corners are available.</summary>
    public static bool IsWindows11 { get; } = Environment.OSVersion.Version.Build >= 22000;

    private static bool ReadFlag(string name, bool fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(name) is int value ? value != 0 : fallback;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }
}
