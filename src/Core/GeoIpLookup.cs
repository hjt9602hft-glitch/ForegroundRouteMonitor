using System.Collections.Concurrent;
using System.Text.Json;

namespace RouteMonitor.Core;

public sealed class GeoIpCache
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly ConcurrentDictionary<string, string?> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, Task<string?>> fetch;

    public GeoIpCache(Func<string, CancellationToken, Task<string?>>? fetch = null) =>
        this.fetch = fetch ?? FetchIpApiAsync;

    public int RequestCount { get; private set; }

    public string? TryGet(string ip) => cache.TryGetValue(ip, out var value) ? value : null;

    public void Request(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || cache.ContainsKey(ip) || !inflight.TryAdd(ip, 0)) return;
        RequestCount++;
        Task<string?> task;
        try { task = fetch(ip, CancellationToken.None); }
        catch { cache.TryAdd(ip, null); inflight.TryRemove(ip, out _); return; }
        if (task.IsCompleted)
        {
            cache[ip] = task.IsCompletedSuccessfully ? task.Result : null;
            inflight.TryRemove(ip, out _);
            return;
        }
        _ = FillAsync(ip, task);
    }

    public void Seed(string ip, string? country) => cache[ip] = country;

    private async Task FillAsync(string ip, Task<string?> task)
    {
        try { cache[ip] = await task.ConfigureAwait(false); }
        catch { cache.TryAdd(ip, null); }
        finally { inflight.TryRemove(ip, out _); }
    }

    internal static async Task<string?> FetchIpApiAsync(string ip, CancellationToken cancellationToken)
    {
        var url = "http://ip-api.com/json/" + Uri.EscapeDataString(ip) + "?lang=zh-CN&fields=status,country,countryCode";
        using var response = await SharedHttp.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;
        if (!string.Equals(root.GetProperty("status").GetString(), "success", StringComparison.OrdinalIgnoreCase)) return null;
        var country = root.TryGetProperty("country", out var c) ? c.GetString() : null;
        var code = root.TryGetProperty("countryCode", out var cc) ? cc.GetString() : null;
        return RouteAlgorithms.LocalizeCountry(country, code);
    }
}
