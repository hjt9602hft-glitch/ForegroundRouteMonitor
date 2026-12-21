# Shared contracts

Target is Windows 10/11 x64 with .NET 8. `RouteMonitor.Core` is the dependency root. Latency and Overlay may reference Core; Core references neither, and there are no references between Latency and Overlay. Implementations are intentionally absent.

`RouteSnapshot` records observation time, process name/PID, nullable remote address and port, protocol, nullable outbound interface name/description, nullable gateway and local address, `RouteKind` (`Vpn`, `Direct`, `Unknown`), display name, and nullable ping (`TimeSpan`). UDP connection-table rows can lack a remote endpoint; Core may infer a likely route only when corroborating same-process TCP/interface evidence exists. Proxy listener associations and kernel outbound evidence may support a qualified proxy label, while mixed or multiplexed traffic must remain explicitly ambiguous (for example, “代理·v2rayN（分流）”) instead of claiming per-request node attribution. Missing facts remain null and unsupported or ambiguous route classification remains `Unknown`; no packet capture, driver, or administrator privileges are assumed. A ping is optional and must only be populated by a valid measurement on an eligible, non-loopback target; do not treat an uncertain proxy port as a node endpoint.

## API

```csharp
public enum RouteKind { Vpn, Direct, Unknown }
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
```

Core owns the snapshot and route monitor contract. Latency accepts only a request and returns an optional measurement. Overlay consumes snapshots through `IRouteSnapshotSink`. Test projects mirror the three source projects and are extension points for their owners.
