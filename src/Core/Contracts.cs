namespace RouteMonitor.Core;

public enum RouteKind { Vpn, Direct, Unknown }

/// <summary>A best-effort observation. Unknown facts remain absent or explicitly Unknown.</summary>
public sealed record RouteSnapshot(
    DateTimeOffset Timestamp,
    string ProcessName,
    int ProcessId,
    string? RemoteAddress,
    int? RemotePort,
    string Protocol,
    string? OutboundInterfaceName,
    string? OutboundInterfaceDescription,
    string? GatewayAddress,
    string? LocalAddress,
    RouteKind RouteKind,
    string DisplayName,
    TimeSpan? Ping);

public interface IRouteMonitor
{
    IAsyncEnumerable<RouteSnapshot> WatchAsync(CancellationToken cancellationToken = default);
}

public sealed record LatencyRequest(string? RemoteAddress, int? RemotePort, string Protocol);
public sealed record LatencyResult(TimeSpan? Ping, DateTimeOffset MeasuredAt, string? FailureReason = null);

public interface ILatencyMeasurer
{
    ValueTask<LatencyResult> MeasureAsync(LatencyRequest request, CancellationToken cancellationToken = default);
}

public interface IRouteSnapshotSink
{
    ValueTask PresentAsync(IReadOnlyList<RouteSnapshot> snapshots, CancellationToken cancellationToken = default);
}
