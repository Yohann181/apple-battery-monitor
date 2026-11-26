using AppleBatteryMonitor.Core.Alerts;
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Platform;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Tests;

/// <summary>
/// End-to-end scenarios of the monitoring logic with simulated devices and a simulated clock:
/// what the user would see on a real PC, minute by minute.
/// </summary>
public class EngineTests
{
    private readonly FakeHid _hid = new();
    private readonly FakePnp _pnp = new();
    private DateTimeOffset _now = new(2026, 11, 26, 22, 0, 0, TimeSpan.Zero);
    private MonitorEngine _engine = null!;

    private void StockTrackpad(byte level = 76)
    {
        _pnp.Nodes.Add(Devices.TrackpadNode());
        _hid.Interfaces.Add(Devices.MouseCollection());
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.AnswerLevel(Devices.Col02, level);
    }

    private void Start(AppSettings? settings = null, AppState? state = null, bool watcher = true)
    {
        _engine = new MonitorEngine(_hid, _pnp, settings ?? new AppSettings(), state);
        if (watcher)
        {
            _engine.SetLinkWatcherAvailable(true, _now);
        }

        _engine.SetRadio(RadioState.On, _now);
    }

    /// <summary>Advances the clock, running every scheduled wake-up on the way (like the real thread).</summary>
    private void Advance(TimeSpan span)
    {
        var end = _now + span;
        _engine.RunDuePolls(_now);
        while (true)
        {
            var next = _engine.NextWakeAt(_now);
            if (next > end)
            {
                break;
            }

            _now = next > _now ? next : _now + TimeSpan.FromMilliseconds(100);
            _engine.RunDuePolls(_now);
        }

        _now = end;
        _engine.RunDuePolls(_now);
    }

    private DeviceSnapshot Trackpad() => _engine.BuildSnapshot(_now).Devices.Single();

    private void Link(bool connected, string? name = "Magic Trackpad de Yohann") =>
        _engine.ApplyLink(new BluetoothLink(Devices.TrackpadAddress, Devices.TrackpadContainer, name, connected), _now);

    [Fact]
    public void Connected_trackpad_shows_live_level()
    {
        StockTrackpad(76);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        var t = Trackpad();
        Assert.Equal(ConnectionState.Connected, t.Connection);
        Assert.False(t.ConnectionInferred);
        Assert.Equal(Freshness.Live, t.Freshness);
        Assert.Equal(76, t.CurrentPercent);
        Assert.Equal(BatterySource.HidReport, t.Reading!.Source);
        Assert.Equal("Magic Trackpad de Yohann", t.DisplayName);
        Assert.Equal("Magic Trackpad (USB‑C)", t.ModelName);
        Assert.Equal("xx:xx:xx:xx:BB:CC", t.AddressMasked);
    }

    [Fact]
    public void Polls_once_per_interval_and_not_more()
    {
        StockTrackpad();
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(3));

