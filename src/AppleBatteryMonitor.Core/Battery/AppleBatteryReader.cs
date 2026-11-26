using AppleBatteryMonitor.Core.Platform;

namespace AppleBatteryMonitor.Core.Battery;

/// <summary>Why a read produced no level.</summary>
public enum ReadFailure
{
    None,

    /// <summary>The device did not answer in time or is asleep; it usually answers a few seconds later.</summary>
    NotReady,

    /// <summary>The device is no longer reachable.</summary>
    Disconnected,

    /// <summary>
    /// The device has HID collections but none answers report 0x90 — typically because a
    /// third-party driver replaced the HID descriptor (the vendor collection is gone).
    /// </summary>
    NoReadableCollection,

    /// <summary>Windows exposes no HID collection for the device right now.</summary>
    NoInterfaces,

    /// <summary>Answers were received but none contained a valid level.</summary>
    InvalidData,

    /// <summary>Other errors (see the attempt log).</summary>
    Error,
}

/// <summary>One request sent to one collection, for diagnostics.</summary>
public sealed record ReadAttempt(
    ushort UsagePage,
    ushort Usage,
    int ReportLength,
    HidRequestStatus Status,
    int Win32Error,
    string? Bytes,
    ReportDecodeStatus? Decode);

/// <summary>Result of <see cref="AppleBatteryReader.Read"/>.</summary>
public sealed record ReadResult(
    DecodedBatteryReport? Report,
    ReadFailure Failure,
    string? SuccessfulPath,
    IReadOnlyList<ReadAttempt> Attempts)
{
    public bool Succeeded => Report is { IsValid: true };
}

/// <summary>
/// Reads the battery report from a device's HID collections, trying the most likely collection
/// first and stopping as soon as the answer says something about the device itself (asleep,
/// gone) rather than about one collection.
/// </summary>
public sealed class AppleBatteryReader
{
    /// <summary>Time limit for one request. A sleeping device needs about a second to wake.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);

    private readonly IHidPlatform _hid;

    public AppleBatteryReader(IHidPlatform hid)
    {
        _hid = hid;
    }

    /// <summary>
    /// Orders the collections by how likely they are to carry report 0x90, dropping the ones that
    /// certainly do not. Public for tests and for the diagnostic report.
    /// </summary>
    public static IReadOnlyList<HidInterfaceInfo> OrderCandidates(IEnumerable<HidInterfaceInfo> interfaces, string? preferredPath)
    {
        var list = new List<(HidInterfaceInfo Info, int Rank)>();
        foreach (var info in interfaces)
        {
            var rank = Rank(info, preferredPath);
            if (rank >= 0)
            {
                list.Add((info, rank));
            }
        }

        return list
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Info.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Info)
            .ToList();
    }

    /// <summary>Reads the battery of one device.</summary>
    public ReadResult Read(IReadOnlyCollection<HidInterfaceInfo> interfaces, string? preferredPath)
    {
        if (interfaces.Count == 0)
        {
            return new ReadResult(null, ReadFailure.NoInterfaces, null, []);
        }

        var candidates = OrderCandidates(interfaces, preferredPath);
        if (candidates.Count == 0)
        {
            return new ReadResult(null, ReadFailure.NoReadableCollection, null, []);
        }

        var attempts = new List<ReadAttempt>(candidates.Count);
        var sawInvalidData = false;
        var sawError = false;

        foreach (var candidate in candidates)
        {
            var length = Math.Max(candidate.InputReportLength, AppleBatteryReport.MinimumLength);
            var result = _hid.GetInputReport(candidate.Path, AppleBatteryReport.ReportId, length, RequestTimeout);

            if (result.Status == HidRequestStatus.Success)
            {
                var decoded = AppleBatteryReport.Decode(result.Data);
                attempts.Add(new ReadAttempt(candidate.UsagePage, candidate.Usage, length, result.Status, 0,
                    AppleBatteryReport.Hex(result.Data), decoded.Status));

                if (decoded.IsValid)
                {
                    return new ReadResult(decoded, ReadFailure.None, candidate.Path, attempts);
                }

                if (decoded.Status == ReportDecodeStatus.EmptyLevel)
                {
                    // The firmware has not filled the report yet (just woke up / just connected):
                    // a device-level condition, retry later rather than trying other collections.
                    return new ReadResult(decoded, ReadFailure.NotReady, null, attempts);
                }

                sawInvalidData = true;
                continue;
            }

            attempts.Add(new ReadAttempt(candidate.UsagePage, candidate.Usage, length, result.Status, result.Win32Error, null, null));

            switch (result.Status)
            {
                case HidRequestStatus.NotReady:
                case HidRequestStatus.Timeout:
                    return new ReadResult(null, ReadFailure.NotReady, null, attempts);
                case HidRequestStatus.Disconnected:
                    return new ReadResult(null, ReadFailure.Disconnected, null, attempts);
                case HidRequestStatus.Failed:
                    sawError = true;
                    break;
                case HidRequestStatus.NotSupported:
                case HidRequestStatus.AccessDenied:
                default:
                    break;
            }
        }

        var failure = sawInvalidData ? ReadFailure.InvalidData
            : sawError ? ReadFailure.Error
            : ReadFailure.NoReadableCollection;
        return new ReadResult(null, failure, null, attempts);
    }

    private static int Rank(HidInterfaceInfo info, string? preferredPath)
    {
        if (preferredPath is not null && string.Equals(info.Path, preferredPath, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (info.InputReportLength is > 0 and < AppleBatteryReport.MinimumLength)
        {
            return -1; // cannot hold a 3-byte report
        }

        if (info.DeclaresInputReport(AppleBatteryReport.ReportId))
        {
            return info.IsVendorDefined ? 1 : 2;
        }

        if (info.InputReportIds.Count > 0)
        {
            // The caps list the report ids that carry data fields. A report made only of constant
            // fields would not be listed, so this is a strong hint rather than a proof: try such
            // collections last instead of never. Windows rejects an unknown report id locally and
            // instantly, so the cost is negligible.
            return info.IsSystemReserved ? -1 : 5;
        }

        if (info.IsVendorDefined)
        {
            return 3;
        }

        // Mouse/keyboard collections refuse requests from applications; anything else is a long shot.
        return info.IsSystemReserved ? -1 : 4;
    }
}
