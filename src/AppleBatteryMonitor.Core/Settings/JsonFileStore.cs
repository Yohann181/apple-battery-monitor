using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Core.Monitoring;

namespace AppleBatteryMonitor.Core.Settings;

/// <summary>Source-generated JSON contracts (no reflection: fast start-up, trimming-safe).</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(AppState))]
internal sealed partial class StoreJsonContext : JsonSerializerContext;

/// <summary>
/// Loads and saves one JSON document. Writes are atomic (temporary file + rename), so a crash or
/// a power cut never leaves a half-written file; an unreadable file is set aside with a
/// timestamped name instead of being silently overwritten.
/// </summary>
public sealed class JsonFileStore<T>
    where T : class
{
    private readonly string _path;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly ILog _log;
    private readonly object _gate = new();

    private JsonFileStore(string path, JsonTypeInfo<T> typeInfo, ILog log)
    {
        _path = path;
        _typeInfo = typeInfo;
        _log = log;
    }

    public string FilePath => _path;

    /// <summary>Loads the document, or returns <paramref name="fallback"/> if it is missing or unreadable.</summary>
    public T Load(Func<T> fallback)
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    return fallback();
                }

                using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return JsonSerializer.Deserialize(stream, _typeInfo) ?? fallback();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                var aside = _path + ".corrompu-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                _log.Error($"Fichier illisible, mis de côté sous {Path.GetFileName(aside)}", ex);
                TryMove(_path, aside);
                return fallback();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Error($"Lecture impossible de {Path.GetFileName(_path)}", ex);
                return fallback();
            }
        }
    }

    /// <summary>Saves the document atomically. Returns false (and logs) on failure.</summary>
    public bool Save(T value)
    {
        lock (_gate)
        {
            var temp = _path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, value, _typeInfo);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temp, _path, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _log.Error($"Enregistrement impossible de {Path.GetFileName(_path)}", ex);
                TryDelete(temp);
                return false;
            }
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static JsonFileStore<T> Create(string path, JsonTypeInfo<T> typeInfo, ILog log) => new(path, typeInfo, log);
}

/// <summary>Factory for the application's two stores.</summary>
public static class Stores
{
    public static JsonFileStore<AppSettings> Settings(string directory, ILog log) =>
        JsonFileStore<AppSettings>.Create(Path.Combine(directory, "settings.json"), StoreJsonContext.Default.AppSettings, log);

    public static JsonFileStore<AppState> State(string directory, ILog log) =>
        JsonFileStore<AppState>.Create(Path.Combine(directory, "state.json"), StoreJsonContext.Default.AppState, log);

    /// <summary>Serializes settings for the interface bridge with the same contract as the file.</summary>
    public static string ToJson(AppSettings settings) => JsonSerializer.Serialize(settings, StoreJsonContext.Default.AppSettings);

    public static AppSettings? SettingsFromJson(string json) => JsonSerializer.Deserialize(json, StoreJsonContext.Default.AppSettings);
}
