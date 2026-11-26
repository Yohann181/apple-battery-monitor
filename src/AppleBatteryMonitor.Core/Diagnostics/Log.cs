using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AppleBatteryMonitor.Core.Diagnostics;

/// <summary>Minimal logging contract used across the application.</summary>
public interface ILog
{
    void Info(string message);

    void Warn(string message);

    void Error(string message, Exception? exception = null);
}

/// <summary>Discards everything (tests, or before the log file is available).</summary>
public sealed class NullLog : ILog
{
    public static NullLog Instance { get; } = new();

    public void Info(string message)
    {
    }

    public void Warn(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}

/// <summary>
/// Thread-safe text log with size-based rotation (one previous file kept). Bluetooth addresses are
/// masked before anything is written, so a log can be shared in a bug report.
/// </summary>
public sealed class FileLog : ILog, IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly TimeProvider _time;
    private StreamWriter? _writer;
    private bool _disabled;

    public FileLog(string path, long maxBytes = 512 * 1024, TimeProvider? time = null)
    {
        _path = path;
        _maxBytes = maxBytes;
        _time = time ?? TimeProvider.System;
    }

    public string FilePath => _path;

    public void Info(string message) => Write("INFO ", message, null);

    public void Warn(string message) => Write("WARN ", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder(128)
            .Append(_time.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ')
            .Append(Redaction.MaskAddresses(message));
        if (exception is not null)
        {
            line.Append(" | ").Append(Redaction.MaskAddresses(exception.ToString()));
        }

        lock (_gate)
        {
            if (_disabled)
            {
                return;
            }

            try
            {
                EnsureWriter();
                _writer!.WriteLine(line.ToString());
                _writer.Flush();
                if (_writer.BaseStream.Length > _maxBytes)
                {
                    Rotate();
                }
            }
            catch (IOException)
            {
                // Logging must never take the application down (disk full, file locked…).
                _disabled = true;
            }
            catch (UnauthorizedAccessException)
            {
                _disabled = true;
            }
        }
    }

    private void EnsureWriter()
    {
        if (_writer is not null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false));
    }

    private void Rotate()
    {
        _writer?.Dispose();
        _writer = null;
        var previous = _path + ".1";
        File.Move(_path, previous, overwrite: true);
    }
}

/// <summary>Removes identifying data from text before it is logged or exported.</summary>
public static partial class Redaction
{
    /// <summary>
    /// Masks the first four bytes of every Bluetooth address, whatever its spelling
    /// ("d0:c0:50:aa:bb:cc", "D0C050AABBCC" inside an instance id…). The last two bytes are kept
    /// so two devices can still be told apart in a log.
    /// </summary>
    public static string MaskAddresses(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        text = SeparatedAddressRegex().Replace(text, m => "xx:xx:xx:xx:" + m.Groups[5].Value + ":" + m.Groups[6].Value);
        return BareAddressRegex().Replace(text, m => m.Groups[1].Value + "xxxxxxxx" + m.Groups[2].Value[8..]);
    }

    /// <summary>Masked rendering of an address for display in diagnostics.</summary>
    public static string MaskAddress(ulong address)
    {
        var s = address.ToString("X12", CultureInfo.InvariantCulture);
        return "xx:xx:xx:xx:" + s[8..10] + ":" + s[10..12];
    }

    [GeneratedRegex(@"\b([0-9A-F]{2})[:-]([0-9A-F]{2})[:-]([0-9A-F]{2})[:-]([0-9A-F]{2})[:-]([0-9A-F]{2})[:-]([0-9A-F]{2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeparatedAddressRegex();

    // 12 hex digits delimited by '&', '_', '#', '\', whitespace or string bounds (instance ids, serials).
    [GeneratedRegex(@"(^|[&_#\\\s=])([0-9A-F]{12})(?=$|[&_#\\\s,;)])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareAddressRegex();
}
