using System.Reflection;

namespace AppleBatteryMonitor.Ui;

/// <summary>The interface files, embedded in the executable and served to WebView2 from memory.</summary>
internal static class WebAssets
{
    /// <summary>Origin of the page. ".invalid" is reserved: it can never resolve to a real site.</summary>
    public const string Origin = "https://abm.invalid";

    public const string StartPage = Origin + "/index.html";

    private static readonly Assembly Assembly = typeof(WebAssets).Assembly;

    // Resource names depend on the OS the project was built on ("fonts/x" or "fonts\x").
    private static readonly Dictionary<string, string> Names = Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("wwwroot", StringComparison.Ordinal))
        .ToDictionary(n => n["wwwroot".Length..].Replace('\\', '/').TrimStart('/'), n => n, StringComparer.OrdinalIgnoreCase);

    public static bool TryOpen(Uri uri, out Stream? stream, out string contentType)
    {
        stream = null;
        contentType = "application/octet-stream";
        if (!uri.AbsoluteUri.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        if (path.Length == 0)
        {
            path = "index.html";
        }

        if (path.Contains("..", StringComparison.Ordinal) || !Names.TryGetValue(path, out var name))
        {
            return false;
        }

        stream = Assembly.GetManifestResourceStream(name);
        contentType = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".woff2" => "font/woff2",
            ".txt" => "text/plain; charset=utf-8",
            _ => "application/octet-stream",
        };
        return stream is not null;
    }
}
