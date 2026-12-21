using RouteMonitor.Core;

namespace RouteMonitor.App;

public sealed class RouteCoordinator(IRouteMonitor monitor, ILatencyMeasurer latency, IRouteSnapshotSink sink)
{
    private long _version;
    private CancellationTokenSource? _measurement;

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await foreach (var snapshot in monitor.WatchAsync(cancellationToken).WithCancellation(cancellationToken))
            {
                var version = Interlocked.Increment(ref _version);
                var next = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var previous = Interlocked.Exchange(ref _measurement, next);
                previous?.Cancel();
                previous?.Dispose();
                var immediate = snapshot with { Ping = null };
                await sink.PresentAsync([immediate], cancellationToken);
                if (CanMeasure(immediate)) _ = MeasureAndPublishAsync(immediate, version, next);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    internal static bool CanMeasure(RouteSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.RemoteAddress) ||
            !System.Net.IPAddress.TryParse(snapshot.RemoteAddress, out var address) ||
            System.Net.IPAddress.IsLoopback(address)) return false;
        if (snapshot.RouteKind == RouteKind.Unknown || snapshot.DisplayName.Contains("mixed", StringComparison.OrdinalIgnoreCase) || snapshot.DisplayName.Contains("分流", StringComparison.Ordinal)) return false;
        return true;
    }

    private async Task MeasureAndPublishAsync(RouteSnapshot snapshot, long version, CancellationTokenSource owner)
    {
        try
        {
            var result = await latency.MeasureAsync(new(snapshot.RemoteAddress, snapshot.RemotePort, snapshot.Protocol), owner.Token);
            if (owner.IsCancellationRequested || version != Volatile.Read(ref _version)) return;
            await sink.PresentAsync([snapshot with { Ping = result.Ping }], owner.Token);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
    }
}

