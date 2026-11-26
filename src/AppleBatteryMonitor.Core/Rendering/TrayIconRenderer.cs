using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Settings;

namespace AppleBatteryMonitor.Core.Rendering;

/// <summary>What the tray icon must show.</summary>
/// <param name="Size">Icon size in pixels (16 at 100 % scaling, 20 at 125 %, 24 at 150 %, 32 at 200 %…).</param>
/// <param name="Style">Battery glyph or digits.</param>
/// <param name="Percent">Level to draw, or null when there is none to show.</param>
/// <param name="Band">Severity (colour).</param>
/// <param name="Charging">External power connected.</param>
/// <param name="Muted">The level is not current (stale, last known): drawn faded.</param>
/// <param name="TaskbarIsLight">Light taskbar → dark glyph, and vice versa.</param>
public sealed record TrayIconSpec(
    int Size,
    TrayIconStyle Style,
    int? Percent,
    BatteryBand Band,
    bool Charging,
    bool Muted,
    bool TaskbarIsLight);

/// <summary>
/// Draws the tray icon. Geometry is snapped to whole pixels at every size so the outline stays
/// crisp at 16 px; colours follow the taskbar theme and the battery band.
/// </summary>
public static class TrayIconRenderer
{
    public static Canvas Render(TrayIconSpec spec)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(spec.Size, 12);
        var canvas = new Canvas(spec.Size, spec.Size);
        if (spec.Style == TrayIconStyle.Percentage && spec.Percent is not null)
        {
            DrawDigits(canvas, spec);
        }
        else
        {
            DrawBattery(canvas, spec);
        }

