namespace AppleBatteryMonitor.Services;

/// <summary>
/// One running copy per Windows session. A second launch (Start menu, notification click) asks
/// the running copy to show its window and exits; the uninstaller and updater ask it to quit.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\" + AppInfo.Id + ".Instance";
    private const string ShowEventName = @"Local\" + AppInfo.Id + ".Show";
    private const string ExitEventName = @"Local\" + AppInfo.Id + ".Exit";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private readonly EventWaitHandle _exit;
    private readonly ManualResetEvent _stop = new(false);
    private Thread? _listener;
    private bool _owned;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: false, MutexName);
        try
        {
            _owned = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _owned = true; // previous instance crashed: we take over
        }

        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
    }

    public bool IsFirst => _owned;

    public static void SignalShow()
    {
        // This process was started by the user and may bring windows to the front; pass that
        // right on, otherwise Windows would keep the running instance's window in the background.
        Platform.Win32.AllowSetForegroundWindow(Platform.Win32.ASFW_ANY);
        if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
        {
            using (show)
            {
                show.Set();
            }
        }
    }

    /// <summary>Asks a running instance to quit and waits for it.</summary>
    public static bool StopRunningInstance(TimeSpan timeout)
    {
        if (!Mutex.TryOpenExisting(MutexName, out var mutex))
        {
            return true; // nothing running
        }

        using (mutex)
        {
            if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
            {
                using (exit)
                {
                    exit.Set();
                }
            }

            try
            {
                if (mutex.WaitOne(timeout))
                {
                    mutex.ReleaseMutex();
                    return true;
                }

                return false;
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }
    }

    /// <summary>Runs callbacks when another process asks to show or exit (called on a background thread).</summary>
    public void Listen(Action onShow, Action onExit)
    {
        _listener = new Thread(() =>
        {
            var handles = new WaitHandle[] { _stop, _show, _exit };
            while (true)
            {
                var index = WaitHandle.WaitAny(handles);
                if (index == 0)
                {
                    return;
                }

                if (index == 1)
                {
                    onShow();
                }
                else
                {
                    onExit();
                }
            }
        })
        { IsBackground = true, Name = "SingleInstance" };
        _listener.Start();
    }

    /// <summary>Releases the instance lock early (e.g. before handing over to the installed copy).</summary>
    public void Release()
    {
        if (_owned)
        {
            _owned = false;
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned by this thread anymore.
            }
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _listener?.Join(TimeSpan.FromSeconds(1));
        Release();
        _mutex.Dispose();
        _show.Dispose();
        _exit.Dispose();
        _stop.Dispose();
    }
}
