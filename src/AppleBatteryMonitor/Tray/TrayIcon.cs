using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Presentation;
using AppleBatteryMonitor.Core.Rendering;
using AppleBatteryMonitor.Core.Settings;
using AppleBatteryMonitor.Platform;

namespace AppleBatteryMonitor.Tray;

/// <summary>
/// The notification-area icon: draws the level, keeps the tooltip current, opens the window on
/// left click and a menu on right click. Must be used from the UI thread.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly ILog _log;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _header;
    private nint _currentHandle;
    private Icon? _currentIcon;
    private string? _currentKey;
    private bool? _styledDark;
    private TrayIconStyle _style = TrayIconStyle.Battery;
    private MonitorSnapshot _snapshot = MonitorSnapshot.Empty;
    private bool _darkMenu;

    public TrayIcon(ILog log)
    {
        _log = log;
        _menu = new ContextMenuStrip();
        _header = new ToolStripMenuItem(AppInfo.Name) { Enabled = false };
        _menu.Items.Add(_header);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Afficher les détails", null, (_, _) => OpenRequested?.Invoke()));
        _menu.Items.Add(new ToolStripMenuItem("Actualiser maintenant", null, (_, _) => RefreshRequested?.Invoke()));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Réglages…", null, (_, _) => SettingsRequested?.Invoke()));
        _menu.Items.Add(new ToolStripMenuItem("Paramètres Bluetooth de Windows", null, (_, _) => BluetoothSettingsRequested?.Invoke()));
        _menu.Items.Add(new ToolStripMenuItem("Exporter un diagnostic", null, (_, _) => DiagnosticsRequested?.Invoke()));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Quitter", null, (_, _) => QuitRequested?.Invoke()));
        _menu.Opening += (_, _) => StyleMenu();

        _icon = new NotifyIcon
        {
            Text = AppInfo.Name,
            ContextMenuStrip = _menu,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleRequested?.Invoke();
            }
        };

        // The second click of a double click closes the window (it lands outside it): reopen.
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenRequested?.Invoke();
            }
        };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke();

        Render();
        _icon.Visible = true;
    }

    public event Action? ToggleRequested;

    public event Action? OpenRequested;

    public event Action? RefreshRequested;

    public event Action? SettingsRequested;

    public event Action? BluetoothSettingsRequested;

    public event Action? DiagnosticsRequested;

    public event Action? QuitRequested;

    public NotifyIcon NotifyIcon => _icon;

    /// <summary>Called whenever the monitor publishes a snapshot.</summary>
    public void Update(MonitorSnapshot snapshot, TrayIconStyle style)
    {
        _snapshot = snapshot;
        _style = style;
        Render();
    }

    /// <summary>Theme or DPI changed: redraw at the right size and colours.</summary>
    public void InvalidateAppearance()
    {
        _currentKey = null;
        Render();
    }

    public void SetMenuTheme(bool dark) => _darkMenu = dark;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
        if (_currentHandle != 0)
        {
            Win32.DestroyIcon(_currentHandle);
            _currentHandle = 0;
        }
    }

    private void Render()
    {
        var now = DateTimeOffset.UtcNow;
        var device = _snapshot.Primary;
        var state = TrayPresentation.IconState(device);
        var size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        var light = SystemTheme.TaskbarIsLight;
        var spec = new TrayIconSpec(size, _style, state.Percent, state.Band, state.Charging, state.Muted, light);

        var key = spec.ToString();
        if (key != _currentKey)
        {
            try
            {
                var handle = IconFactory.CreateIcon(TrayIconRenderer.Render(spec));

                // NotifyIcon keeps using the Icon object (tooltip updates, Explorer restarts), so the
                // previous one is released only after the new one is in place.
                var icon = Icon.FromHandle(handle);
                _icon.Icon = icon;

                var previousIcon = _currentIcon;
                var previousHandle = _currentHandle;
                _currentIcon = icon;
                _currentHandle = handle;
                _currentKey = key;

                previousIcon?.Dispose(); // does not own its handle
                if (previousHandle != 0)
                {
                    Win32.DestroyIcon(previousHandle);
                }
            }
            catch (Exception ex)
            {
                _log.Error("Dessin de l'icône impossible", ex);
            }
        }

        var tooltip = TrayPresentation.Tooltip(_snapshot, now);
        if (_icon.Text != tooltip)
        {
            _icon.Text = tooltip.Length <= TrayPresentation.MaxTooltipLength ? tooltip : tooltip[..TrayPresentation.MaxTooltipLength];
        }

        _header.Text = device is null
            ? AppInfo.Name
            : device.CurrentPercent is { } percent ? $"{device.DisplayName} — {percent} %" : device.DisplayName;
    }

    private void StyleMenu()
    {
        if (_styledDark == _darkMenu)
        {
            return;
        }

        _styledDark = _darkMenu;
        new ModernMenuRenderer(_darkMenu).Apply(_menu);
        _header.Font = new Font(_menu.Font, FontStyle.Bold);
    }
}
