using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AppleBatteryMonitor.Core.Devices;
using AppleBatteryMonitor.Core.Diagnostics;

namespace AppleBatteryMonitor.Core.Platform.Windows;

/// <summary>Plug and Play queries through SetupAPI and CfgMgr32 (read-only, no rights needed).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPnpPlatform : IPnpPlatform
{
    private readonly ILog _log;

    public WindowsPnpPlatform(ILog log)
    {
        _log = log;
    }

    public unsafe IReadOnlyList<PnpDeviceNode> EnumerateAppleBluetoothNodes()
    {
        var result = new List<PnpDeviceNode>();

        // No DIGCF_PRESENT: paired devices that are switched off must be listed too.
        var set = Native.SetupDiGetClassDevs(null, "BTHENUM", 0, Native.DIGCF_ALLCLASSES);
        if (set == Native.INVALID_HANDLE_VALUE || set == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            _log.Warn($"Aucun énumérateur Bluetooth (erreur {error}) : pas d'adaptateur ou pilote absent");
            return result;
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var devInfo = new SP_DEVINFO_DATA { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
                if (!Native.SetupDiEnumDeviceInfo(set, index, ref devInfo))
                {
                    break;
                }

                var instanceId = SetupApi.GetInstanceId(set, ref devInfo);
                if (instanceId is null
                    || !instanceId.Contains(DevicePaths.BluetoothHidServiceUuid, StringComparison.OrdinalIgnoreCase))
                {
                    continue; // only the HID service node of each device
                }

                if (DevicePaths.TryGetVidPid(instanceId) is not { } ids || !AppleDeviceCatalog.IsAppleVendor(ids.VendorId))
                {
                    continue;
                }

                var filters = new List<string>();
                filters.AddRange(SetupApi.GetStringListProperty(set, ref devInfo, DevPropKeys.UpperFilters).Select(f => "upper:" + f));
                filters.AddRange(SetupApi.GetStringListProperty(set, ref devInfo, DevPropKeys.LowerFilters).Select(f => "lower:" + f));

                result.Add(new PnpDeviceNode
                {
                    InstanceId = instanceId,
                    VendorId = ids.VendorId,
                    ProductId = ids.ProductId,
                    BluetoothAddress = DevicePaths.TryGetBluetoothAddress(instanceId),
                    ContainerId = SetupApi.GetGuidProperty(set, ref devInfo, DevPropKeys.ContainerId),
                    FriendlyName = SetupApi.GetStringProperty(set, ref devInfo, DevPropKeys.FriendlyName)
                        ?? SetupApi.GetStringProperty(set, ref devInfo, DevPropKeys.DeviceDesc),
                    IsPresent = SetupApi.GetBooleanProperty(set, ref devInfo, DevPropKeys.IsPresent) ?? false,
                    DriverBatteryPercent = ValidPercent(SetupApi.GetByteProperty(set, ref devInfo, DevPropKeys.BluetoothBattery))
                        ?? ValidPercent(SetupApi.GetByteProperty(set, ref devInfo, DevPropKeys.BatteryLife)),
                    Filters = filters,
                });
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }

    public int? ReadDriverBatteryPercent(string instanceId)
    {
        if (Native.CM_Locate_DevNode(out var devInst, instanceId, Native.CM_LOCATE_DEVNODE_PHANTOM) != Native.CR_SUCCESS)
        {
            return null;
        }

        return ValidPercent(CfgMgr.GetByteProperty(devInst, DevPropKeys.BluetoothBattery))
            ?? ValidPercent(CfgMgr.GetByteProperty(devInst, DevPropKeys.BatteryLife));
    }

    private static int? ValidPercent(byte? value) => value is >= 1 and <= 100 ? value : null;
}

/// <summary>Typed property readers over SetupAPI.</summary>
[SupportedOSPlatform("windows")]
internal static class SetupApi
{
    public static unsafe string? GetInstanceId(nint set, ref SP_DEVINFO_DATA devInfo)
    {
        const int Size = 512;
        var buffer = stackalloc char[Size];
        if (!Native.SetupDiGetDeviceInstanceId(set, ref devInfo, buffer, Size, out _))
        {
            return null;
        }

        return new string(buffer);
    }

    public static unsafe Guid? GetGuidProperty(nint set, ref SP_DEVINFO_DATA devInfo, in DEVPROPKEY key)
    {
        Guid value;
        if (Native.SetupDiGetDeviceProperty(set, ref devInfo, key, out var type, &value, (uint)sizeof(Guid), out _, 0)
            && type == Native.DEVPROP_TYPE_GUID)
        {
            return value;
        }

        return null;
    }

    public static unsafe byte? GetByteProperty(nint set, ref SP_DEVINFO_DATA devInfo, in DEVPROPKEY key)
    {
        byte value;
        if (Native.SetupDiGetDeviceProperty(set, ref devInfo, key, out var type, &value, 1, out _, 0)
            && type == Native.DEVPROP_TYPE_BYTE)
        {
            return value;
        }

        return null;
    }

    public static unsafe bool? GetBooleanProperty(nint set, ref SP_DEVINFO_DATA devInfo, in DEVPROPKEY key)
    {
        byte value; // DEVPROP_BOOLEAN is a single byte (0 or 0xFF)
        if (Native.SetupDiGetDeviceProperty(set, ref devInfo, key, out var type, &value, 1, out _, 0)
            && type == Native.DEVPROP_TYPE_BOOLEAN)
        {
            return value != 0;
        }

        return null;
    }

    public static unsafe string? GetStringProperty(nint set, ref SP_DEVINFO_DATA devInfo, in DEVPROPKEY key)
    {
        const int Bytes = 1024;
        var buffer = stackalloc byte[Bytes];
        if (Native.SetupDiGetDeviceProperty(set, ref devInfo, key, out var type, buffer, Bytes, out var size, 0)
            && type == Native.DEVPROP_TYPE_STRING && size >= 2)
        {
            return new string((char*)buffer, 0, (int)(size / 2)).TrimEnd('\0');
        }

        return null;
    }

    public static unsafe IReadOnlyList<string> GetStringListProperty(nint set, ref SP_DEVINFO_DATA devInfo, in DEVPROPKEY key)
    {
        const int Bytes = 2048;
        var buffer = stackalloc byte[Bytes];
        if (Native.SetupDiGetDeviceProperty(set, ref devInfo, key, out var type, buffer, Bytes, out var size, 0)
            && type == Native.DEVPROP_TYPE_STRING_LIST && size >= 2)
        {
            var text = new string((char*)buffer, 0, (int)(size / 2));
            return text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }

        return [];
    }
}

/// <summary>Typed property readers over CfgMgr32.</summary>
[SupportedOSPlatform("windows")]
internal static class CfgMgr
{
    public static unsafe byte? GetByteProperty(uint devInst, in DEVPROPKEY key)
    {
        byte value;
        uint size = 1;
        if (Native.CM_Get_DevNode_Property(devInst, key, out var type, &value, ref size, 0) == Native.CR_SUCCESS
            && type == Native.DEVPROP_TYPE_BYTE)
        {
            return value;
        }

        return null;
    }
}
