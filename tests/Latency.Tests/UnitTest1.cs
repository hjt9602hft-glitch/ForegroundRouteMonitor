using RouteMonitor.Core;
using RouteMonitor.Latency;

namespace RouteMonitor.Latency.Tests;

public class LatencyMeasurerTests
{
    private static LatencyMeasurer Create(LatencyOptions? options, Func<string, int, CancellationToken, Task<TimeSpan?>> icmp, Func<string, int, CancellationToken, Task<TimeSpan?>> tcp) => new(options ?? new LatencyOptions { MinimumInterval = TimeSpan.Zero }, icmp, tcp);
    private static LatencyRequest Request(string host = "10.0.0.1") => new(host, 80, "TCP");

    [Fact]
    public async Task NullPortStillRunsIcmp()
    {
        var icmpCalls = 0; var tcpCalls = 0;
        var m = Create(null, (_, port, _) => { icmpCalls++; Assert.Equal(0, port); return Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(12)); }, (_, _, _) => { tcpCalls++; return Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(20)); });
        var result = await m.MeasureAsync(new("10.0.0.1", null, "UDP"));
        Assert.Equal(TimeSpan.FromMilliseconds(12), result.Ping); Assert.Equal(1, icmpCalls); Assert.Equal(0, tcpCalls);
    }

    [Fact]
    public void RejectsBudgetOverOneSecond() => Assert.Throws<ArgumentOutOfRangeException>(() => Create(new LatencyOptions { RequestBudget = TimeSpan.FromSeconds(1.001) }, (_, _, _) => Task.FromResult<TimeSpan?>(null), (_, _, _) => Task.FromResult<TimeSpan?>(null)));

    [Fact]
    public async Task FailedSampleIsNotRevivedByRateLimit()
    {
        var succeed = true;
        var m = Create(new LatencyOptions { MinimumInterval = TimeSpan.FromHours(1) }, (_, _, _) => Task.FromResult<TimeSpan?>(null), (_, _, _) => Task.FromResult(succeed ? TimeSpan.FromMilliseconds(50) : (TimeSpan?)null));
        var req = Request(); Assert.Equal(TimeSpan.FromMilliseconds(50), (await m.MeasureAsync(req)).Ping); succeed = false;
        var other = req with { RemoteAddress = "10.0.0.2" }; Assert.Null((await m.MeasureAsync(other)).Ping); Assert.Null((await m.MeasureAsync(other)).Ping);
    }

    [Fact]
    public async Task IcmpFailureFallsBackToTcp()
    {
        var tcp = 0; var m = Create(null, (_, _, _) => Task.FromResult<TimeSpan?>(null), (_, _, _) => { tcp++; return Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(25)); });
        Assert.Equal(TimeSpan.FromMilliseconds(25), (await m.MeasureAsync(Request())).Ping); Assert.Equal(1, tcp);
    }

    [Fact]
    public async Task NonCooperativeIcmpTimeoutStillFallsBack()
    {
        var tcp = 0; var m = Create(new LatencyOptions { RequestBudget = TimeSpan.FromMilliseconds(180), IcmpBudget = TimeSpan.FromMilliseconds(40), MinimumInterval = TimeSpan.Zero }, (_, _, _) => new TaskCompletionSource<TimeSpan?>().Task, (_, _, _) => { tcp++; return Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(10)); });
        var watch = System.Diagnostics.Stopwatch.StartNew(); var result = await m.MeasureAsync(Request());
        Assert.Equal(TimeSpan.FromMilliseconds(10), result.Ping); Assert.Equal(1, tcp); Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(180));
    }

    [Fact]
    public async Task OverallTimeoutReturnsNull()
    {
        var m = Create(new LatencyOptions { RequestBudget = TimeSpan.FromMilliseconds(80), IcmpBudget = TimeSpan.FromMilliseconds(30), MinimumInterval = TimeSpan.Zero }, (_, _, _) => new TaskCompletionSource<TimeSpan?>().Task, (_, _, _) => new TaskCompletionSource<TimeSpan?>().Task);
        Assert.Null((await m.MeasureAsync(Request())).Ping);
    }

    [Fact]
    public async Task SmoothsSuccessfulSamples()
    {
        var sample = TimeSpan.FromMilliseconds(100); var m = Create(new LatencyOptions { SmoothingFactor = .5, MinimumInterval = TimeSpan.Zero }, (_, _, _) => Task.FromResult<TimeSpan?>(sample), (_, _, _) => Task.FromResult<TimeSpan?>(null));
        Assert.Equal(TimeSpan.FromMilliseconds(100), (await m.MeasureAsync(Request())).Ping); sample = TimeSpan.FromMilliseconds(200);
        Assert.Equal(TimeSpan.FromMilliseconds(150), (await m.MeasureAsync(Request())).Ping);
    }

    [Fact]
    public async Task TargetChangeResetsSmoothing()
    {
        var sample = TimeSpan.FromMilliseconds(100); var m = Create(new LatencyOptions { SmoothingFactor = .5, MinimumInterval = TimeSpan.Zero }, (_, _, _) => Task.FromResult<TimeSpan?>(sample), (_, _, _) => Task.FromResult<TimeSpan?>(null));
        await m.MeasureAsync(Request()); sample = TimeSpan.FromMilliseconds(240);
        Assert.Equal(TimeSpan.FromMilliseconds(240), (await m.MeasureAsync(Request("10.0.0.2"))).Ping);
    }

    [Fact]
    public async Task CancellationPropagates()
    {
        var m = Create(new LatencyOptions { MinimumInterval = TimeSpan.Zero }, (_, _, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith<TimeSpan?>(_ => null), (_, _, _) => Task.FromResult<TimeSpan?>(null));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await m.MeasureAsync(Request(), cts.Token));
    }
}