        return canvas;
    }

    /// <summary>Colour of the main glyph for the taskbar theme.</summary>
    public static Rgba Foreground(bool taskbarIsLight) => taskbarIsLight ? Rgba.FromHex(0x1C1C1E) : Rgba.FromHex(0xFFFFFF);

    /// <summary>Colour of the level (fill or digits).</summary>
    public static Rgba LevelColor(TrayIconSpec spec)
    {
        var light = spec.TaskbarIsLight;
        if (spec.Charging)
        {
            return light ? Rgba.FromHex(0x0E7A2F) : Rgba.FromHex(0x5BE37D);
        }

        return spec.Band switch
        {
            BatteryBand.Critical => light ? Rgba.FromHex(0xD1242F) : Rgba.FromHex(0xFF5A52),
            BatteryBand.Low => light ? Rgba.FromHex(0xB86E00) : Rgba.FromHex(0xFFBF2E),
            _ => Foreground(light),
        };
    }

    private static int R(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    private static void DrawBattery(Canvas canvas, TrayIconSpec spec)
    {
        var s = spec.Size;
        var u = s / 16.0;

        var stroke = Math.Max(1, (int)Math.Floor(u + 0.25));
        var gap = Math.Max(1, R(u * 0.8));
        var nubWidth = Math.Max(1, R(1.6 * u));
        var bodyHeight = 2 * R(4.5 * u);
        var bodyWidth = R(13 * u);
        var left = (s - (bodyWidth + nubWidth)) / 2;
        var top = (s - bodyHeight) / 2;
        var radius = Math.Max(1.6, 2.4 * u);

        var fg = Foreground(spec.TaskbarIsLight);
        var outlineAlpha = spec.Muted || spec.Percent is null ? 0.55 : 1.0;

        // Body outline and terminal nub.
        canvas.Fill(Shapes.RoundedRectStroke(left, top, bodyWidth, bodyHeight, radius, stroke), fg.WithAlpha(outlineAlpha));
        var nubHeight = Math.Max(2, 2 * R(1.7 * u));
        var nubTop = top + ((bodyHeight - nubHeight) / 2.0);
        var nub = Shapes.Intersect(
            Shapes.RoundedRect(left + bodyWidth - nubWidth, nubTop, nubWidth * 2.0, nubHeight, Math.Max(1, nubWidth)),
            (x, _) => (left + bodyWidth + 0.0) - x); // keep only the part right of the body
        canvas.Fill(nub, fg.WithAlpha(outlineAlpha * 0.9));

        var innerLeft = left + stroke + gap;
        var innerTop = top + stroke + gap;
        var innerWidth = bodyWidth - (2 * (stroke + gap));
        var innerHeight = bodyHeight - (2 * (stroke + gap));
        var innerRadius = Math.Max(0.8, radius - stroke - gap + 0.4);

        if (spec.Percent is { } percent)
        {
            var level = Math.Clamp(percent, 0, 100);
            // A nearly empty battery must still show a visible sliver of colour.
            var minimum = level > 0 ? Math.Max(1, R(1.5 * u)) : 0;
            var width = Math.Min(innerWidth, Math.Max(minimum, R(innerWidth * level / 100.0)));
            if (width > 0)
            {
                var color = LevelColor(spec).WithAlpha(spec.Muted ? 0.45 : 1.0);
                canvas.Fill(Shapes.RoundedRect(innerLeft, innerTop, width, innerHeight, Math.Min(innerRadius, width / 2.0)), color);
            }
        }
        else
        {
            // No level to show: a short centred dash instead of an empty battery that would read as 0 %.
            var dashWidth = Math.Max(3, R(innerWidth * 0.45));
            var dashHeight = Math.Max(1, R(innerHeight * 0.34));
            var dashLeft = innerLeft + ((innerWidth - dashWidth) / 2.0);
            var dashTop = innerTop + ((innerHeight - dashHeight) / 2.0);
            canvas.Fill(Shapes.RoundedRect(dashLeft, dashTop, dashWidth, dashHeight, dashHeight / 2.0), fg.WithAlpha(0.55));
        }

        if (spec.Charging && spec.Percent is not null)
        {
            var interior = Shapes.RoundedRect(left + stroke, top + stroke, bodyWidth - (2 * stroke), bodyHeight - (2 * stroke), Math.Max(0.5, radius - stroke));
            DrawBolt(canvas, spec, left + (bodyWidth / 2.0), top + (bodyHeight / 2.0), bodyHeight - (2 * stroke) + Math.Max(1, R(u)), u, interior);
        }
    }

    private static void DrawBolt(Canvas canvas, TrayIconSpec spec, double cx, double cy, double height, double u, Canvas.Sdf interior)
    {
        var width = height * 0.62;
        var x0 = cx - (width / 2);
        var y0 = cy - (height / 2);
        (double, double) P(double nx, double ny) => (x0 + (nx * width), y0 + (ny * height));
        var bolt = Shapes.Polygon(
        [
            P(0.64, 0.00),
            P(0.06, 0.58),
            P(0.44, 0.58),
            P(0.34, 1.00),
            P(0.94, 0.40),
            P(0.56, 0.40),
        ]);

        // Halo so the bolt reads over the fill; limited to the interior so the outline stays whole.
        canvas.Clear(Shapes.Intersect(Shapes.Offset(bolt, Math.Max(0.9, 0.9 * u)), interior));
        canvas.Fill(Shapes.Intersect(bolt, Shapes.Offset(interior, 0.6)), Foreground(spec.TaskbarIsLight).WithAlpha(spec.Muted ? 0.6 : 1.0));
    }

    // ------------------------------------------------------------------ digits

    // Stroke font on a 1 × 1.8 box; each digit is one or more polylines (round joins/caps).
    private static readonly (double X, double Y)[][][] Glyphs =
    [
        /* 0 */ [[(0.5, 0), (0.86, 0.1), (1, 0.48), (1, 1.32), (0.86, 1.7), (0.5, 1.8), (0.14, 1.7), (0, 1.32), (0, 0.48), (0.14, 0.1), (0.5, 0)]],
        /* 1 */ [[(0.12, 0.38), (0.62, 0), (0.62, 1.8)]],
        /* 2 */ [[(0.04, 0.42), (0.18, 0.1), (0.5, 0), (0.82, 0.1), (0.96, 0.42), (0.88, 0.74), (0.04, 1.8), (1, 1.8)]],
        /* 3 */ [[(0.04, 0.2), (0.32, 0.01), (0.66, 0.01), (0.93, 0.22), (0.93, 0.58), (0.68, 0.84), (0.36, 0.84)],
                 [(0.68, 0.84), (0.99, 1.1), (0.99, 1.5), (0.72, 1.79), (0.32, 1.79), (0.02, 1.6)]],
        /* 4 */ [[(0.76, 1.8), (0.76, 0), (0, 1.24), (1, 1.24)]],
        /* 5 */ [[(0.94, 0), (0.14, 0), (0.06, 0.82), (0.44, 0.7), (0.8, 0.78), (1, 1.1), (1, 1.46), (0.8, 1.74), (0.44, 1.8), (0.04, 1.66)]],
        /* 6 */ [[(0.86, 0.08), (0.52, 0), (0.2, 0.14), (0.03, 0.58), (0, 1.22), (0.12, 1.62), (0.48, 1.8), (0.82, 1.66), (1, 1.3), (0.9, 0.96), (0.54, 0.82), (0.2, 0.92), (0.02, 1.2)]],
        /* 7 */ [[(0, 0), (1, 0), (0.38, 1.8)]],
        /* 8 */ [[(0.5, 0), (0.85, 0.12), (0.92, 0.44), (0.74, 0.74), (0.5, 0.82), (0.26, 0.74), (0.08, 0.44), (0.15, 0.12), (0.5, 0)],
                 [(0.5, 0.82), (0.88, 0.96), (1, 1.3), (0.88, 1.67), (0.5, 1.8), (0.12, 1.67), (0, 1.3), (0.12, 0.96), (0.5, 0.82)]],
        /* 9 */ [[(0.14, 1.72), (0.48, 1.8), (0.8, 1.66), (0.97, 1.22), (1, 0.58), (0.88, 0.18), (0.52, 0), (0.18, 0.14), (0, 0.5), (0.1, 0.84), (0.46, 0.98), (0.8, 0.88), (0.98, 0.6)]],
    ];

    private static void DrawDigits(Canvas canvas, TrayIconSpec spec)
    {
        var s = spec.Size;
        var text = Math.Clamp(spec.Percent!.Value, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var count = text.Length;

        // Fit the digits in the square: three digits ("100") are narrower and shorter.
        var spacing = s * (count == 3 ? 0.07 : 0.1);
        var maxHeight = s * (count == 3 ? 0.58 : 0.74);
        var digitWidth = Math.Min(maxHeight / 1.8, (s * 0.94 - (spacing * (count - 1))) / count);
        var digitHeight = digitWidth * 1.8;
        var halfStroke = Math.Max(0.62, digitHeight * (count == 3 ? 0.085 : 0.075));
        var totalWidth = (digitWidth * count) + (spacing * (count - 1));
        var x = (s - totalWidth) / 2;
        var y = (s - digitHeight) / 2;

        var color = LevelColor(spec).WithAlpha(spec.Muted ? 0.5 : 1.0);
        var strokes = new List<Canvas.Sdf>();
        foreach (var ch in text)
        {
            foreach (var line in Glyphs[ch - '0'])
            {
                var points = line.Select(p => (x + halfStroke + (p.X * (digitWidth - (2 * halfStroke))), y + halfStroke + (p.Y / 1.8 * (digitHeight - (2 * halfStroke))))).ToList();
                strokes.Add(Shapes.Polyline(points, halfStroke));
            }

            x += digitWidth + spacing;
        }

        canvas.Fill(Shapes.Union([.. strokes]), color);

        if (spec.Charging)
        {
            // A thin bar under the digits signals external power without hiding the number.
            var barHeight = Math.Max(1, R(s / 16.0));
            canvas.Fill(Shapes.RoundedRect(s * 0.2, s - barHeight - Math.Max(0, R(s / 32.0)), s * 0.6, barHeight, barHeight / 2.0), color);
        }
    }
}
