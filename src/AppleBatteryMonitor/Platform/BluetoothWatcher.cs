using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Platform;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AppleBatteryMonitor.Platform;

/// <summary>
/// Follows paired Bluetooth devices with Windows' device watcher: connections and disconnections
/// are pushed by Windows as they happen, so nothing is polled to know whether the trackpad is there.
/// </summary>
internal sealed class BluetoothWatcher : IDisposable
{
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";
    private const string ConnectedProperty = "System.Devices.Aep.IsConnected";
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private const string MajorClassProperty = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    /// <summary>Bluetooth class-of-device major class "Peripheral" (mice, keyboards, trackpads).</summary>
    private const int PeripheralMajorClass = 5;

    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(20);

    private readonly ILog _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, DeviceInformation> _devices = new(StringComparer.Ordinal);
    private DeviceWatcher? _watcher;
    private System.Threading.Timer? _restartTimer;
    private bool _disposed;

    public BluetoothWatcher(ILog log)
    {
        _log = log;
    }

    /// <summary>Raised (on a thread-pool thread) for every paired peripheral that is added or changes.</summary>
    public event Action<BluetoothLink>? LinkChanged;

    /// <summary>Raised when a paired peripheral is removed (unpaired).</summary>
    public event Action<ulong>? LinkRemoved;

    /// <summary>Raised when the watcher becomes usable or stops working.</summary>
    public event Action<bool>? AvailabilityChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _watcher is not null)
            {
                return;
            }

            try
            {
                var watcher = CreateWatcher();
                watcher.Added += OnAdded;
                watcher.Updated += OnUpdated;
                watcher.Removed += OnRemoved;
                watcher.EnumerationCompleted += OnEnumerationCompleted;
                watcher.Stopped += OnStopped;
                _watcher = watcher;
                watcher.Start();
                _log.Info("Observateur Bluetooth démarré");
            }
            catch (Exception ex)
            {
                _log.Error("Observateur Bluetooth indisponible", ex);
                _watcher = null;
                AvailabilityChanged?.Invoke(false);
                ScheduleRestart();
            }
        }
    }

    /// <summary>
    /// Asks for the full property set; if this Windows build rejects one of the optional
    /// properties (class of device, battery), falls back to the three that matter.
    /// </summary>
    private DeviceWatcher CreateWatcher()
    {
        var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
        try
        {
            return DeviceInformation.CreateWatcher(
                selector,
                [AddressProperty, ConnectedProperty, ContainerProperty, MajorClassProperty, BatteryProperty],
                DeviceInformationKind.AssociationEndpoint);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            _log.Warn($"Propriétés Bluetooth optionnelles refusées ({ex.Message}) : mode réduit");
            return DeviceInformation.CreateWatcher(
                selector,
                [AddressProperty, ConnectedProperty, ContainerProperty],
                DeviceInformationKind.AssociationEndpoint);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _restartTimer?.Dispose();
            StopWatcher();
        }
    }

    private void StopWatcher()
    {
        var watcher = _watcher;
        _watcher = null;
        if (watcher is null)
        {
            return;
        }

        watcher.Added -= OnAdded;
        watcher.Updated -= OnUpdated;
        watcher.Removed -= OnRemoved;
        watcher.EnumerationCompleted -= OnEnumerationCompleted;
        watcher.Stopped -= OnStopped;
        try
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"Arrêt de l'observateur Bluetooth : {ex.Message}");
        }
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation info)
    {
        lock (_gate)
        {
            _devices[info.Id] = info;
        }

        Publish(info);
    }

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        DeviceInformation? info;
        lock (_gate)
        {
            if (!_devices.TryGetValue(update.Id, out info))
            {
                return;
            }

            info.Update(update);
        }

        Publish(info);
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        DeviceInformation? info;
        lock (_gate)
        {
            if (!_devices.Remove(update.Id, out info))
            {
                return;
            }
        }

        if (Address(info) is { } address)
        {
            Safe(() => LinkRemoved?.Invoke(address));
        }
    }

    private void OnEnumerationCompleted(DeviceWatcher sender, object args)
    {
        _log.Info($"Appareils Bluetooth appairés : {_devices.Count}");
        Safe(() => AvailabilityChanged?.Invoke(true));
    }

    private void OnStopped(DeviceWatcher sender, object args)
    {
        // Stopped without being asked: the Bluetooth service was restarted or the radio removed.
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(sender, _watcher))
            {
                return;
            }

            _log.Warn($"Observateur Bluetooth arrêté ({sender.Status}), redémarrage prévu");
            StopWatcher();
            _devices.Clear();
            ScheduleRestart();
        }

        Safe(() => AvailabilityChanged?.Invoke(false));
    }

    private void ScheduleRestart()
    {
        _restartTimer?.Dispose();
        _restartTimer = new System.Threading.Timer(_ => Start(), null, RestartDelay, Timeout.InfiniteTimeSpan);
    }

    private void Publish(DeviceInformation info)
    {
        if (Address(info) is not { } address)
        {
            return;
        }

        // Only peripherals: headphones, phones and watches come and go without concerning us.
        if (TryGetInt(info, MajorClassProperty) is { } major && major != PeripheralMajorClass)
        {
            return;
        }

        var connected = info.Properties.TryGetValue(ConnectedProperty, out var c) && c is true;
        var container = info.Properties.TryGetValue(ContainerProperty, out var g) && g is Guid guid ? guid : (Guid?)null;
        var battery = TryGetInt(info, BatteryProperty);
        var link = new BluetoothLink(address, container, string.IsNullOrWhiteSpace(info.Name) ? null : info.Name, connected, battery is >= 1 and <= 100 ? battery : null);
        Safe(() => LinkChanged?.Invoke(link));
    }

    private static ulong? Address(DeviceInformation info) =>
        info.Properties.TryGetValue(AddressProperty, out var value) ? DevicePaths.TryParseBluetoothAddress(value?.ToString()) : null;

    private static int? TryGetInt(DeviceInformation info, string key)
    {
        if (!info.Properties.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            byte b => b,
            sbyte sb => sb,
            short s => s,
            ushort us => us,
            int i => i,
            uint ui => (int)Math.Min(ui, int.MaxValue),
            long l => (int)Math.Clamp(l, int.MinValue, int.MaxValue),
            ulong ul => (int)Math.Min(ul, int.MaxValue),
            _ => null,
        };
    }

    private void Safe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error("Erreur dans un événement Bluetooth", ex);
        }
    }
}
