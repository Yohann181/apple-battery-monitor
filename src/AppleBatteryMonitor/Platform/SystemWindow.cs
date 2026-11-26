using System.Runtime.InteropServices;
using AppleBatteryMonitor.Core.Diagnostics;

namespace AppleBatteryMonitor.Platform;

/// <summary>
/// Hidden top-level window that receives system broadcasts: HID devices arriving or leaving
/// (<c>WM_DEVICECHANGE</c>), resume from sleep, theme and DPI changes. A top-level window (not a
/// message-only one) is required to receive broadcast messages.
/// </summary>
internal sealed class SystemWindow : NativeWindow, IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;

    private readonly ILog _log;
    private nint _notification;

    public SystemWindow(ILog log)
    {
        _log = log;
        CreateHandle(new CreateParams { Caption = AppInfo.Id + ".SystemWindow" });
        Register();
    }

    /// <summary>A HID collection appeared or disappeared, or the device tree changed.</summary>
    public event Action? DevicesChanged;

    /// <summary>The PC woke up from sleep.</summary>
    public event Action? Resumed;

    /// <summary>Theme, DPI or display configuration changed.</summary>
    public event Action? AppearanceChanged;

    public void Dispose()
    {
        if (_notification != 0)
        {
            Win32.UnregisterDeviceNotification(_notification);
            _notification = 0;
        }

        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case Win32.WM_DEVICECHANGE:
                var kind = (int)m.WParam;
                if (kind is Win32.DBT_DEVICEARRIVAL or Win32.DBT_DEVICEREMOVECOMPLETE or Win32.DBT_DEVNODES_CHANGED)
                {
                    Raise(DevicesChanged);
                }

                break;
            case WM_POWERBROADCAST when (int)m.WParam == PBT_APMRESUMEAUTOMATIC:
                Raise(Resumed);
                break;
            case WM_SETTINGCHANGE:
                if (m.LParam != 0 && Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet")
                {
                    Raise(AppearanceChanged);
                }

                break;
            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
                Raise(AppearanceChanged);
                break;
        }

        base.WndProc(ref m);
    }

    private void Register()
    {
        Win32.HidD_GetHidGuid(out var hidGuid);
        var filter = new Win32.DEV_BROADCAST_DEVICEINTERFACE
        {
            dbcc_size = Marshal.SizeOf<Win32.DEV_BROADCAST_DEVICEINTERFACE>(),
            dbcc_devicetype = Win32.DBT_DEVTYP_DEVICEINTERFACE,
            dbcc_classguid = hidGuid,
        };
        _notification = Win32.RegisterDeviceNotification(Handle, ref filter, Win32.DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_notification == 0)
        {
            _log.Warn($"Notifications de périphériques HID indisponibles (erreur {Marshal.GetLastPInvokeError()}) ; la redécouverte périodique prend le relais");
        }
    }

    private void Raise(Action? handler)
    {
        try
        {
            handler?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Error("Erreur dans un événement système", ex);
        }
    }
}
