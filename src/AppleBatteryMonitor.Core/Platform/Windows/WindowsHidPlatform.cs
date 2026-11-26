using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace AppleBatteryMonitor.Core.Platform.Windows;

/// <summary>
/// HID access through hid.dll and SetupAPI. Every handle is opened with <b>no access rights</b>
/// (<c>dwDesiredAccess = 0</c>): enough for attributes, capabilities, strings and report requests,
/// and the only way to talk to a device whose mouse collection Windows keeps for itself. No
/// administrator rights, no driver.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHidPlatform : IHidPlatform
{
    /// <summary>Extra time given to a cancelled request to complete before its buffers are abandoned.</summary>
    private static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(2);

    private readonly ILog _log;
    private int _abandonedRequests;

    public WindowsHidPlatform(ILog log)
    {
        _log = log;
    }

    public unsafe IReadOnlyList<HidInterfaceInfo> EnumerateAppleInterfaces()
    {
        var result = new List<HidInterfaceInfo>();
        Native.HidD_GetHidGuid(out var hidGuid);

        var set = Native.SetupDiGetClassDevs(&hidGuid, null, 0, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (set == Native.INVALID_HANDLE_VALUE || set == 0)
        {
            throw new InvalidOperationException($"SetupDiGetClassDevs a échoué (erreur {Marshal.GetLastPInvokeError()})");
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
                if (!Native.SetupDiEnumDeviceInterfaces(set, null, ref hidGuid, index, ref interfaceData))
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error != Native.ERROR_NO_MORE_ITEMS)
                    {
                        _log.Warn($"Énumération HID interrompue (erreur {error})");
                    }

                    break;
                }

                var devInfo = new SP_DEVINFO_DATA { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
                var path = GetInterfacePath(set, ref interfaceData, ref devInfo);
                if (path is null)
                {
                    continue;
                }

                // Cheap filter on the path first: only open Apple devices, never the whole system.
                var ids = DevicePaths.TryGetVidPid(path);
                if (ids is { } known && !AppleDeviceCatalog.IsAppleVendor(known.VendorId))
                {
                    continue;
                }

                var info = Describe(path, ids is null);
                if (info is null)
                {
                    continue;
                }

                result.Add(info with
                {
                    InstanceId = SetupApi.GetInstanceId(set, ref devInfo),
                    ContainerId = SetupApi.GetGuidProperty(set, ref devInfo, DevPropKeys.ContainerId),
                });
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }

    public unsafe HidRequestResult GetInputReport(string path, byte reportId, int reportLength, TimeSpan timeout)
    {
        if (reportLength <= 0 || reportLength > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(reportLength));
        }

        using var handle = Open(path, overlapped: true);
        if (handle.IsInvalid)
        {
            var openError = Marshal.GetLastPInvokeError();
            return HidRequestResult.Fail(Classify(openError), openError);
        }

        // Native memory: the driver writes into these buffers asynchronously, so they must not move
        // and must outlive the request even if we stop waiting for it.
        var buffer = (byte*)NativeMemory.AllocZeroed((nuint)reportLength);
        var overlapped = (OVERLAPPED*)NativeMemory.AllocZeroed((nuint)sizeof(OVERLAPPED));
        var evt = Native.CreateEvent(0, manualReset: true, initialState: false, 0);
        var release = true;
        try
        {
            if (evt == 0)
            {
                var e = Marshal.GetLastPInvokeError();
                return HidRequestResult.Fail(HidRequestStatus.Failed, e);
            }

            overlapped->hEvent = evt;
            buffer[0] = reportId;

            if (!Native.DeviceIoControl(handle, Native.IOCTL_HID_GET_INPUT_REPORT, null, 0, buffer, (uint)reportLength, null, overlapped))
            {
                var error = Marshal.GetLastPInvokeError();
                if (error != Native.ERROR_IO_PENDING)
                {
                    return HidRequestResult.Fail(Classify(error), error);
                }
            }

            var wait = Native.WaitForSingleObject(evt, ToMilliseconds(timeout));
            if (wait != Native.WAIT_OBJECT_0)
            {
                Native.CancelIoEx(handle, overlapped);
                if (Native.WaitForSingleObject(evt, ToMilliseconds(CancelGrace)) != Native.WAIT_OBJECT_0)
                {
                    // The driver ignored the cancellation. Leaking a few bytes is the only safe
                    // option: freeing them now would let the driver write into freed memory later.
                    release = false;
                    var abandoned = Interlocked.Increment(ref _abandonedRequests);
                    _log.Warn($"Requête HID abandonnée après annulation (total : {abandoned})");
                }

                return HidRequestResult.Fail(HidRequestStatus.Timeout, (int)Native.WAIT_TIMEOUT);
            }

            if (!Native.GetOverlappedResult(handle, overlapped, out var transferred, wait: false))
            {
                var error = Marshal.GetLastPInvokeError();
                return HidRequestResult.Fail(Classify(error), error);
            }

            var count = transferred is > 0 && transferred <= (uint)reportLength ? (int)transferred : reportLength;
            return HidRequestResult.Ok(new ReadOnlySpan<byte>(buffer, count).ToArray());
        }
        finally
        {
            if (release)
            {
                NativeMemory.Free(buffer);
                NativeMemory.Free(overlapped);
                if (evt != 0)
                {
                    Native.CloseHandle(evt);
                }
            }
        }
    }

    /// <summary>Maps a Win32 error to what it means for a battery read.</summary>
    public static HidRequestStatus Classify(int error) => error switch
    {
        2 or 3 or 20 or 55 or 433 or 1167 or 1617 => HidRequestStatus.Disconnected, // file/path not found, bad unit, dev not exist, no such device, not connected, removed
        5 or 32 => HidRequestStatus.AccessDenied,
        21 or 121 or 170 or 1460 => HidRequestStatus.NotReady, // not ready, semaphore timeout, busy, timeout
        995 => HidRequestStatus.Timeout,                         // operation aborted (our cancellation)
        1 or 23 or 50 or 87 or 122 or 1784 => HidRequestStatus.NotSupported, // invalid function, CRC (USB stall), not supported, invalid parameter, buffer, user buffer
        _ => HidRequestStatus.Failed,
    };

    private static uint ToMilliseconds(TimeSpan span) => (uint)Math.Clamp(span.TotalMilliseconds, 1, 60_000);

    private static SafeFileHandle Open(string path, bool overlapped) =>
        Native.CreateFile(path, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING, overlapped ? Native.FILE_FLAG_OVERLAPPED : 0, 0);

    private static unsafe string? GetInterfacePath(nint set, ref SP_DEVICE_INTERFACE_DATA interfaceData, ref SP_DEVINFO_DATA devInfo)
    {
        Native.SetupDiGetDeviceInterfaceDetail(set, ref interfaceData, null, 0, out var required, null);
        if (required < 8 || required > 64 * 1024)
        {
            return null;
        }

        var detail = (byte*)NativeMemory.AllocZeroed(required);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize is the size of the fixed part: 8 on 64-bit, 6 on 32-bit.
            *(uint*)detail = IntPtr.Size == 8 ? 8u : 6u;
            fixed (SP_DEVINFO_DATA* info = &devInfo)
            {
                if (!Native.SetupDiGetDeviceInterfaceDetail(set, ref interfaceData, detail, required, out _, info))
                {
                    return null;
                }
            }

            return new string((char*)(detail + 4));
        }
        finally
        {
            NativeMemory.Free(detail);
        }
    }

    private unsafe HidInterfaceInfo? Describe(string path, bool vendorUnknown)
    {
        using var handle = Open(path, overlapped: false);
        if (handle.IsInvalid)
        {
            return null; // device gone between enumeration and open
        }

        var attributes = new HIDD_ATTRIBUTES { Size = (uint)sizeof(HIDD_ATTRIBUTES) };
        if (!Native.HidD_GetAttributes(handle, ref attributes))
        {
            return null;
        }

        if (!AppleDeviceCatalog.IsAppleVendor(attributes.VendorID))
        {
            if (!vendorUnknown)
            {
                _log.Warn($"Identifiant fabricant inattendu 0x{attributes.VendorID:X4} pour {path}");
            }

            return null;
        }

        ushort usagePage = 0, usage = 0;
        int inputLength = 0, featureLength = 0;
        var reportIds = new SortedSet<byte>();
        if (Native.HidD_GetPreparsedData(handle, out var preparsed))
        {
            try
            {
                if (Native.HidP_GetCaps(preparsed, out var caps) == Native.HIDP_STATUS_SUCCESS)
                {
                    usagePage = caps.UsagePage;
                    usage = caps.Usage;
                    inputLength = caps.InputReportByteLength;
                    featureLength = caps.FeatureReportByteLength;
                    CollectInputReportIds(preparsed, caps, reportIds);
                }
            }
            finally
            {
                Native.HidD_FreePreparsedData(preparsed);
            }
        }

        return new HidInterfaceInfo
        {
            Path = path,
            VendorId = attributes.VendorID,
            ProductId = attributes.ProductID,
            UsagePage = usagePage,
            Usage = usage,
            InputReportLength = inputLength,
            FeatureReportLength = featureLength,
            InputReportIds = reportIds.ToArray(),
            SerialNumber = ReadString(handle, serial: true),
            ProductName = ReadString(handle, serial: false),
        };
    }

    private static unsafe void CollectInputReportIds(nint preparsed, in HIDP_CAPS caps, SortedSet<byte> ids)
    {
        if (caps.NumberInputValueCaps > 0)
        {
            var count = caps.NumberInputValueCaps;
            var values = new HIDP_VALUE_CAPS[count];
            fixed (HIDP_VALUE_CAPS* p = values)
            {
                if (Native.HidP_GetValueCaps(Native.HidP_Input, p, ref count, preparsed) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (var i = 0; i < count && i < values.Length; i++)
                    {
                        ids.Add(values[i].ReportID);
                    }
                }
            }
        }

        if (caps.NumberInputButtonCaps > 0)
        {
            var count = caps.NumberInputButtonCaps;
            var buttons = new HIDP_BUTTON_CAPS[count];
            fixed (HIDP_BUTTON_CAPS* p = buttons)
            {
                if (Native.HidP_GetButtonCaps(Native.HidP_Input, p, ref count, preparsed) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (var i = 0; i < count && i < buttons.Length; i++)
                    {
                        ids.Add(buttons[i].ReportID);
                    }
                }
            }
        }

        ids.Remove(0); // 0 = "no report ids" in this collection: carries no information here
    }

    private static unsafe string? ReadString(SafeFileHandle handle, bool serial)
    {
        // The HID specification caps strings at 126 wide characters plus terminator.
        const int Chars = 127;
        var buffer = stackalloc char[Chars + 1];
        new Span<char>(buffer, Chars + 1).Clear();
        var ok = serial
            ? Native.HidD_GetSerialNumberString(handle, buffer, Chars * 2)
            : Native.HidD_GetProductString(handle, buffer, Chars * 2);
        if (!ok)
        {
            return null;
        }

        var text = new string(buffer).Trim();
        return text.Length == 0 ? null : text;
    }
}