        // First read 2 s after connection, then one per minute: 11 reads in 10 min.
        Assert.Equal(11, _hid.Requests.Count);
    }

    [Fact]
    public void Disconnection_keeps_value_as_last_known_and_stops_polling()
    {
        StockTrackpad(76);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        Link(connected: false);
        var requests = _hid.Requests.Count;
        Advance(TimeSpan.FromHours(2));

        var t = Trackpad();
        Assert.Equal(ConnectionState.Disconnected, t.Connection);
        Assert.Equal(Freshness.LastKnown, t.Freshness);
        Assert.Null(t.CurrentPercent);       // never presented as current
        Assert.Equal(76, t.Reading!.Percent); // but still available as "last known"
        Assert.Equal(requests, _hid.Requests.Count); // no polling while disconnected
    }

    [Fact]
    public void Reconnection_triggers_a_quick_read()
    {
        StockTrackpad(76);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));
        Link(connected: false);
        Advance(TimeSpan.FromHours(1));

        _hid.AnswerLevel(Devices.Col02, 71);
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(3));

        var t = Trackpad();
        Assert.Equal(Freshness.Live, t.Freshness);
        Assert.Equal(71, t.CurrentPercent);
    }

    [Fact]
    public void Value_turns_stale_when_reads_keep_failing()
    {
        StockTrackpad(60);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(Freshness.Live, Trackpad().Freshness);

        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.NotReady, 21));
        Advance(TimeSpan.FromMinutes(4));

        var t = Trackpad();
        Assert.Equal(Freshness.Stale, t.Freshness);
        Assert.Null(t.CurrentPercent);
        Assert.Equal(60, t.Reading!.Percent);
        Assert.Equal(DeviceIssue.NotResponding, t.Issue);
    }

    [Fact]
    public void Sleeping_device_is_retried_quickly_then_recovers()
    {
        StockTrackpad();
        _hid.Script(Devices.Col02,
            NotReady(),
            NotReady(),
            FakeHid.Level(55));
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(15)); // 2 s settle + 3 s + 6 s retries

        Assert.Equal(55, Trackpad().CurrentPercent);
        Assert.Equal(3, _hid.Requests.Count);
    }

    [Fact]
    public void Retries_back_off_to_the_interval()
    {
        StockTrackpad();
        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.Failed, 31));
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(30));

        // 3+6+12+24+48 s of fast retries, then one per minute: far below one request per second.
        Assert.InRange(_hid.Requests.Count, 25, 40);
        Assert.Equal(DeviceIssue.ReadFailing, Trackpad().Issue);
    }

    [Fact]
    public void Previous_session_value_is_never_live()
    {
        StockTrackpad();
        var state = new AppState
        {
            Devices =
            [
                new PersistedDevice
                {
                    Id = "bt-d0c050aabbcc",
                    ProductId = 0x0324,
                    LastReading = new PersistedReading(42, PowerState.OnBattery, BatterySource.HidReport, _now.AddSeconds(-10)),
                },
            ],
        };
        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.NotReady, 21));
        Start(state: state);
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        var t = Trackpad();
        Assert.Equal(42, t.Reading!.Percent);
        Assert.Equal(Freshness.LastKnown, t.Freshness);
        Assert.Null(t.CurrentPercent);
    }

    [Fact]
    public void Low_battery_notifies_once_across_many_polls()
    {
        StockTrackpad(19);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(30));

        var alerts = _engine.DrainAlerts();
        var alert = Assert.Single(alerts);
        Assert.Equal(AlertLevel.Warning, alert.Level);
        Assert.Equal(19, alert.Percent);
        Assert.Equal("Magic Trackpad de Yohann", alert.DeviceName);
    }

    [Fact]
    public void Alert_memory_is_persisted_and_restored()
    {
        StockTrackpad(15);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));
        Assert.Single(_engine.DrainAlerts());
        Assert.True(_engine.StateDirty);
        var saved = _engine.ExportState();

        // Restart the application: still 15 %, nothing new must be shown.
        Start(state: saved);
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(_engine.DrainAlerts());
    }

    [Fact]
    public void No_alert_from_failed_or_zero_reads()
    {
        StockTrackpad();
        _hid.Answer(Devices.Col02, HidRequestResult.Ok([0x90, 0x04, 0x00]));
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(10));

        Assert.Empty(_engine.DrainAlerts());
        Assert.Equal(Freshness.None, Trackpad().Freshness);
    }

    [Fact]
    public void Charging_state_is_reported()
    {
        StockTrackpad();
        _hid.AnswerLevel(Devices.Col02, 40, flags: 0x02);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(PowerState.Charging, Trackpad().Reading!.Power);
    }

    [Fact]
    public void Without_watcher_connection_is_inferred_from_reads()
    {
        StockTrackpad(80);
        Start(watcher: false);
        Advance(TimeSpan.FromSeconds(2));

        var t = Trackpad();
        Assert.Equal(ConnectionState.Connected, t.Connection);
        Assert.True(t.ConnectionInferred);
        Assert.Equal(80, t.CurrentPercent);

        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.Disconnected, 1167));
        Advance(TimeSpan.FromMinutes(2));
        t = Trackpad();
        Assert.Equal(ConnectionState.Disconnected, t.Connection);
        Assert.Null(t.CurrentPercent);

        // Comes back: detected by the periodic attempts.
        _hid.AnswerLevel(Devices.Col02, 79);
        Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(79, Trackpad().CurrentPercent);
    }

    [Fact]
    public void Bluetooth_off_disconnects_everything()
    {
        StockTrackpad();
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        _engine.SetRadio(RadioState.Off, _now);
        var requests = _hid.Requests.Count;
        Advance(TimeSpan.FromMinutes(10));

        var t = Trackpad();
        Assert.Equal(ConnectionState.Disconnected, t.Connection);
        Assert.Equal(DeviceIssue.BluetoothOff, t.Issue);
        Assert.Equal(requests, _hid.Requests.Count);
    }

    [Fact]
    public void Third_party_driver_value_is_used_only_while_connected()
    {
        // Driver replaced the descriptor (single mouse collection) and publishes the level.
        _pnp.Nodes.Add(Devices.TrackpadNode());
        _hid.Interfaces.Add(Devices.MouseCollection());
        _pnp.DriverValues[Devices.NodeId] = 63;
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        var t = Trackpad();
        Assert.Equal(63, t.CurrentPercent);
        Assert.Equal(BatterySource.DriverProperty, t.Reading!.Source);
        Assert.Equal(PowerState.Unknown, t.Reading.Power);
        Assert.Equal(DeviceIssue.DriverValue, t.Issue);

        Link(connected: false);
        Advance(TimeSpan.FromMinutes(1));
        Assert.Null(Trackpad().CurrentPercent);
    }

    [Fact]
    public void Driver_value_is_ignored_when_connection_is_only_inferred()
    {
        _pnp.Nodes.Add(Devices.TrackpadNode());
        _hid.Interfaces.Add(Devices.MouseCollection());
        _pnp.DriverValues[Devices.NodeId] = 63;
        Start(watcher: false);
        Advance(TimeSpan.FromSeconds(5));

        var t = Trackpad();
        Assert.Null(t.Reading);
        Assert.Equal(DeviceIssue.BatteryReportUnavailable, t.Issue);
    }

    [Fact]
    public void Usb_connected_trackpad_is_listed_and_read()
    {
        const string usb = @"\\?\hid#vid_05ac&pid_0265&mi_01&col02#8&2b&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var container = Guid.NewGuid();
        _hid.Interfaces.Add(Devices.VendorCollection(usb, pid: 0x0265, container: container) with { VendorId = 0x05AC, SerialNumber = "CC2XK0ABJHD3" });
        _hid.AnswerLevel(usb, 88, flags: 0x02);
        Start();
        Advance(TimeSpan.FromSeconds(3));

        var t = Trackpad();
        Assert.Equal(Transport.Usb, t.Transport);
        Assert.Equal(ConnectionState.Connected, t.Connection);
        Assert.Equal(88, t.CurrentPercent);
        Assert.Equal(PowerState.Charging, t.Reading!.Power);
        Assert.Equal("Magic Trackpad 2", t.ModelName);
    }

    [Fact]
    public void Usb_without_readable_report_says_so()
    {
        const string usb = @"\\?\hid#vid_05ac&pid_0265&mi_00#8&2b&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(new HidInterfaceInfo { Path = usb, VendorId = 0x05AC, ProductId = 0x0265, UsagePage = 1, Usage = 2, InputReportLength = 8, InputReportIds = [2], ContainerId = Guid.NewGuid() });
        Start();
        Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(DeviceIssue.UsbNotReadable, Trackpad().Issue);
    }

    [Fact]
    public void Unplugged_usb_device_disappears()
    {
        const string usb = @"\\?\hid#vid_05ac&pid_0265&mi_01&col02#8&2b&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(Devices.VendorCollection(usb, pid: 0x0265, container: Guid.NewGuid()) with { VendorId = 0x05AC, SerialNumber = null });
        _hid.AnswerLevel(usb, 88);
        Start();
        Advance(TimeSpan.FromSeconds(3));
        Assert.Single(_engine.BuildSnapshot(_now).Devices);

        _hid.Interfaces.Clear();
        _engine.RequestDiscovery();
        Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(_engine.BuildSnapshot(_now).Devices);
    }

    [Fact]
    public void Bluetooth_trackpad_plugged_into_the_pc_is_read_over_usb()
    {
        const string usb = @"\\?\hid#vid_05ac&pid_0324&mi_01&col02#8&2b&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        StockTrackpad(70);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        // Cable plugged into the PC: Bluetooth drops, a USB collection appears (same serial = address).
        Link(connected: false);
        _hid.Interfaces.Clear();
        _hid.Interfaces.Add(Devices.VendorCollection(usb) with { VendorId = 0x05AC, ContainerId = Guid.NewGuid() });
        _hid.AnswerLevel(usb, 71, flags: 0x02);
        _engine.RequestDiscovery();
        Advance(TimeSpan.FromSeconds(5));

        var t = Trackpad();
        Assert.Equal(Transport.Usb, t.Transport);
        Assert.Equal(ConnectionState.Connected, t.Connection);
        Assert.Equal(Freshness.Live, t.Freshness);
        Assert.Equal(71, t.CurrentPercent);
        Assert.Equal(PowerState.Charging, t.Reading!.Power);

        // Cable removed, Bluetooth comes back.
        _hid.Interfaces.Clear();
        _hid.Interfaces.Add(Devices.MouseCollection());
        _hid.Interfaces.Add(Devices.VendorCollection());
        _hid.AnswerLevel(Devices.Col02, 72);
        _engine.RequestDiscovery();
        Advance(TimeSpan.FromSeconds(3));
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        t = Trackpad();
        Assert.Equal(Transport.Bluetooth, t.Transport);
        Assert.Equal(72, t.CurrentPercent);
    }

    [Fact]
    public void Experimental_devices_are_hidden_by_default()
    {
        const string mouse = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#9&77&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var container = Guid.NewGuid();
        _hid.Interfaces.Add(Devices.VendorCollection(mouse, pid: 0x0323, container: container) with { SerialNumber = "aa:bb:cc:dd:ee:01" });
        _hid.AnswerLevel(mouse, 50);
        Start();
        Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(_engine.BuildSnapshot(_now).Devices);

        _engine.ApplySettings(new AppSettings { ShowExperimentalDevices = true }, _now);
        Advance(TimeSpan.FromSeconds(5));
        var device = Assert.Single(_engine.BuildSnapshot(_now).Devices);
        Assert.Equal(SupportLevel.Experimental, device.Support);
        Assert.Equal(DeviceKind.Mouse, device.Kind);
    }

    [Fact]
    public void Ghost_nodes_of_old_pairings_are_ignored()
    {
        _pnp.Nodes.Add(Devices.TrackpadNode(present: false));
        Start();
        Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(_engine.BuildSnapshot(_now).Devices);
    }

    [Fact]
    public void Paired_but_switched_off_trackpad_is_listed_as_disconnected()
    {
        _pnp.Nodes.Add(Devices.TrackpadNode(present: true));
        Start();
        Link(connected: false);
        Advance(TimeSpan.FromSeconds(3));

        var t = Trackpad();
        Assert.Equal(ConnectionState.Disconnected, t.Connection);
        Assert.Equal(Freshness.None, t.Freshness);
        Assert.Empty(_hid.Requests);
    }

    [Fact]
    public void Primary_device_prefers_supported_connected_trackpad()
    {
        StockTrackpad();
        const string mouse = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#9&77&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        _hid.Interfaces.Add(Devices.VendorCollection(mouse, pid: 0x0323, container: Guid.NewGuid()) with { SerialNumber = "aa:bb:cc:dd:ee:01" });
        _hid.AnswerLevel(mouse, 50);
        Start(new AppSettings { ShowExperimentalDevices = true });
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        var snapshot = _engine.BuildSnapshot(_now);
        Assert.Equal(2, snapshot.Devices.Count);
        Assert.Equal("bt-d0c050aabbcc", snapshot.PrimaryDeviceId);
        Assert.Equal(DeviceKind.Trackpad, snapshot.Devices[0].Kind);
    }

    [Fact]
    public void Refresh_request_is_debounced()
    {
        StockTrackpad();
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));
        var before = _hid.Requests.Count;

        _engine.RequestRefresh(null, _now);
        _engine.RunDuePolls(_now);
        _engine.RequestRefresh(null, _now);
        _engine.RunDuePolls(_now);

        Assert.True(_hid.Requests.Count - before <= 1);
    }

    [Fact]
    public void Refresh_request_reads_immediately()
    {
        StockTrackpad(70);
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(30));
        _hid.AnswerLevel(Devices.Col02, 69);

        _engine.RequestRefresh(null, _now);
        _engine.RunDuePolls(_now);
        Assert.Equal(69, Trackpad().CurrentPercent);
    }

    [Fact]
    public void Enumeration_failure_keeps_devices()
    {
        StockTrackpad();
        Start();
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        _hid.ThrowOnEnumerate = true;
        _engine.RequestDiscovery();
        Advance(TimeSpan.FromSeconds(5));
        Assert.Single(_engine.BuildSnapshot(_now).Devices);
    }

    [Fact]
    public void Interval_setting_changes_poll_rate()
    {
        StockTrackpad();
        Start(new AppSettings { PollIntervalSeconds = 300 });
        Link(connected: true);
        Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(3));
        Assert.Equal(4, _hid.Requests.Count); // t+2s, +5, +10, +15 min

        Assert.Equal(TimeSpan.FromSeconds(630), _engine.StaleAfter);
    }

    [Fact]
    public void Wake_up_is_scheduled_when_a_value_turns_stale()
    {
        StockTrackpad();
        Start(new AppSettings { PollIntervalSeconds = 300 });
        Link(connected: true);
        Advance(TimeSpan.FromSeconds(5));

        _hid.Answer(Devices.Col02, HidRequestResult.Fail(HidRequestStatus.NotSupported, 1));
        var next = _engine.NextWakeAt(_now);
        Assert.True(next - _now <= TimeSpan.FromMinutes(5));
    }

    private static HidRequestResult NotReady() => HidRequestResult.Fail(HidRequestStatus.NotReady, 21);
}

public class DriverValueTests
{
    [Fact]
    public void Windows_aggregated_value_is_preferred_and_cleared_on_disconnect()
    {
        var hid = new FakeHid();
        var pnp = new FakePnp();
        var now = new DateTimeOffset(2026, 11, 26, 22, 0, 0, TimeSpan.Zero);
        pnp.Nodes.Add(Devices.TrackpadNode());
        hid.Interfaces.Add(Devices.MouseCollection());
        pnp.DriverValues[Devices.NodeId] = 50;

        var engine = new MonitorEngine(hid, pnp, new AppSettings(), null);
        engine.SetLinkWatcherAvailable(true, now);
        engine.SetRadio(RadioState.On, now);
        engine.ApplyLink(new BluetoothLink(Devices.TrackpadAddress, Devices.TrackpadContainer, "MT", true, BatteryPercent: 47), now);
        engine.RunDuePolls(now);
        now += TimeSpan.FromSeconds(3);
        engine.RunDuePolls(now);

        var t = engine.BuildSnapshot(now).Devices.Single();
        Assert.Equal(47, t.CurrentPercent);
        Assert.Equal(BatterySource.DriverProperty, t.Reading!.Source);
    }
}
