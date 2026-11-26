namespace AppleBatteryMonitor.Core.Devices;

/// <summary>What kind of peripheral a model is. Drives the illustration and the wording.</summary>
public enum DeviceKind
{
    Trackpad,
    Mouse,
    Keyboard,
}

/// <summary>
/// How much we stand behind a model. Only models whose battery read has been confirmed on
/// Windows by at least one independent, published measurement are <see cref="Supported"/>;
/// everything else is opt-in and labelled as such in the interface.
/// </summary>
public enum SupportLevel
{
    /// <summary>Battery read path confirmed on Windows by published measurements.</summary>
    Supported,

    /// <summary>Same protocol on paper, never confirmed on Windows. Hidden unless the user opts in.</summary>
    Experimental,
}

/// <summary>A known Apple peripheral model.</summary>
/// <param name="ProductId">USB/Bluetooth product id (same value on both transports).</param>
/// <param name="Name">Model name shown to the user.</param>
/// <param name="Kind">Peripheral family.</param>
/// <param name="Support">See <see cref="SupportLevel"/>.</param>
public sealed record AppleDeviceModel(ushort ProductId, string Name, DeviceKind Kind, SupportLevel Support);

/// <summary>
/// The Apple peripherals that answer HID input report <c>0x90</c> with their battery level.
/// Product ids come from the Linux kernel's <c>hid-ids.h</c> (numeric facts only).
/// </summary>
public static class AppleDeviceCatalog
{
    /// <summary>Apple's Bluetooth SIG company id, used as vendor id by 2021+ peripherals over Bluetooth.</summary>
    public const ushort BluetoothVendorId = 0x004C;

    /// <summary>Apple's USB-IF vendor id, used over USB and by older peripherals over Bluetooth.</summary>
    public const ushort UsbVendorId = 0x05AC;

    private static readonly AppleDeviceModel[] Models =
    [
        // Trackpads: the reason this application exists.
        new(0x0265, "Magic Trackpad 2", DeviceKind.Trackpad, SupportLevel.Supported),
        new(0x0324, "Magic Trackpad (USB‑C)", DeviceKind.Trackpad, SupportLevel.Supported),

        // Same 0x90 report according to the Linux drivers; opt-in only.
        new(0x0269, "Magic Mouse 2", DeviceKind.Mouse, SupportLevel.Experimental),
        new(0x0323, "Magic Mouse (USB‑C)", DeviceKind.Mouse, SupportLevel.Experimental),
        new(0x0267, "Magic Keyboard", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x026C, "Magic Keyboard avec pavé numérique", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x029C, "Magic Keyboard", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x029A, "Magic Keyboard avec Touch ID", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x029F, "Magic Keyboard avec Touch ID et pavé numérique", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x0320, "Magic Keyboard (USB‑C)", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x0321, "Magic Keyboard avec Touch ID (USB‑C)", DeviceKind.Keyboard, SupportLevel.Experimental),
        new(0x0322, "Magic Keyboard avec Touch ID et pavé numérique (USB‑C)", DeviceKind.Keyboard, SupportLevel.Experimental),
    ];

    /// <summary>All known models, trackpads first.</summary>
    public static IReadOnlyList<AppleDeviceModel> All => Models;

    /// <summary>True for the two vendor ids Apple peripherals present themselves with.</summary>
    public static bool IsAppleVendor(ushort vendorId) => vendorId is BluetoothVendorId or UsbVendorId;

    /// <summary>Looks a model up by vendor and product id.</summary>
    public static AppleDeviceModel? Find(ushort vendorId, ushort productId)
    {
        if (!IsAppleVendor(vendorId))
        {
            return null;
        }

        foreach (var model in Models)
        {
            if (model.ProductId == productId)
            {
                return model;
            }
        }

        return null;
    }

    /// <summary>Whether a model should be monitored given the user's "experimental devices" choice.</summary>
    public static bool IsEnabled(AppleDeviceModel model, bool includeExperimental) =>
        model.Support == SupportLevel.Supported || includeExperimental;
}
