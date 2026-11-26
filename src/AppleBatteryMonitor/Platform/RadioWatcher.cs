using AppleBatteryMonitor.Core.Diagnostics;
using Windows.Devices.Radios;
using RadioState = AppleBatteryMonitor.Core.Platform.RadioState;
using WinRadioState = Windows.Devices.Radios.RadioState;

namespace AppleBatteryMonitor.Platform;

/// <summary>Follows the state of the PC's Bluetooth radio (on, off, absent).</summary>
internal sealed class RadioWatcher : IDisposable
{
    private readonly ILog _log;
    private Radio? _radio;
    private RadioState _state = RadioState.Unknown;
    private bool _disposed;

    public RadioWatcher(ILog log)
    {
        _log = log;
    }

    public event Action<RadioState>? StateChanged;

    public RadioState State => _state;

    /// <summary>(Re)discovers the Bluetooth radio. Safe to call again after a device change.</summary>
    public async Task RefreshAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bluetooth = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (_disposed)
            {
                return;
            }

            if (!ReferenceEquals(bluetooth, _radio))
            {
                if (_radio is not null)
                {
                    _radio.StateChanged -= OnRadioStateChanged;
                }

                _radio = bluetooth;
                if (_radio is not null)
                {
                    _radio.StateChanged += OnRadioStateChanged;
                }
            }

            Update(_radio is null ? RadioState.Missing : Map(_radio.State));
        }
        catch (Exception ex)
        {
            _log.Warn($"État de la radio Bluetooth inconnu : {ex.Message}");
            Update(RadioState.Unknown);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_radio is not null)
        {
            _radio.StateChanged -= OnRadioStateChanged;
        }
    }

    private void OnRadioStateChanged(Radio sender, object args) => Update(Map(sender.State));

    private void Update(RadioState state)
    {
        if (_state == state)
        {
            return;
        }

        _log.Info($"Radio Bluetooth : {_state} → {state}");
        _state = state;
        try
        {
            StateChanged?.Invoke(state);
        }
        catch (Exception ex)
        {
            _log.Error("Erreur après changement d'état de la radio", ex);
        }
    }

    private static RadioState Map(WinRadioState state) => state switch
    {
        WinRadioState.On => RadioState.On,
        WinRadioState.Off or WinRadioState.Disabled => RadioState.Off,
        _ => RadioState.Unknown,
    };
}
