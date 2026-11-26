using System.Reflection;

namespace AppleBatteryMonitor;

/// <summary>Identity of the application and where it keeps its files.</summary>
internal static class AppInfo
{
    public const string Name = "Apple Battery Monitor";

    /// <summary>Internal identifier (registry values, folders).</summary>
    public const string Id = "AppleBatteryMonitor";

    /// <summary>Application User Model ID: ties notifications and the Start menu shortcut together.</summary>
    public const string AppUserModelId = "YohannPage.AppleBatteryMonitor";

    /// <summary>URL scheme used by notifications to bring the window up.</summary>
    public const string UrlScheme = "apple-battery-monitor";

    public const string Publisher = "Yohann Page";

    public const string ExeName = "AppleBatteryMonitor.exe";

    public static string Version { get; } = GetVersion();

    /// <summary>%LOCALAPPDATA%\AppleBatteryMonitor — settings, state, logs, WebView2 cache.</summary>
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Id);

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static string LogFile => Path.Combine(LogDirectory, "app.log");

    public static string WebViewDataDirectory => Path.Combine(DataDirectory, "WebView2");

    /// <summary>%LOCALAPPDATA%\Programs\Apple Battery Monitor — per-user install, no administrator rights.</summary>
    public static string InstallDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);

    public static string InstalledExePath => Path.Combine(InstallDirectory, ExeName);

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");

    /// <summary>Path of the running executable (the single-file bundle, not a temp extraction).</summary>
    public static string ExecutablePath { get; } = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, ExeName);

    public static bool IsRunningInstalled =>
        string.Equals(Path.GetFullPath(ExecutablePath), Path.GetFullPath(InstalledExePath), StringComparison.OrdinalIgnoreCase);

    private static string GetVersion()
    {
        var info = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info))
        {
            return typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        }

        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? info[..plus] : info;
    }
}
