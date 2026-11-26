using System.Globalization;
using System.Text.RegularExpressions;

namespace AppleBatteryMonitor.Core.Devices;

/// <summary>How a peripheral is attached to the PC.</summary>
public enum Transport
{
    Unknown,
    Bluetooth,
    BluetoothLowEnergy,
    Usb,
}

/// <summary>
/// Parsing helpers for Windows device paths and instance ids. Kept pure (no Win32) so they are
/// unit-tested on any OS.
/// </summary>
public static partial class DevicePaths
{
    /// <summary>Bluetooth Classic HID service UUID, present in every BTHENUM HID id.</summary>
    public const string BluetoothHidServiceUuid = "00001124-0000-1000-8000-00805f9b34fb";

    /// <summary>HID over GATT service UUID, present in Bluetooth LE HID ids.</summary>
    public const string HidOverGattServiceUuid = "00001812-0000-1000-8000-00805f9b34fb";

    /// <summary>Works out the transport from a HID interface path or a device instance id.</summary>
    public static Transport GetTransport(string? pathOrInstanceId)
    {
        if (string.IsNullOrEmpty(pathOrInstanceId))
        {
            return Transport.Unknown;
        }

        if (pathOrInstanceId.Contains(BluetoothHidServiceUuid, StringComparison.OrdinalIgnoreCase))
        {
            return Transport.Bluetooth;
        }

        if (pathOrInstanceId.Contains(HidOverGattServiceUuid, StringComparison.OrdinalIgnoreCase))
        {
            return Transport.BluetoothLowEnergy;
        }

        // USB HID collections look like "\\?\hid#vid_05ac&pid_0265&mi_01&col02#..."
        if (UsbVidPidRegex().IsMatch(pathOrInstanceId))
        {
            return Transport.Usb;
        }

        return Transport.Unknown;
    }

    /// <summary>
    /// Extracts the 48-bit Bluetooth address from a BTHENUM instance id such as
    /// <c>BTHENUM\{00001124-…}_VID&amp;0001004c_PID&amp;0324\8&amp;2f1e0c1&amp;0&amp;D0C050AABBCC_C00000000</c>.
    /// </summary>
    public static ulong? TryGetBluetoothAddress(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId))
        {
            return null;
        }

        var match = BthAddressRegex().Match(instanceId);
        if (!match.Success)
        {
            return null;
        }

        return ulong.Parse(match.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Parses a Bluetooth address written in any of the usual ways
    /// ("d0:c0:50:aa:bb:cc", "D0C050AABBCC", "d0-c0-50-aa-bb-cc"). Apple peripherals report it as
    /// their HID serial number.
    /// </summary>
    public static ulong? TryParseBluetoothAddress(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        Span<char> hex = stackalloc char[12];
        var count = 0;
        foreach (var c in text)
        {
            if (Uri.IsHexDigit(c))
            {
                if (count == hex.Length)
                {
                    return null; // too many digits: not an address
                }

                hex[count++] = c;
            }
            else if (c is not (':' or '-' or ' ' or '.'))
            {
                return null;
            }
        }

        if (count != hex.Length)
        {
            return null;
        }

        var value = ulong.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return value == 0 ? null : value;
    }

    /// <summary>
    /// Reads vendor and product id from a hardware id or instance id. Understands the three
    /// spellings Windows uses: USB (<c>VID_05AC&amp;PID_0265</c>), Bluetooth Classic
    /// (<c>VID&amp;000205ac_PID&amp;0265</c>, a 2-byte vendor-id source then the id) and
    /// Bluetooth LE (<c>VID&amp;01004c_PID&amp;0324</c>).
    /// </summary>
    public static (ushort VendorId, ushort ProductId)? TryGetVidPid(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        var usb = UsbVidPidRegex().Match(id);
        if (usb.Success)
        {
            return (ParseHex16(usb.Groups[1].ValueSpan), ParseHex16(usb.Groups[2].ValueSpan));
        }

        var bt = BthVidPidRegex().Match(id);
        if (bt.Success)
        {
            // The vendor field is "source" + "id": keep the last four hex digits.
            var vendorField = bt.Groups[1].ValueSpan;
            var vendor = vendorField[^4..];
            return (ParseHex16(vendor), ParseHex16(bt.Groups[2].ValueSpan));
        }

        return null;
    }

    /// <summary>Formats an address the way Windows' Bluetooth settings show it.</summary>
    public static string FormatAddress(ulong address)
    {
        var s = address.ToString("X12", CultureInfo.InvariantCulture);
        return string.Create(17, s, static (span, src) =>
        {
            var j = 0;
            for (var i = 0; i < 12; i += 2)
            {
                if (i > 0)
                {
                    span[j++] = ':';
                }

                span[j++] = src[i];
                span[j++] = src[i + 1];
            }
        });
    }

    private static ushort ParseHex16(ReadOnlySpan<char> s) =>
        ushort.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UsbVidPidRegex();

    [GeneratedRegex(@"VID&([0-9A-F]{6,8})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BthVidPidRegex();

    // "...&0&D0C050AABBCC_C00000000" — the address sits between '&' and '_' near the end.
    [GeneratedRegex(@"&([0-9A-F]{12})_[0-9A-F]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BthAddressRegex();
}
