using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RouteMonitor.Core;

namespace RouteMonitor.Latency;

public sealed record LatencyOptions
{
    public TimeSpan RequestBudget { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan MinimumInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan IcmpBudget { get; init; } = TimeSpan.FromMilliseconds(600);
    public double SmoothingFactor { get; init; } = 0.35;
}

public sealed class LatencyMeasurer : ILatencyMeasurer
{
    private readonly LatencyOptions _options;
    private readonly Func<string, int, CancellationToken, Task<TimeSpan?>> _icmp;
    private readonly Func<string, int, CancellationToken, Task<TimeSpan?>> _tcp;
    private readonly object _gate = new();
    private string? _target;
    private DateTimeOffset _lastAt;
    private TimeSpan? _smoothed;

    public LatencyMeasurer(LatencyOptions? options = null)
        : this(options, ProbeIcmpAsync, ProbeTcpAsync) { }

    public LatencyMeasurer(LatencyOptions? options,
        Func<string, int, CancellationToken, Task<TimeSpan?>> icmpProbe,
        Func<string, int, CancellationToken, Task<TimeSpan?>> tcpProbe)
    {
        _options = options ?? new LatencyOptions();
        if (_options.RequestBudget <= TimeSpan.Zero || _options.RequestBudget > TimeSpan.FromSeconds(1) || _options.IcmpBudget <= TimeSpan.Zero || _options.IcmpBudget > _options.RequestBudget || _options.MinimumInterval < TimeSpan.Zero ||
            _options.SmoothingFactor is <= 0 or > 1) throw new ArgumentOutOfRangeException(nameof(options));
        _icmp = icmpProbe ?? throw new ArgumentNullException(nameof(icmpProbe));
        _tcp = tcpProbe ?? throw new ArgumentNullException(nameof(tcpProbe));
    }

    public async ValueTask<LatencyResult> MeasureAsync(LatencyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var address = request.RemoteAddress;
        var port = request.RemotePort;
        if (string.IsNullOrWhiteSpace(address)) return new(null, DateTimeOffset.UtcNow, "No route-scoped target is available.");
        var validTcpPort = port is > 0 and <= 65535;
        var target = $"{address.Trim()}|{port?.ToString() ?? "icmp-only"}|{request.Protocol}";
        lock (_gate)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(_target, target)) { _target = target; _lastAt = default; _smoothed = null; }
            if (_lastAt != default && DateTimeOffset.UtcNow - _lastAt < _options.MinimumInterval)
                return new(_smoothed, _lastAt, "Measurement rate limited; returning the last valid sample.");
            _lastAt = DateTimeOffset.UtcNow;
        }
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_options.RequestBudget);
        var watch = Stopwatch.StartNew();
        TimeSpan? sample = null;
        using var icmpBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        icmpBudget.CancelAfter(_options.IcmpBudget);
        try { sample = await _icmp(address, port ?? 0, icmpBudget.Token).WaitAsync(icmpBudget.Token).ConfigureAwait(false); } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !budget.IsCancellationRequested) { }
        catch (Exception) { }
        if (sample is null && validTcpPort && !budget.IsCancellationRequested && watch.Elapsed < _options.RequestBudget)
        {
            try { sample = await _tcp(address, port.GetValueOrDefault(), budget.Token).WaitAsync(budget.Token).ConfigureAwait(false); } catch (Exception) { }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (watch.Elapsed > _options.RequestBudget) sample = null;
        lock (_gate)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(_target, target)) return new(null, DateTimeOffset.UtcNow, "Target changed during measurement.");
            if (sample is not { } validSample || validSample < TimeSpan.Zero)
            {
                _smoothed = null;
                return new(null, DateTimeOffset.UtcNow, "ICMP and TCP probes failed or exceeded the request budget.");
            }
            _smoothed = _smoothed is null ? validSample : TimeSpan.FromTicks((long)(_smoothed.Value.Ticks * (1 - _options.SmoothingFactor) + validSample.Ticks * _options.SmoothingFactor));
            return new(_smoothed, DateTimeOffset.UtcNow);
        }
    }
    private static async Task<TimeSpan?> ProbeIcmpAsync(string host, int port, CancellationToken token)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(host, 700).WaitAsync(token).ConfigureAwait(false);
        return reply.Status == IPStatus.Success ? TimeSpan.FromMilliseconds(reply.RoundtripTime) : null;
    }

    private static async Task<TimeSpan?> ProbeTcpAsync(string host, int port, CancellationToken token)
    {
        using var client = new TcpClient();
        var sw = Stopwatch.StartNew();
        await client.ConnectAsync(host, port, token).ConfigureAwait(false);
        return sw.Elapsed;
    }
}









