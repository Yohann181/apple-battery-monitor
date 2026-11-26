// Icon studio: generates the application icon assets and contact sheets of every tray icon state,
// so the icons can be reviewed pixel by pixel without a Windows machine.
//
//   dotnet run --project tools/IconStudio -- <output directory> [--assets <app assets directory>]
using AppleBatteryMonitor.Core.Battery;
using AppleBatteryMonitor.Core.Rendering;
using AppleBatteryMonitor.Core.Settings;

var output = args.Length > 0 ? args[0] : "artifacts/icons";
Directory.CreateDirectory(output);
var assetsIndex = Array.IndexOf(args, "--assets");
var assets = assetsIndex >= 0 && assetsIndex + 1 < args.Length ? args[assetsIndex + 1] : null;

var states = new (string Name, int? Percent, BatteryBand Band, bool Charging, bool Muted)[]
{
    ("100", 100, BatteryBand.Normal, false, false),
    ("76", 76, BatteryBand.Normal, false, false),
    ("45", 45, BatteryBand.Normal, false, false),
    ("18", 18, BatteryBand.Low, false, false),
    ("7", 7, BatteryBand.Critical, false, false),
    ("chg55", 55, BatteryBand.Normal, true, false),
    ("chg100", 100, BatteryBand.Normal, true, false),
    ("stale60", 60, BatteryBand.Normal, false, true),
    ("none", null, BatteryBand.Normal, false, false),
};
int[] sizes = [16, 20, 24, 32];

foreach (var style in new[] { TrayIconStyle.Battery, TrayIconStyle.Percentage })
{
    foreach (var light in new[] { false, true })
    {
        var zoom = 6;
        var cell = (32 * zoom) + 24;
        var sheet = new Sheet(states.Length * cell, sizes.Length * cell, light ? Rgba.FromHex(0xEEEEF2) : Rgba.FromHex(0x1F1F23));
        for (var row = 0; row < sizes.Length; row++)
        {
            for (var col = 0; col < states.Length; col++)
            {
                var st = states[col];
                var canvas = TrayIconRenderer.Render(new TrayIconSpec(sizes[row], style, st.Percent, st.Band, st.Charging, st.Muted, light));
                sheet.Blit(canvas, (col * cell) + 12, (row * cell) + 12, zoom);
                sheet.Blit(canvas, (col * cell) + 12, (row * cell) + 12 + (sizes[row] * zoom) + 4, 1);
            }
        }

        var name = $"tray-{style.ToString().ToLowerInvariant()}-{(light ? "light" : "dark")}.png";
        File.WriteAllBytes(Path.Combine(output, name), sheet.ToPng());
        Console.WriteLine(name);
    }
}

// Application icon preview.
var appSheet = new Sheet(1100, 300, Rgba.FromHex(0xF5F5F7));
var x = 10;
foreach (var size in AppIconRenderer.IcoSizes)
{
    appSheet.Blit(AppIconRenderer.Render(size), x, 10, 1);
    x += size + 10;
}

File.WriteAllBytes(Path.Combine(output, "app-icon.png"), appSheet.ToPng());
Console.WriteLine("app-icon.png");

var icnsIndex = Array.IndexOf(args, "--macos-iconset");
if (icnsIndex >= 0 && icnsIndex + 1 < args.Length)
{
    // Folder for `iconutil -c icns`: name → pixel size.
    var iconset = args[icnsIndex + 1];
    Directory.CreateDirectory(iconset);
    foreach (var (name, px) in new[] { ("16x16", 16), ("16x16@2x", 32), ("32x32", 32), ("32x32@2x", 64), ("128x128", 128), ("128x128@2x", 256), ("256x256", 256), ("256x256@2x", 512), ("512x512", 512), ("512x512@2x", 1024) })
    {
        var c = AppIconRenderer.Render(px, macOS: true);
        File.WriteAllBytes(Path.Combine(iconset, $"icon_{name}.png"), ImageFiles.EncodePng(px, px, c.ToRgba()));
    }

    Console.WriteLine($"iconset → {iconset}");
}

if (assets is not null)
{
    Directory.CreateDirectory(assets);
    File.WriteAllBytes(Path.Combine(assets, "AppIcon.ico"), AppIconRenderer.BuildIco());
    foreach (var size in new[] { 64, 256 })
    {
        var c = AppIconRenderer.Render(size);
        File.WriteAllBytes(Path.Combine(assets, $"AppIcon-{size}.png"), ImageFiles.EncodePng(size, size, c.ToRgba()));
    }

    Console.WriteLine($"assets → {assets}");
}

internal sealed class Sheet(int width, int height, Rgba background)
{
    private readonly byte[] _rgba = Fill(width, height, background);

    private static byte[] Fill(int w, int h, Rgba c)
    {
        var b = new byte[w * h * 4];
        for (var i = 0; i < b.Length; i += 4)
        {
            b[i] = c.R;
            b[i + 1] = c.G;
            b[i + 2] = c.B;
            b[i + 3] = 255;
        }

        return b;
    }

    public void Blit(Canvas canvas, int ox, int oy, int zoom)
    {
        var src = canvas.ToRgba();
        for (var y = 0; y < canvas.Height * zoom; y++)
        {
            for (var x = 0; x < canvas.Width * zoom; x++)
            {
                var tx = ox + x;
                var ty = oy + y;
                if (tx >= width || ty >= height)
                {
                    continue;
                }

                var s = (((y / zoom) * canvas.Width) + (x / zoom)) * 4;
                var d = ((ty * width) + tx) * 4;
                var a = src[s + 3] / 255.0;
                for (var k = 0; k < 3; k++)
                {
                    _rgba[d + k] = (byte)Math.Round((src[s + k] * a) + (_rgba[d + k] * (1 - a)));
                }
            }
        }
    }

    public byte[] ToPng() => ImageFiles.EncodePng(width, height, _rgba);
}
