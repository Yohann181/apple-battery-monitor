namespace AppleBatteryMonitor.Core.Rendering;

/// <summary>A colour with straight (non-premultiplied) alpha.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static Rgba FromHex(uint rgb, byte alpha = 255) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alpha);

    public Rgba WithAlpha(double factor) => this with { A = (byte)Math.Clamp(Math.Round(A * factor), 0, 255) };

    public static Rgba Lerp(Rgba a, Rgba b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Rgba(
            (byte)Math.Round(a.R + ((b.R - a.R) * t)),
            (byte)Math.Round(a.G + ((b.G - a.G) * t)),
            (byte)Math.Round(a.B + ((b.B - a.B) * t)),
            (byte)Math.Round(a.A + ((b.A - a.A) * t)));
    }
}

/// <summary>
/// A small anti-aliased software rasterizer: shapes are signed-distance functions sampled
/// <see cref="Samples"/>² times per pixel. Exact and dependency-free, so the same code draws the
/// tray icons on Windows and the previews on any OS. Pixels are stored premultiplied.
/// </summary>
public sealed class Canvas
{
    private const int Samples = 6;

    private readonly float[] _r;
    private readonly float[] _g;
    private readonly float[] _b;
    private readonly float[] _a;

    public Canvas(int width, int height)
    {
        Width = width;
        Height = height;
        _r = new float[width * height];
        _g = new float[width * height];
        _b = new float[width * height];
        _a = new float[width * height];
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Signed distance from a point to a shape: negative inside, positive outside.</summary>
    public delegate double Sdf(double x, double y);

    /// <summary>Fills a shape with a solid colour (source-over).</summary>
    public void Fill(Sdf shape, Rgba color) => Fill(shape, (_, _) => color);

    /// <summary>Fills a shape with a colour computed per pixel centre (gradients).</summary>
    public void Fill(Sdf shape, Func<double, double, Rgba> paint)
    {
        for (var py = 0; py < Height; py++)
        {
            for (var px = 0; px < Width; px++)
            {
                var coverage = Coverage(shape, px, py);
                if (coverage <= 0)
                {
                    continue;
                }

                var c = paint(px + 0.5, py + 0.5);
                Blend(px, py, c, coverage);
            }
        }
    }

    /// <summary>Erases (makes transparent) the area covered by a shape. Used for cut-outs around glyphs.</summary>
    public void Clear(Sdf shape)
    {
        for (var py = 0; py < Height; py++)
        {
            for (var px = 0; px < Width; px++)
            {
                var coverage = Coverage(shape, px, py);
                if (coverage <= 0)
                {
                    continue;
                }

                var keep = (float)(1 - coverage);
                var i = (py * Width) + px;
                _r[i] *= keep;
                _g[i] *= keep;
                _b[i] *= keep;
                _a[i] *= keep;
            }
        }
    }

    /// <summary>Pixels as straight-alpha BGRA bytes, top row first (Windows DIB order once flipped by the caller if needed).</summary>
    public byte[] ToBgra()
    {
        var bytes = new byte[Width * Height * 4];
        for (var i = 0; i < _a.Length; i++)
        {
            var a = _a[i];
            var o = i * 4;
            if (a <= 0.0001f)
            {
                continue;
            }

            bytes[o] = ToByte(_b[i] / a);
            bytes[o + 1] = ToByte(_g[i] / a);
            bytes[o + 2] = ToByte(_r[i] / a);
            bytes[o + 3] = ToByte(a);
        }

        return bytes;
    }

    /// <summary>Pixels as straight-alpha RGBA bytes (PNG order).</summary>
    public byte[] ToRgba()
    {
        var bgra = ToBgra();
        for (var i = 0; i < bgra.Length; i += 4)
        {
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        }

        return bgra;
    }

    private static byte ToByte(float v) => (byte)Math.Clamp(MathF.Round(v * 255f), 0, 255);

    private static double Coverage(Sdf shape, int px, int py)
    {
        // Fast path: a pixel far from the edge is fully in or out.
        var centre = shape(px + 0.5, py + 0.5);
        if (centre <= -0.75)
        {
            return 1;
        }

        if (centre >= 0.75)
        {
            return 0;
        }

        var inside = 0;
        for (var sy = 0; sy < Samples; sy++)
        {
            var y = py + ((sy + 0.5) / Samples);
            for (var sx = 0; sx < Samples; sx++)
            {
                var x = px + ((sx + 0.5) / Samples);
                if (shape(x, y) <= 0)
                {
                    inside++;
                }
            }
        }

        return inside / (double)(Samples * Samples);
    }

    private void Blend(int px, int py, Rgba c, double coverage)
    {
        var i = (py * Width) + px;
        var a = (float)(c.A / 255.0 * coverage);
        var inv = 1 - a;
        _r[i] = (c.R / 255f * a) + (_r[i] * inv);
        _g[i] = (c.G / 255f * a) + (_g[i] * inv);
        _b[i] = (c.B / 255f * a) + (_b[i] * inv);
        _a[i] = a + (_a[i] * inv);
    }
}

/// <summary>Signed-distance primitives.</summary>
public static class Shapes
{
    public static Canvas.Sdf RoundedRect(double x, double y, double width, double height, double radius)
    {
        var cx = x + (width / 2);
        var cy = y + (height / 2);
        var hx = width / 2;
        var hy = height / 2;
        var r = Math.Min(radius, Math.Min(hx, hy));
        return (px, py) =>
        {
            var qx = Math.Abs(px - cx) - hx + r;
            var qy = Math.Abs(py - cy) - hy + r;
            var outside = Math.Sqrt((Math.Max(qx, 0) * Math.Max(qx, 0)) + (Math.Max(qy, 0) * Math.Max(qy, 0)));
            return outside + Math.Min(Math.Max(qx, qy), 0) - r;
        };
    }

