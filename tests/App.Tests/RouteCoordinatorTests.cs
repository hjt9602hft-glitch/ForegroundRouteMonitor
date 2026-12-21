using RouteMonitor.App;
using RouteMonitor.Core;

namespace RouteMonitor.App.Tests;

public sealed class RouteCoordinatorTests
{
    [Fact]
    public async Task Old_measurement_cannot_overwrite_new_route()
    {
        var monitor = new FakeMonitor();
        var latency = new ControlledLatency();
        var sink = new RecordingSink();
        var coordinator = new RouteCoordinator(monitor, latency, sink);
        using var stop = new CancellationTokenSource();
        var run = coordinator.RunAsync(stop.Token);
        monitor.Push(Snapshot("198.51.100.21") with { RouteKind = RouteKind.Direct, DisplayName = "direct-old" });
        await latency.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        monitor.Push(Snapshot("198.51.100.22") with { RouteKind = RouteKind.Direct, DisplayName = "direct-new" });
        await sink.WaitForCount(2);
        latency.CompleteOld();
        await Task.Delay(100);
        Assert.Equal("198.51.100.22", sink.Items.Last().RemoteAddress);
        Assert.Null(sink.Items.Last().Ping);
        stop.Cancel();
        monitor.Complete();
        await run;
    }

    [Fact]
    public async Task Vpn_node_snapshot_is_measured()
    {
        var monitor = new FakeMonitor();
        var latency = new ControlledLatency();
        var sink = new RecordingSink();
        var coordinator = new RouteCoordinator(monitor, latency, sink);
        using var stop = new CancellationTokenSource();
        var run = coordinator.RunAsync(stop.Token);
        monitor.Push(Snapshot("203.0.113.20") with { RouteKind = RouteKind.Vpn, DisplayName = "VPN·美国" });
        await latency.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, latency.CallCount);
        stop.Cancel(); monitor.Complete(); await run;
    }

    [Theory]
    [InlineData("127.0.0.1", RouteKind.Unknown, "绾胯矾鏈煡")]
    [InlineData("203.0.113.7", RouteKind.Unknown, "绾胯矾鏈煡")]
    [InlineData("203.0.113.7", RouteKind.Vpn, "proxy-v2rayN (mixed)")]
    public async Task Unknown_or_ambiguous_snapshots_are_presented_but_not_measured(string address, RouteKind kind, string label)
    {
        var monitor = new FakeMonitor();
        var latency = new ControlledLatency();
        var sink = new RecordingSink();
        var coordinator = new RouteCoordinator(monitor, latency, sink);
        using var stop = new CancellationTokenSource();
        var run = coordinator.RunAsync(stop.Token);
        monitor.Push(Snapshot(address) with { RouteKind = kind, DisplayName = label });
        await sink.WaitForCount(1);
        Assert.Null(sink.Items.Last().Ping);
        Assert.Equal(0, latency.CallCount);
        stop.Cancel(); monitor.Complete(); await run;
    }

    private static RouteSnapshot Snapshot(string address) => new(DateTimeOffset.UtcNow, "app", 1, address, 443, "TCP", null, null, null, null, RouteKind.Unknown, address, null);

    private sealed class FakeMonitor : IRouteMonitor
    {
        private readonly System.Threading.Channels.Channel<RouteSnapshot> _channel = System.Threading.Channels.Channel.CreateUnbounded<RouteSnapshot>();
        public void Push(RouteSnapshot value) => _channel.Writer.TryWrite(value);
        public void Complete() => _channel.Writer.TryComplete();
        public async IAsyncEnumerable<RouteSnapshot> WatchAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        { await foreach (var item in _channel.Reader.ReadAllAsync(cancellationToken)) yield return item; }
    }

    private sealed class ControlledLatency : ILatencyMeasurer
    {
        private readonly TaskCompletionSource<LatencyResult> _old = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public int CallCount => Volatile.Read(ref _calls);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<LatencyResult> MeasureAsync(LatencyRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1) { Started.TrySetResult(); return new ValueTask<LatencyResult>(_old.Task); }
            return ValueTask.FromResult(new LatencyResult(null, DateTimeOffset.UtcNow));
        }
        public void CompleteOld() => _old.TrySetResult(new LatencyResult(TimeSpan.FromMilliseconds(5), DateTimeOffset.UtcNow));
    }

    private sealed class RecordingSink : IRouteSnapshotSink
    {
        private readonly object _gate = new();
        private readonly List<RouteSnapshot> _items = [];
        private readonly SemaphoreSlim _changed = new(0);
        public IReadOnlyList<RouteSnapshot> Items { get { lock (_gate) return _items.ToArray(); } }
        public ValueTask PresentAsync(IReadOnlyList<RouteSnapshot> snapshots, CancellationToken cancellationToken = default)
        { lock (_gate) _items.AddRange(snapshots); _changed.Release(); return ValueTask.CompletedTask; }
        public async Task WaitForCount(int count)
        { while (Items.Count < count) await _changed.WaitAsync(TimeSpan.FromSeconds(2)); }
    }
}

