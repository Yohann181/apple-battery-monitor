using System.Runtime.InteropServices;
using AppleBatteryMonitor.Core.Rendering;
using AppleBatteryMonitor.Platform;

namespace AppleBatteryMonitor.Tray;

/// <summary>
/// Converts a rendered <see cref="Canvas"/> to a Windows icon with a real alpha channel
/// (32-bit DIB section), which keeps anti-aliased edges smooth on any taskbar colour.
/// </summary>
internal static class IconFactory
{
    /// <summary>Creates an HICON. The caller owns it and must call <see cref="Win32.DestroyIcon"/>.</summary>
    public static unsafe nint CreateIcon(Canvas canvas)
    {
        var width = canvas.Width;
        var height = canvas.Height;
        var bgra = canvas.ToBgra();

        var header = new Win32.BITMAPV5HEADER
        {
            bV5Size = (uint)Marshal.SizeOf<Win32.BITMAPV5HEADER>(),
            bV5Width = width,
            bV5Height = -height, // top-down rows
            bV5Planes = 1,
            bV5BitCount = 32,
            bV5Compression = Win32.BI_BITFIELDS,
            bV5RedMask = 0x00FF0000,
            bV5GreenMask = 0x0000FF00,
            bV5BlueMask = 0x000000FF,
            bV5AlphaMask = 0xFF000000,
        };

        var screen = Win32.GetDC(0);
        nint color;
        nint bits;
        try
        {
            color = Win32.CreateDIBSection(screen, ref header, Win32.DIB_RGB_COLORS, out bits, 0, 0);
        }
        finally
        {
            Win32.ReleaseDC(0, screen);
        }

        if (color == 0 || bits == 0)
        {
            throw new InvalidOperationException("CreateDIBSection a échoué");
        }

        nint mask = 0;
        try
        {
            Marshal.Copy(bgra, 0, bits, bgra.Length);

            // Monochrome mask, all zero: the alpha channel of the colour bitmap does the work.
            var stride = ((width + 15) / 16) * 2;
            var maskBits = new byte[stride * height];
            fixed (byte* p = maskBits)
            {
                mask = Win32.CreateBitmap(width, height, 1, 1, p);
            }

            var info = new Win32.ICONINFO { fIcon = 1, hbmMask = mask, hbmColor = color };
            var icon = Win32.CreateIconIndirect(ref info);
            if (icon == 0)
            {
                throw new InvalidOperationException("CreateIconIndirect a échoué");
            }

            return icon;
        }
        finally
        {
            Win32.DeleteObject(color);
            if (mask != 0)
            {
                Win32.DeleteObject(mask);
            }
        }
    }
}
