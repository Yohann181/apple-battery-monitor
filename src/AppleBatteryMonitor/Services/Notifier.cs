using System.Globalization;
using System.Security;
using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using Windows.UI.Notifications;

namespace AppleBatteryMonitor.Services;

/// <summary>
/// Native Windows notifications (toasts). Clicking one opens the details window. If toasts are
/// unavailable, falls back to the tray icon's balloon — which Windows 10/11 also renders as a toast.
/// </summary>
internal sealed class Notifier
{
    private static readonly TimeSpan BlockedReasonCacheDuration = TimeSpan.FromSeconds(30);

    private readonly ILog _log;
    private readonly Func<NotifyIcon?> _trayIcon;
    private (DateTime At, string? Value) _blockedReason = (DateTime.MinValue, null);

    public Notifier(ILog log, Func<NotifyIcon?> trayIcon)
    {
        _log = log;
        _trayIcon = trayIcon;
    }

    /// <summary>Whether Windows lets this application show notifications (user can turn them off).</summary>
    public string? BlockedReason
    {
        get
        {
            if (DateTime.UtcNow - _blockedReason.At < BlockedReasonCacheDuration)
            {
                return _blockedReason.Value;
            }

            var value = ReadBlockedReason();
            _blockedReason = (DateTime.UtcNow, value);
            return value;
        }
    }

    private static string? ReadBlockedReason()
    {
        try
        {
            var setting = ToastNotificationManager.CreateToastNotifier(AppInfo.AppUserModelId).Setting;
            return setting switch
            {
                NotificationSetting.Enabled => null,
                NotificationSetting.DisabledForApplication => "désactivées pour cette application dans les paramètres Windows",
                NotificationSetting.DisabledForUser => "désactivées dans les paramètres Windows",
                NotificationSetting.DisabledByGroupPolicy => "désactivées par une stratégie de groupe",
                _ => "désactivées",
            };
        }
        catch (Exception)
        {
            return null; // unknown: do not claim anything
        }
    }

    public void ShowAlert(BatteryAlert alert)
    {
        var (title, body) = alert.Level switch
        {
            AlertLevel.Critical => ($"Batterie critique — {alert.Percent} %", $"{alert.DeviceName} va bientôt s'éteindre. Branchez le câble maintenant."),
            AlertLevel.Important => ($"Batterie très faible — {alert.Percent} %", $"{alert.DeviceName} : rechargez dès que possible."),
            _ => ($"Batterie faible — {alert.Percent} %", $"{alert.DeviceName} : pensez à recharger prochainement."),
        };

        Show(title, body, critical: alert.Level == AlertLevel.Critical, tag: Tag(alert.DeviceId, (int)alert.Level));
    }

    public void ShowTest()
    {
        Show("Notification de test", "Les alertes de batterie s'afficheront ainsi.", critical: false, tag: "test");
    }

    private void Show(string title, string body, bool critical, string tag)
    {
        try
        {
            var scenario = critical ? " scenario=\"reminder\"" : string.Empty;
            var actions = critical
                ? "<actions><action content=\"OK\" arguments=\"dismiss\" activationType=\"system\"/></actions>"
                : string.Empty;
            var audio = critical ? "ms-winsoundevent:Notification.Reminder" : "ms-winsoundevent:Notification.Default";
            var logo = File.Exists(Registration.IconPath)
                ? $"<image placement=\"appLogoOverride\" src=\"{SecurityElement.Escape(new Uri(Registration.IconPath).AbsoluteUri)}\"/>"
                : string.Empty;

            var xml = $"""
                <toast launch="{AppInfo.UrlScheme}://open" activationType="protocol"{scenario}>
                  <visual>
                    <binding template="ToastGeneric">
                      <text>{SecurityElement.Escape(title)}</text>
                      <text>{SecurityElement.Escape(body)}</text>
                      {logo}
                    </binding>
                  </visual>
                  {actions}
                  <audio src="{audio}"/>
                </toast>
                """;

            var document = new Windows.Data.Xml.Dom.XmlDocument();
            document.LoadXml(xml);
            var toast = new ToastNotification(document)
            {
                Tag = tag,
                Group = "battery",
                ExpirationTime = DateTimeOffset.Now.AddHours(critical ? 12 : 4),
            };
            ToastNotificationManager.CreateToastNotifier(AppInfo.AppUserModelId).Show(toast);
            _log.Info($"Notification affichée : {title}");
        }
        catch (Exception ex)
        {
            _log.Warn($"Notification Windows impossible ({ex.GetType().Name}: {ex.Message}), bulle de secours");
            try
            {
                _trayIcon()?.ShowBalloonTip(10_000, title, body, critical ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            catch (Exception fallback)
            {
                _log.Error("Bulle de notification impossible", fallback);
            }
        }
    }

    /// <summary>Toast tags are limited to 16 characters on older Windows 10 builds.</summary>
    private static string Tag(string deviceId, int level)
    {
        // FNV-1a: stable across runs (string.GetHashCode is randomized per process).
        var hash = 2166136261u;
        foreach (var c in deviceId)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return string.Create(CultureInfo.InvariantCulture, $"b{hash:x8}-{level}");
    }
}
