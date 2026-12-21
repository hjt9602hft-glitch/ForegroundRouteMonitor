using System.IO;
using System.Text.Json;

namespace RouteMonitor.Overlay;

public sealed class OverlaySettings
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Scale { get; set; } = OverlayLayout.MinScale;
}

/// <summary>Persists overlay position and scale to a JSON file. Accepts the legacy <c>[left, top]</c> array.</summary>
public static class OverlayConfig
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ForegroundRouteMonitor",
        "overlay.json");

    public static OverlaySettings Parse(string json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return new OverlaySettings();
            var trimmed = json.Trim();
            if (trimmed.StartsWith('['))
            {
                var arr = JsonSerializer.Deserialize<double[]>(trimmed);
                if (arr is { Length: >= 2 })
                    return new OverlaySettings { Left = arr[0], Top = arr[1], Scale = OverlayLayout.MinScale };
                return new OverlaySettings();
            }
            var settings = JsonSerializer.Deserialize<OverlaySettings>(trimmed, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new OverlaySettings();
            if (settings.Scale <= 0) settings.Scale = OverlayLayout.MinScale;
            settings.Scale = OverlayLayout.ClampScale(settings.Scale);
            return settings;
        }
        catch
        {
            return new OverlaySettings();
        }
    }

    public static string Serialize(OverlaySettings settings)
    {
        var scale = OverlayLayout.ClampScale(settings.Scale <= 0 ? OverlayLayout.MinScale : settings.Scale);
        return JsonSerializer.Serialize(new OverlaySettings { Left = settings.Left, Top = settings.Top, Scale = scale });
    }

    public static OverlaySettings? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return Parse(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public static void Save(string path, OverlaySettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, Serialize(settings));
    }
}
