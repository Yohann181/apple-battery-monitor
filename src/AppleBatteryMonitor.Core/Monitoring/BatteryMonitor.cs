using System.Collections.Concurrent;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Platform;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Monitoring;

/// <summary>
/// Runs a <see cref="MonitorEngine"/> on one dedicated background thread. Every input is queued and
/// applied on that thread, so the engine never needs locks; HID requests (which can take a few
/// seconds when a device is waking up) never block the interface thread.
/// </summary>
public sealed class BatteryMonitor : IDisposable
{
    /// <summary>The thread never sleeps longer than this, whatever the schedule says.</summary>
    private static readonly TimeSpan MaxSleep = TimeSpan.FromMinutes(5);

    /// <summary>Minimum time between two state saves (a save is also done on shutdown).</summary>
    private static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(60);

    private readonly MonitorEngine _engine;
    private readonly TimeProvider _time;
    private readonly ILog _log;
    private readonly ConcurrentQueue<Action<MonitorEngine, DateTimeOffset>> _commands = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _stopped = new(false);
    private Thread? _thread;
    private volatile bool _stopping;
    private DateTimeOffset _lastPersist = DateTimeOffset.MinValue;
    private MonitorSnapshot _current = MonitorSnapshot.Empty;

    public BatteryMonitor(IHidPlatform hid, IPnpPlatform pnp, AppSettings settings, AppState? state, ILog log, TimeProvider? time = null)
    {
        _log = log;
        _time = time ?? TimeProvider.System;
        _engine = new MonitorEngine(hid, pnp, settings, state, log);
    }

    /// <summary>Raised on the monitor thread after every processing round.</summary>
    public event Action<MonitorSnapshot>? SnapshotChanged;

    /// <summary>Raised on the monitor thread when a notification must be shown.</summary>
    public event Action<BatteryAlert>? AlertRaised;

    /// <summary>Raised on the monitor thread when the runtime state should be saved.</summary>
    public event Action<AppState>? StateChanged;

    public MonitorSnapshot Current => Volatile.Read(ref _current);

    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Run) { IsBackground = true, Name = "BatteryMonitor", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void RequestRefresh(string? deviceId = null) => Post((e, now) => e.RequestRefresh(deviceId, now));

    /// <summary>Called when the details window opens: refreshes values older than <paramref name="maxAge"/>.</summary>
    public void RefreshIfOlderThan(TimeSpan maxAge) => Post((e, now) => e.RefreshIfOlderThan(maxAge, now));

    /// <summary>Called on WM_DEVICECHANGE: a HID collection appeared or disappeared.</summary>
    public void NotifyDevicesChanged() => Post((e, _) => e.RequestDiscovery());

    public void ApplyLink(BluetoothLink link) => Post((e, now) => e.ApplyLink(link, now));

    public void RemoveLink(ulong address) => Post((e, now) => e.RemoveLink(address, now));

    public void SetLinkWatcherAvailable(bool available) => Post((e, now) => e.SetLinkWatcherAvailable(available, now));

    public void SetRadio(RadioState state) => Post((e, now) => e.SetRadio(state, now));

    public void ApplySettings(AppSettings settings) => Post((e, now) => e.ApplySettings(settings, now));

    /// <summary>Runs <paramref name="query"/> on the monitor thread (for the diagnostic export).</summary>
    public Task<T> QueryAsync<T>(Func<MonitorEngine, T> query)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post((e, _) =>
        {
            try
            {
                tcs.TrySetResult(query(e));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    /// <summary>Stops the thread and returns the final state to save.</summary>
    public AppState? Stop(TimeSpan timeout)
    {
        if (_thread is null)
        {
            return null;
        }

        _stopping = true;
        _wake.Set();
        if (!_stopped.Wait(timeout))
        {
            _log.Warn("Le thread de surveillance ne s'est pas arrêté à temps (lecture HID en cours ?)");
            return null;
        }

        return _finalState;
    }

    public void Dispose()
    {
        Stop(TimeSpan.FromSeconds(5));
        _wake.Dispose();
        _stopped.Dispose();
    }

    private AppState? _finalState;

    private void Post(Action<MonitorEngine, DateTimeOffset> command)
    {
        _commands.Enqueue(command);
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
            // Shutting down.
        }
    }

    private void Run()
    {
        _log.Info("Surveillance démarrée");
        try
        {
            while (!_stopping)
            {
                var now = _time.GetUtcNow();
                while (_commands.TryDequeue(out var command))
                {
                    Safe(() => command(_engine, now), "commande");
                }

                Safe(() => _engine.RunDuePolls(_time.GetUtcNow()), "lecture");

                now = _time.GetUtcNow();
                var snapshot = _engine.BuildSnapshot(now);
                Volatile.Write(ref _current, snapshot);
                Safe(() => SnapshotChanged?.Invoke(snapshot), "publication");

                var alerts = _engine.DrainAlerts();
                foreach (var alert in alerts)
                {
                    Safe(() => AlertRaised?.Invoke(alert), "notification");
                }

                // A notification just shown is saved at once: a shutdown right after must not
                // make it appear again at the next start.
                if (_engine.StateDirty && (alerts.Count > 0 || now - _lastPersist >= PersistInterval))
                {
                    _lastPersist = now;
                    var state = _engine.ExportState();
                    Safe(() => StateChanged?.Invoke(state), "sauvegarde");
                }

                if (!_commands.IsEmpty)
                {
                    continue;
                }

                var delay = _engine.NextWakeAt(now) - _time.GetUtcNow();
                if (delay < TimeSpan.Zero)
                {
                    delay = TimeSpan.Zero;
                }
                else if (delay > MaxSleep)
                {
                    delay = MaxSleep;
                }

                // A small floor avoids spinning when several things are due at once.
                _wake.WaitOne(delay < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : delay);
            }

            // Last commands (e.g. a final query) and the final state.
            while (_commands.TryDequeue(out var command))
            {
                Safe(() => command(_engine, _time.GetUtcNow()), "commande");
            }

            _finalState = _engine.ExportState();
        }
        catch (Exception ex)
        {
            _log.Error("Arrêt inattendu de la surveillance", ex);
        }
        finally
        {
            _log.Info("Surveillance arrêtée");
            _stopped.Set();
        }
    }

    private void Safe(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error($"Erreur pendant : {what}", ex);
        }
    }
}
