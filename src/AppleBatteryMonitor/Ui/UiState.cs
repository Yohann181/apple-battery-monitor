using System.Text.Json;
using System.Text.Json.Serialization;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;
using AppleBatteryMonitor.Core.Settings;
using AppleBatteryMonitor.Services;

namespace AppleBatteryMonitor.Ui;

// Data contracts between the host and the page (see wwwroot/app.js). Source-generated JSON:
// no reflection, enums as their names.

internal sealed record UiReading(int Percent, string Power, string Source, DateTimeOffset At);

internal sealed record UiDevice(
    string Id,
    string Name,
    string Model,
    string Kind,
    string Support,
    string Transport,
    string? Address,
    string Connection,
    bool ConnectionInferred,
    DateTimeOffset? ConnectionChangedAt,
    UiReading? Reading,
    string Freshness,
    string Band,
    string Issue,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? NextPollAt);

internal sealed record UiApp(string Version, bool Portable);

internal sealed record UiAutostart(bool Enabled, bool BlockedByTaskManager, bool Available);

internal sealed record UiStateMessage(
    string Type,
    DateTimeOffset Now,
    UiApp App,
    AppSettings Settings,
    UiAutostart Autostart,
    string Radio,
    bool Watcher,
    int PollIntervalSeconds,
    string? PrimaryId,
    IReadOnlyList<UiDevice> Devices,
    string? NotificationsBlocked);

internal sealed record UiSimpleMessage(string Type, string? Text = null);

/// <summary>Command sent by the page.</summary>
internal sealed class UiCommand
{
    public string Type { get; set; } = string.Empty;

    public AppSettings? Settings { get; set; }

    public bool? Enabled { get; set; }

    public string? Id { get; set; }

    public double? Height { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(UiStateMessage))]
[JsonSerializable(typeof(UiSimpleMessage))]
[JsonSerializable(typeof(UiCommand))]
internal sealed partial class UiJsonContext : JsonSerializerContext;

internal static class UiState
{
    public static string Build(MonitorSnapshot snapshot, AppSettings settings, AutostartStatus autostart, string? notificationsBlocked)
    {
        var message = new UiStateMessage(
            "state",
            DateTimeOffset.UtcNow,
            new UiApp(AppInfo.Version, !AppInfo.IsRunningInstalled),
            settings,
            new UiAutostart(autostart.Enabled, autostart.BlockedByTaskManager, autostart.Available),
            snapshot.Radio.ToString(),
            snapshot.LinkWatcherAvailable,
            snapshot.PollIntervalSeconds,
            snapshot.PrimaryDeviceId,
            snapshot.Devices.Select(ToUi).ToList(),
            notificationsBlocked);
        return JsonSerializer.Serialize(message, UiJsonContext.Default.UiStateMessage);
    }

    public static string Simple(string type, string? text = null) =>
        JsonSerializer.Serialize(new UiSimpleMessage(type, text), UiJsonContext.Default.UiSimpleMessage);

    public static UiCommand? ParseCommand(string json, ILog log)
    {
        try
        {
            return JsonSerializer.Deserialize(json, UiJsonContext.Default.UiCommand);
        }
        catch (JsonException ex)
        {
            log.Warn($"Message de l'interface illisible : {ex.Message}");
            return null;
        }
    }

    private static UiDevice ToUi(DeviceSnapshot d) => new(
        d.Id,
        d.DisplayName,
        d.ModelName,
        d.Kind.ToString(),
        d.Support.ToString(),
        d.Transport.ToString(),
        d.AddressMasked,
        d.Connection.ToString(),
        d.ConnectionInferred,
        d.ConnectionChangedAt,
        d.Reading is { } r ? new UiReading(r.Percent, r.Power.ToString(), r.Source.ToString(), r.Timestamp) : null,
        d.Freshness.ToString(),
        d.Band.ToString(),
        d.Issue.ToString(),
        d.LastAttemptAt,
        d.NextPollAt);
}
