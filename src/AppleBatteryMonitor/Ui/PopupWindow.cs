using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AppleBatteryMonitor.Ui;

/// <summary>
/// The details window: a borderless, rounded (Windows 11) flyout that opens above the
/// notification area and hosts the HTML interface in WebView2. It hides when it loses focus,
/// like the system flyouts.
/// </summary>
internal sealed class PopupWindow : Form
{
    public const int WidthDip = 360;
    public const int MinHeightDip = 440;
    public const int MaxHeightDip = 720;
    private const int DefaultHeightDip = 560;
    private const int MarginDip = 12;

    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int CS_DROPSHADOW = 0x00020000;
    private const int WM_DPICHANGED = 0x02E0;
    private const int WM_ACTIVATEAPP = 0x001C;

    private readonly ILog _log;
    private readonly WebView2 _web;
    private readonly CoreWebView2Environment _environment;
    private readonly Queue<string> _outbox = new();
    private bool _pageReady;
    private bool _dark;
    private int _heightDip = DefaultHeightDip;
    private Point? _anchor;

    public PopupWindow(CoreWebView2Environment environment, ILog log, bool dark)
    {
        _environment = environment;
        _log = log;
        _dark = dark;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        Text = AppInfo.Name;
        BackColor = Background(dark);
        Size = new Size(WidthDip, DefaultHeightDip);

        _web = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Background(dark),
        };
        Controls.Add(_web);
    }

    /// <summary>A command sent by the page (refresh, settings…). Raised on the UI thread.</summary>
    public event Action<UiCommand>? CommandReceived;

    /// <summary>The page is loaded and can receive state (first time only).</summary>
    public event Action? PageReady;

    /// <summary>WebView2 could not start (runtime missing or broken).</summary>
    public event Action<Exception>? InitializationFailed;

    /// <summary>A WebView2 process died: this window can no longer display anything and must be recreated.</summary>
    public event Action? Broken;

    public bool IsPageReady => _pageReady;

    /// <summary>When the window was last hidden (to tell a tray click apart from a "click outside").</summary>
    public DateTime HiddenAtUtc { get; private set; } = DateTime.MinValue;

    public static Color Background(bool dark) => dark ? Color.FromArgb(28, 28, 30) : Color.FromArgb(242, 242, 246);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW; // no taskbar button, no Alt+Tab entry
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => false;

    public async Task InitializeAsync()
    {
        try
        {
            // WebView2 starts only once its window exists; the form is still hidden here.
            _ = Handle;
            _ = _web.Handle;
            await _web.EnsureCoreWebView2Async(_environment);
            var core = _web.CoreWebView2;
            ConfigureSettings(core.Settings);

            core.AddWebResourceRequestedFilter(WebAssets.Origin + "/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(WebAssets.Origin + "/", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true; // the page never navigates anywhere else
                }
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += OnWebMessageReceived;
            core.ProcessFailed += (_, e) =>
            {
                _log.Warn($"Processus WebView2 en échec ({e.ProcessFailedKind})");
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    _pageReady = false;
                    Broken?.Invoke();
                }
            };
            ApplyColorScheme(core);
            core.Navigate(WebAssets.StartPage);
        }
        catch (Exception ex)
        {
            _log.Error("WebView2 n'a pas pu démarrer", ex);
            InitializationFailed?.Invoke(ex);
        }
    }

    /// <summary>Sends a JSON message to the page (queued until the page is ready).</summary>
    public void Post(string json)
    {
        if (!_pageReady || _web.CoreWebView2 is null)
        {
            // Only the latest state matters; keep at most a few messages.
            if (_outbox.Count > 8)
            {
                _outbox.Dequeue();
            }

            _outbox.Enqueue(json);
            return;
        }

        try
        {
            _web.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            _log.Warn($"Message vers l'interface perdu : {ex.Message}");
        }
    }

    /// <summary>Updates colours outside the page (window background, border, menus).</summary>
    public void SetDark(bool dark)
    {
        _dark = dark;
        BackColor = Background(dark);
        if (_web.CoreWebView2 is not null)
        {
            _web.DefaultBackgroundColor = Background(dark);
            ApplyColorScheme(_web.CoreWebView2);
        }

        if (IsHandleCreated)
        {
            ApplyChrome();
        }
    }

    /// <summary>Opens the window near a point (the tray icon), or bottom-right when null.</summary>
    public void ShowNear(Point? anchor)
    {
        _anchor = anchor;
        PlaceWindow();
        if (!Visible)
        {
            Show();
        }

        Activate();
        Win32.SetForegroundWindow(Handle);
        _web.Focus();
        Post(UiState.Simple("shown"));
    }

    public void HidePopup()
    {
        if (!Visible)
        {
            return;
        }

        HiddenAtUtc = DateTime.UtcNow;
        Hide();
    }

    /// <summary>The page asked for a height that fits its content.</summary>
    public void SetContentHeight(double heightDip)
    {
        var clamped = (int)Math.Clamp(Math.Round(heightDip), MinHeightDip, MaxHeightDip);
        if (Math.Abs(clamped - _heightDip) < 2)
        {
            return;
        }

        _heightDip = clamped;
        if (Visible)
        {
            PlaceWindow();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyChrome();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 hides the flyout like Escape; only the application itself disposes it.
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePopup();
        }

        base.OnFormClosing(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HidePopup();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            HidePopup();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DPICHANGED)
        {
            // Bounds are always computed for the target monitor in PlaceWindow; WebView2 adapts
            // its own scale through the child-window DPI messages.
            PlaceWindow();
            m.Result = 0;
            return;
        }

        if (m.Msg == WM_ACTIVATEAPP && m.WParam == 0)
        {
            HidePopup();
        }

        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _web.Dispose();
        }

        base.Dispose(disposing);
    }

    private void PlaceWindow()
    {
        var reference = _anchor ?? DefaultAnchor();
        var scale = DpiScaleAt(reference);
        var screen = Screen.FromPoint(reference);
        var work = screen.WorkingArea;
        var bounds = screen.Bounds;
        var margin = (int)Math.Round(MarginDip * scale);
        var width = (int)Math.Round(WidthDip * scale);
        var height = Math.Min((int)Math.Round(_heightDip * scale), work.Height - (2 * margin));

        int x;
        int y;
        switch (TaskbarEdge(work, bounds))
        {
            case Win32.ABE_TOP:
                x = Math.Clamp(reference.X - (width / 2), work.Left + margin, work.Right - width - margin);
                y = work.Top + margin;
                break;
            case Win32.ABE_LEFT:
                x = work.Left + margin;
                y = Math.Clamp(reference.Y - (height / 2), work.Top + margin, work.Bottom - height - margin);
                break;
            case Win32.ABE_RIGHT:
                x = work.Right - width - margin;
                y = Math.Clamp(reference.Y - (height / 2), work.Top + margin, work.Bottom - height - margin);
                break;
            default:
                x = Math.Clamp(reference.X - (width / 2), work.Left + margin, work.Right - width - margin);
                y = work.Bottom - height - margin;
                break;
        }

        SetBounds(x, y, width, height);
    }

    private static Point DefaultAnchor()
    {
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        return new Point(work.Right - 1, work.Bottom - 1);
    }

    private static uint TaskbarEdge(Rectangle work, Rectangle bounds)
    {
        if (work.Bottom < bounds.Bottom)
        {
            return Win32.ABE_BOTTOM;
        }

        if (work.Top > bounds.Top)
        {
            return Win32.ABE_TOP;
        }

        if (work.Left > bounds.Left)
        {
            return Win32.ABE_LEFT;
        }

        if (work.Right < bounds.Right)
        {
            return Win32.ABE_RIGHT;
        }

        // Auto-hidden taskbar: ask the shell where it is.
        var data = new Win32.APPBARDATA { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.APPBARDATA>() };
        return Win32.SHAppBarMessage(Win32.ABM_GETTASKBARPOS, ref data) != 0 ? data.uEdge : Win32.ABE_BOTTOM;
    }

    private static double DpiScaleAt(Point point)
    {
        try
        {
            var monitor = Win32.MonitorFromPoint(new Win32.POINT { X = point.X, Y = point.Y }, Win32.MONITOR_DEFAULTTONEAREST);
            if (Win32.GetDpiForMonitor(monitor, Win32.MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0)
            {
                return dpi / 96.0;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        return Win32.GetDpiForSystem() / 96.0;
    }

    private void ApplyChrome()
    {
        var handle = Handle;
        var dark = _dark ? 1 : 0;
        Win32.DwmSetWindowAttribute(handle, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        if (SystemTheme.IsWindows11)
        {
            var round = Win32.DWMWCP_ROUND;
            Win32.DwmSetWindowAttribute(handle, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            var border = ColorTranslator.ToWin32(_dark ? Color.FromArgb(58, 58, 62) : Color.FromArgb(214, 214, 220));
            Win32.DwmSetWindowAttribute(handle, Win32.DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }
    }

    private void ConfigureSettings(CoreWebView2Settings settings)
    {
        // Each setting is applied separately: older WebView2 runtimes lack some of them.
        Try(() => settings.AreDefaultContextMenusEnabled = false);
#if DEBUG
        Try(() => settings.AreDevToolsEnabled = true);
#else
        Try(() => settings.AreDevToolsEnabled = false);
#endif
        Try(() => settings.IsStatusBarEnabled = false);
        Try(() => settings.IsZoomControlEnabled = false);
        Try(() => settings.AreHostObjectsAllowed = false);
        Try(() => settings.IsBuiltInErrorPageEnabled = false);
        Try(() => settings.AreBrowserAcceleratorKeysEnabled = false);
        Try(() => settings.IsPinchZoomEnabled = false);
        Try(() => settings.IsSwipeNavigationEnabled = false);
        Try(() => settings.IsGeneralAutofillEnabled = false);
        Try(() => settings.IsPasswordAutosaveEnabled = false);
    }

    private void ApplyColorScheme(CoreWebView2 core)
    {
        Try(() => core.Profile.PreferredColorScheme = _dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light);
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Warn($"Réglage WebView2 ignoré : {ex.Message}");
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (WebAssets.TryOpen(new Uri(e.Request.Uri), out var stream, out var contentType))
            {
                e.Response = _environment.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {contentType}\r\nCache-Control: no-store");
            }
            else
            {
                e.Response = _environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Ressource d'interface introuvable : {e.Request.Uri}", ex);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json;
        try
        {
            json = e.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            json = e.WebMessageAsJson;
        }

        var command = UiState.ParseCommand(json, _log);
        if (command is null)
        {
            return;
        }

        switch (command.Type)
        {
            case "ready":
                _pageReady = true;
                while (_outbox.Count > 0)
                {
                    Post(_outbox.Dequeue());
                }

                PageReady?.Invoke();
                break;
            case "size" when command.Height is { } height:
                SetContentHeight(height);
                break;
            case "close":
                HidePopup();
                break;
            default:
                CommandReceived?.Invoke(command);
                break;
        }
    }
}
