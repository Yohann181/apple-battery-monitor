using System.Diagnostics;
using System.Globalization;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Platform.Windows;
using AppleBatteryMonitor.Core.Settings;
using AppleBatteryMonitor.Platform;
using AppleBatteryMonitor.Services;
using AppleBatteryMonitor.Tray;
using AppleBatteryMonitor.Ui;
using Microsoft.Web.WebView2.Core;

namespace AppleBatteryMonitor;

/// <summary>
/// The running application: wires the monitor (background thread) to the tray icon, the details
/// window, notifications and Windows events. Everything here runs on the UI thread; monitor events
/// are marshalled to it.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    /// <summary>The details window (and its WebView2 processes) is released after this much time hidden.</summary>
    private static readonly TimeSpan PopupIdleRelease = TimeSpan.FromMinutes(2);

    /// <summary>A tray click this soon after the window lost focus is the same click: do not reopen.</summary>
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(350);

    private readonly FileLog _log;
    private readonly SingleInstance _instance;
    private readonly Control _ui;
    private readonly JsonFileStore<AppSettings> _settingsStore;
    private readonly JsonFileStore<AppState> _stateStore;
    private readonly StartupManager _startup;
    private readonly BatteryMonitor _monitor;
    private readonly BluetoothWatcher _bluetooth;
    private readonly RadioWatcher _radio;
    private readonly SystemWindow _system;
    private readonly TrayIcon _tray;
    private readonly Notifier _notifier;
    private readonly System.Windows.Forms.Timer _popupReleaseTimer;
    private readonly System.Windows.Forms.Timer _resumeTimer;
    private AppSettings _settings;
    private MonitorSnapshot _snapshot = MonitorSnapshot.Empty;
    private PopupWindow? _popup;
    private Task<CoreWebView2Environment>? _environment;
    private int _snapshotPending;
    private volatile bool _exiting;
    private bool _webViewUnavailableShown;
    private string? _openPage;

    public TrayApp(FileLog log, SingleInstance instance, bool showOnStart)
    {
        _log = log;
        _instance = instance;

        // Hidden control used to marshal calls onto the UI thread; its handle must exist before
        // any other thread calls BeginInvoke on it.
        _ui = new Control();
        _ = _ui.Handle;

        _settingsStore = Stores.Settings(AppInfo.DataDirectory, log);
        _stateStore = Stores.State(AppInfo.DataDirectory, log);
        _settings = _settingsStore.Load(() => new AppSettings()).Normalize();
        var state = _stateStore.Load(() => new AppState());

        _startup = new StartupManager(log);
        _startup.Repair();

        _tray = new TrayIcon(log);
        _tray.SetMenuTheme(IsDark());
        _tray.ToggleRequested += () => TogglePopup(Cursor.Position);
        _tray.OpenRequested += () => OpenPopup(Cursor.Position);
        _tray.RefreshRequested += () => _monitor!.RequestRefresh();
        _tray.SettingsRequested += () => OpenPopup(Cursor.Position, page: "settings");
        _tray.BluetoothSettingsRequested += OpenBluetoothSettings;
        _tray.DiagnosticsRequested += async () =>
        {
            try
            {
                await ExportDiagnosticsAsync();
            }
            catch (Exception ex)
            {
                _log.Error("Export du diagnostic impossible", ex);
            }
        };
        _tray.QuitRequested += Quit;

        _notifier = new Notifier(log, () => _tray.NotifyIcon);

        _monitor = new BatteryMonitor(new WindowsHidPlatform(log), new WindowsPnpPlatform(log), _settings, state, log);
        _monitor.SnapshotChanged += OnSnapshot;
        _monitor.AlertRaised += alert => PostToUi(() => _notifier.ShowAlert(alert));
        _monitor.StateChanged += s => _stateStore.Save(s);

        _bluetooth = new BluetoothWatcher(log);
        _bluetooth.LinkChanged += _monitor.ApplyLink;
        _bluetooth.LinkRemoved += _monitor.RemoveLink;
        _bluetooth.AvailabilityChanged += _monitor.SetLinkWatcherAvailable;

        _radio = new RadioWatcher(log);
        _radio.StateChanged += _monitor.SetRadio;

        _system = new SystemWindow(log);
        _system.DevicesChanged += OnDevicesChanged;
        _system.Resumed += OnResumed;
        _system.AppearanceChanged += OnAppearanceChanged;

        _popupReleaseTimer = new System.Windows.Forms.Timer { Interval = (int)PopupIdleRelease.TotalMilliseconds };
        _popupReleaseTimer.Tick += (_, _) => ReleasePopupIfHidden();
        _resumeTimer = new System.Windows.Forms.Timer { Interval = 6000 };
        _resumeTimer.Tick += (_, _) =>
        {
            _resumeTimer.Stop();
            _monitor.NotifyDevicesChanged();
            _monitor.RequestRefresh();
        };

        _monitor.Start();
        _bluetooth.Start();
        _ = _radio.RefreshAsync();

        _instance.Listen(
            onShow: () => PostToUi(() => OpenPopup(null)),
            onExit: () => PostToUi(Quit));

        _log.Info($"{AppInfo.Name} {AppInfo.Version} démarré ({(AppInfo.IsRunningInstalled ? "installé" : "portable")}, Windows {Environment.OSVersion.Version})");

        if (showOnStart)
        {
            PostToUi(() => OpenPopup(null));
        }
    }

    /// <summary>Runs an action on the UI thread; ignored once the application is shutting down.</summary>
    private void PostToUi(Action action)
    {
        try
        {
            if (!_exiting && _ui.IsHandleCreated)
            {
                _ui.BeginInvoke(action);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The handle is being destroyed: nothing to do.
        }
    }

    // ------------------------------------------------------------------ monitor → UI

    private void OnSnapshot(MonitorSnapshot snapshot)
    {
        // Called on the monitor thread. Coalesce: only the latest snapshot matters.
        Volatile.Write(ref _snapshot, snapshot);
        if (Interlocked.Exchange(ref _snapshotPending, 1) == 1)
        {
            return;
        }

        PostToUi(() =>
        {
            Volatile.Write(ref _snapshotPending, 0);
            Render();
        });
    }

    private void Render()
    {
        if (_exiting)
        {
            return;
        }

        var snapshot = Volatile.Read(ref _snapshot);
        _tray.Update(snapshot, _settings.TrayIcon);
        if (_popup is { IsPageReady: true })
        {
            _popup.Post(BuildState(snapshot));
        }
    }

    private string BuildState(MonitorSnapshot snapshot) =>
        UiState.Build(snapshot, _settings, _startup.GetStatus(), _notifier.BlockedReason);

    // ------------------------------------------------------------------ details window

    private void TogglePopup(Point anchor)
    {
        if (_popup is { Visible: true })
        {
            _popup.HidePopup();
            return;
        }

        if (_popup is not null && DateTime.UtcNow - _popup.HiddenAtUtc < ReopenGuard)
        {
            return; // this click is what just closed it
        }

        OpenPopup(anchor);
    }

    private async void OpenPopup(Point? anchor, string? page = null)
    {
        if (_exiting)
        {
            return;
        }

        _openPage = page;
        _popupReleaseTimer.Stop();
        _monitor.RefreshIfOlderThan(TimeSpan.FromSeconds(20));

        if (_popup is { IsDisposed: true })
        {
            _popup = null; // closed by the system (session end…): recreate
        }

        if (_popup is { IsDisposed: false, IsPageReady: true })
        {
            ShowPopup(anchor);
            return;
        }

        if (_popup is not null)
        {
            return; // still loading: it opens by itself once ready
        }

        try
        {
            _environment ??= CoreWebView2Environment.CreateAsync(null, AppInfo.WebViewDataDirectory, new CoreWebView2EnvironmentOptions
            {
                Language = "fr-FR",
                AdditionalBrowserArguments = "--disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection",
            });
            var environment = await _environment;
            if (_exiting)
            {
                return;
            }

            var popup = new PopupWindow(environment, _log, IsDark());
            _popup = popup;
            popup.CommandReceived += OnCommand;
            popup.VisibleChanged += (_, _) =>
            {
                if (!popup.Visible)
                {
                    _popupReleaseTimer.Start();
                }
            };
            popup.PageReady += () =>
            {
                popup.Post(BuildState(Volatile.Read(ref _snapshot)));
                ShowPopup(anchor);
            };
            popup.InitializationFailed += OnWebViewFailed;
            popup.Broken += () => PostToUi(() =>
            {
                // Recreated on the next opening.
                if (ReferenceEquals(_popup, popup))
                {
                    _popup = null;
                }

                popup.Dispose();
            });
            popup.CreateControl();
            await popup.InitializeAsync();
        }
        catch (Exception ex)
        {
            _environment = null;
            OnWebViewFailed(ex);
        }
    }

    private void ShowPopup(Point? anchor)
    {
        if (_popup is null)
        {
            return;
        }

        _popup.ShowNear(anchor);
        if (_openPage == "settings")
        {
            _popup.Post(UiState.Simple("openSettings"));
        }

        _openPage = null;
    }

    private void ReleasePopupIfHidden()
    {
        _popupReleaseTimer.Stop();
        if (_popup is { Visible: false })
        {
            var popup = _popup;
            _popup = null;
            popup.Dispose();
            _log.Info("Fenêtre libérée (mémoire WebView2 rendue au système)");
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        }
    }

    private void OnWebViewFailed(Exception ex)
    {
        var popup = _popup;
        _popup = null;
        popup?.Dispose();
        if (_webViewUnavailableShown)
        {
            return;
        }

        _webViewUnavailableShown = true;
        var download = new TaskDialogCommandLinkButton("Télécharger WebView2", "Page officielle de Microsoft");
        var page = new TaskDialogPage
        {
            Caption = AppInfo.Name,
            Heading = "La fenêtre de détails ne peut pas s'ouvrir",
            Text = "Elle utilise le composant Microsoft Edge WebView2, introuvable ou endommagé sur ce PC. "
                + "La surveillance, l'icône et les notifications continuent de fonctionner normalement.\n\n" + ex.Message,
            Icon = TaskDialogIcon.Warning,
            Buttons = { download, TaskDialogButton.Close },
        };
        if (TaskDialog.ShowDialog(page) == download)
        {
            OpenUrl("https://developer.microsoft.com/microsoft-edge/webview2/");
        }

        _webViewUnavailableShown = false;
    }

    // ------------------------------------------------------------------ commands from the page

    private async void OnCommand(UiCommand command)
    {
        try
        {
            switch (command.Type)
            {
                case "refresh":
                    _monitor.RequestRefresh();
                    break;
                case "setSettings" when command.Settings is { } settings:
                    ApplySettings(settings);
                    break;
                case "setAutostart" when command.Enabled is { } enabled:
                    if (!_startup.SetEnabled(enabled))
                    {
                        _popup?.Post(UiState.Simple("toast", "Impossible de modifier le démarrage automatique"));
                    }

                    Render();
                    break;
                case "setPrimary" when command.Id is { } id:
                    ApplySettings(_settings with { PrimaryDeviceId = id });
                    break;
                case "openBluetoothSettings":
                    _popup?.HidePopup();
                    OpenBluetoothSettings();
                    break;
                case "testNotification":
                    _notifier.ShowTest();
                    if (_notifier.BlockedReason is { } reason)
                    {
                        _popup?.Post(UiState.Simple("toast", "Notifications " + reason));
                    }

                    break;
                case "exportDiagnostics":
                    await ExportDiagnosticsAsync();
                    break;
                case "openLogs":
                    _popup?.HidePopup();
                    Directory.CreateDirectory(AppInfo.LogDirectory);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppInfo.LogDirectory}\"") { UseShellExecute = false });
                    break;
                case "quit":
                    Quit();
                    break;
                default:
                    _log.Warn($"Commande inconnue de l'interface : {command.Type}");
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Commande « {command.Type} » en échec", ex);
            _popup?.Post(UiState.Simple("toast", "Une erreur est survenue (voir le journal)"));
        }
    }

    private void ApplySettings(AppSettings settings)
    {
        var normalized = settings.Normalize();
        var themeChanged = normalized.Theme != _settings.Theme;
        _settings = normalized;
        _settingsStore.Save(normalized);
        _monitor.ApplySettings(normalized);
        if (themeChanged)
        {
            OnAppearanceChanged();
        }

        Render();
    }

    private async Task ExportDiagnosticsAsync()
    {
        var devices = await _monitor.QueryAsync(e => e.GetDiagnostics());
        var text = DiagnosticReport.Build(Volatile.Read(ref _snapshot), devices, _settings, _startup.GetStatus(), _notifier.BlockedReason);
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            folder = AppInfo.DataDirectory;
        }

        var path = Path.Combine(folder, $"Apple Battery Monitor - diagnostic {DateTime.Now.ToString("yyyy-MM-dd HH'h'mm", CultureInfo.InvariantCulture)}.txt");
        await File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(true));
        _log.Info("Diagnostic exporté");
        _popup?.Post(UiState.Simple("toast", "Diagnostic enregistré sur le Bureau"));
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
    }

    // ------------------------------------------------------------------ Windows events

    private void OnDevicesChanged()
    {
        _monitor.NotifyDevicesChanged();
        _ = _radio.RefreshAsync(); // a USB Bluetooth adapter may have been plugged/unplugged
    }

    private void OnResumed()
    {
        _log.Info("Sortie de veille");
        _resumeTimer.Stop();
        _resumeTimer.Start(); // Bluetooth needs a few seconds to reconnect
    }

    private void OnAppearanceChanged()
    {
        var dark = IsDark();
        _tray.SetMenuTheme(dark);
        _tray.InvalidateAppearance();
        _popup?.SetDark(dark);
    }

    private bool IsDark() => _settings.Theme switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => !SystemTheme.AppsUseLight,
    };

    private static void OpenBluetoothSettings() => OpenUrl("ms-settings:bluetooth");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Nothing sensible to do: the system has no handler.
        }
    }

    // ------------------------------------------------------------------ shutdown

    private void Quit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _log.Info("Arrêt demandé");
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        _exiting = true;
        try
        {
            _popupReleaseTimer.Dispose();
            _resumeTimer.Dispose();
            _popup?.Dispose();
            _popup = null;
            _bluetooth.Dispose();
            _radio.Dispose();
            _system.Dispose();
            _tray.Dispose();

            var finalState = _monitor.Stop(TimeSpan.FromSeconds(5));
            if (finalState is not null)
            {
                _stateStore.Save(finalState);
            }

            _monitor.Dispose();
            _ui.Dispose();
            _log.Info("Arrêté proprement");
        }
        catch (Exception ex)
        {
            _log.Error("Erreur pendant l'arrêt", ex);
        }

        base.ExitThreadCore();
    }
}
