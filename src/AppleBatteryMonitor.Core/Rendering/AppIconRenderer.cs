namespace AppleBatteryMonitor.Core.Rendering;

/// <summary>
/// The application icon (executable, Start menu, notifications): a graphite squircle, a
/// silver trackpad and a green battery. Drawn with the same rasterizer as the tray icons.
/// </summary>
public static class AppIconRenderer
{
    public static readonly int[] IcoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    /// <param name="size">Pixels.</param>
    /// <param name="macOS">macOS icon grid: the shape fills ~80 % of the canvas, with a soft shadow.</param>
    public static Canvas Render(int size, bool macOS = false)
    {
        var s = (double)size;
        var c = new Canvas(size, size);
        var small = size <= 24;

        // Background squircle with a vertical graphite gradient.
        var margin = macOS ? (small ? 0.06 : 0.1) : small ? 0.02 : 0.04;
        if (macOS && !small)
        {
            for (var i = 4; i >= 1; i--)
            {
                c.Fill(Shapes.Squircle(s / 2, (s / 2) + (s * 0.012), s * (0.5 - margin) + (s * 0.006 * i), 5), new Rgba(0, 0, 0, 14));
            }
        }

        var half = s * (0.5 - margin);
        var bg = Shapes.Squircle(s / 2, s / 2, half, n: small ? 4 : 5);
        var top = Rgba.FromHex(0x48484D);
        var bottom = Rgba.FromHex(0x16161A);
        c.Fill(bg, (_, y) => Rgba.Lerp(top, bottom, (y - (s * margin)) / (2 * half)));

        // Subtle top sheen.
        if (!small)
        {
            var sheen = Shapes.Intersect(bg, Shapes.RoundedRect(0, 0, s, s * 0.42, 0));
            c.Fill(sheen, (_, y) => new Rgba(255, 255, 255, (byte)Math.Clamp(26 - (y / s * 60), 0, 26)));
        }

        if (small)
        {
            DrawSmallGlyph(c, s);
            return c;
        }

        // Trackpad.
        var tw = s * (small ? 0.66 : 0.6);
        var th = s * (small ? 0.46 : 0.42);
        var tx = (s - tw) / 2;
        var ty = s * (small ? 0.16 : 0.2);
        var tr = s * 0.06;
        if (!small)
        {
            for (var i = 3; i >= 1; i--)
            {
                var spread = s * 0.012 * i;
                c.Fill(Shapes.RoundedRect(tx - spread, ty - spread + (s * 0.02), tw + (2 * spread), th + (2 * spread), tr + spread), new Rgba(0, 0, 0, 34));
            }
        }

        var padTop = Rgba.FromHex(0xFBFBFD);
        var padBottom = Rgba.FromHex(0xD5D5DB);
        c.Fill(Shapes.RoundedRect(tx, ty, tw, th, tr), (_, y) => Rgba.Lerp(padTop, padBottom, (y - ty) / th));
        if (!small)
        {
            c.Fill(Shapes.RoundedRectStroke(tx, ty, tw, th, tr, Math.Max(1, s * 0.006)), new Rgba(255, 255, 255, 170));
        }

        // Battery capsule overlapping the bottom of the trackpad.
        var bw = s * (small ? 0.5 : 0.42);
        var bh = s * (small ? 0.26 : 0.2);
        var bx = (s - bw) / 2 - (s * 0.02);
        var by = ty + th - (bh * (small ? 0.2 : 0.35));
        var br = bh * 0.32;
        var rim = Math.Max(1, s * 0.022);
        var nubW = Math.Max(1, s * 0.035);
        var nubH = bh * 0.42;

        // Dark rim separating the battery from the trackpad.
        c.Fill(Shapes.RoundedRect(bx - rim, by - rim, bw + nubW + (2 * rim), bh + (2 * rim), br + rim), Rgba.FromHex(0x1E1E22));
        var stroke = Math.Max(1, s * 0.022);
        c.Fill(Shapes.RoundedRectStroke(bx, by, bw, bh, br, stroke), Rgba.FromHex(0xF2F2F5));
        c.Fill(Shapes.Intersect(Shapes.RoundedRect(bx + bw - nubW, by + ((bh - nubH) / 2), nubW * 2, nubH, nubW), (x, _) => bx + bw - x), Rgba.FromHex(0xF2F2F5));

        var gap = Math.Max(1, s * 0.02);
        var inner = stroke + gap;
        var fillW = (bw - (2 * inner)) * 0.72;
        var green = Rgba.FromHex(0x32D74B);
        var greenDark = Rgba.FromHex(0x23B03B);
        var fy = by + inner;
        var fh = bh - (2 * inner);
        c.Fill(Shapes.RoundedRect(bx + inner, fy, fillW, fh, Math.Max(0.5, br - inner)), (_, y) => Rgba.Lerp(green, greenDark, (y - fy) / fh));

        return c;
    }

    /// <summary>At 16–24 px the trackpad would be a smudge: only a bold battery is drawn.</summary>
    private static void DrawSmallGlyph(Canvas c, double s)
    {
        var stroke = Math.Max(1, Math.Round(s / 12));
        var bw = Math.Round(s * 0.62);
        var bh = Math.Round(s * 0.42);
        var nub = Math.Max(1, Math.Round(s * 0.08));
        var bx = Math.Round((s - bw - nub) / 2);
        var by = Math.Round((s - bh) / 2);
        var r = Math.Max(1.2, s * 0.09);
        var white = Rgba.FromHex(0xF5F5F7);
        c.Fill(Shapes.RoundedRectStroke(bx, by, bw, bh, r, stroke), white);
        c.Fill(Shapes.Intersect(Shapes.RoundedRect(bx + bw - nub, by + (bh * 0.3), nub * 2, bh * 0.4, nub), (x, _) => bx + bw - x), white);
        var inset = stroke + Math.Max(1, Math.Round(s / 24));
        c.Fill(Shapes.RoundedRect(bx + inset, by + inset, Math.Round((bw - (2 * inset)) * 0.7), bh - (2 * inset), Math.Max(0.5, r - inset)), Rgba.FromHex(0x32D74B));
    }

    /// <summary>Builds the .ico file for the executable.</summary>
    public static byte[] BuildIco() =>
        ImageFiles.EncodeIco(IcoSizes.Select(size =>
        {
            var canvas = Render(size);
            return (size, ImageFiles.EncodePng(size, size, canvas.ToRgba()));
        }).ToList());
}