    /// <summary>A ring between two rounded rectangles (stroke drawn inside the outer edge).</summary>
    public static Canvas.Sdf RoundedRectStroke(double x, double y, double width, double height, double radius, double stroke)
    {
        var outer = RoundedRect(x, y, width, height, radius);
        var inner = RoundedRect(x + stroke, y + stroke, width - (2 * stroke), height - (2 * stroke), Math.Max(0, radius - stroke));
        return (px, py) => Math.Max(outer(px, py), -inner(px, py));
    }

    /// <summary>Superellipse ("squircle") like modern app icons; n ≈ 5.</summary>
    public static Canvas.Sdf Squircle(double cx, double cy, double halfSize, double n = 5)
    {
        return (px, py) =>
        {
            var nx = Math.Abs(px - cx) / halfSize;
            var ny = Math.Abs(py - cy) / halfSize;
            var v = Math.Pow(Math.Pow(nx, n) + Math.Pow(ny, n), 1 / n);
            return (v - 1) * halfSize;
        };
    }

    /// <summary>A segment with round caps.</summary>
    public static Canvas.Sdf Capsule(double x1, double y1, double x2, double y2, double halfWidth)
    {
        return (px, py) => DistanceToSegment(px, py, x1, y1, x2, y2) - halfWidth;
    }

    /// <summary>A polyline with round joins and caps.</summary>
    public static Canvas.Sdf Polyline(IReadOnlyList<(double X, double Y)> points, double halfWidth)
    {
        return (px, py) =>
        {
            var best = double.MaxValue;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var d = DistanceToSegment(px, py, points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y);
                if (d < best)
                {
                    best = d;
                }
            }

            if (points.Count == 1)
            {
                best = Math.Sqrt(((px - points[0].X) * (px - points[0].X)) + ((py - points[0].Y) * (py - points[0].Y)));
            }

            return best - halfWidth;
        };
    }

    /// <summary>A closed polygon (even-odd), distance approximated by the nearest edge.</summary>
    public static Canvas.Sdf Polygon(IReadOnlyList<(double X, double Y)> points)
    {
        return (px, py) =>
        {
            var best = double.MaxValue;
            var inside = false;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var (xi, yi) = points[i];
                var (xj, yj) = points[j];
                var d = DistanceToSegment(px, py, xi, yi, xj, yj);
                if (d < best)
                {
                    best = d;
                }

                if (((yi > py) != (yj > py)) && (px < ((xj - xi) * (py - yi) / (yj - yi)) + xi))
                {
                    inside = !inside;
                }
            }

            return inside ? -best : best;
        };
    }

    /// <summary>Grows (positive) or shrinks (negative) a shape.</summary>
    public static Canvas.Sdf Offset(Canvas.Sdf shape, double amount) => (px, py) => shape(px, py) - amount;

    public static Canvas.Sdf Union(params Canvas.Sdf[] shapes) => (px, py) =>
    {
        var best = double.MaxValue;
        foreach (var s in shapes)
        {
            var d = s(px, py);
            if (d < best)
            {
                best = d;
            }
        }

        return best;
    };

    public static Canvas.Sdf Intersect(Canvas.Sdf a, Canvas.Sdf b) => (px, py) => Math.Max(a(px, py), b(px, py));

    private static double DistanceToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 <= 0 ? 0 : Math.Clamp((((px - x1) * dx) + ((py - y1) * dy)) / len2, 0, 1);
        var cx = x1 + (t * dx) - px;
        var cy = y1 + (t * dy) - py;
        return Math.Sqrt((cx * cx) + (cy * cy));
    }
}
