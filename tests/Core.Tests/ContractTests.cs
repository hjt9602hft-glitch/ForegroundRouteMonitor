using RouteMonitor.Core;

namespace RouteMonitor.Core.Tests;

public class ContractTests
{
    [Fact]
    public void Snapshot_AllowsUnknownRouteAndMissingPing()
    {
        var snapshot = new RouteSnapshot(DateTimeOffset.UtcNow, "sample", 12, null, null, "UDP", null, null, null, null, RouteKind.Unknown, "sample", null);
        Assert.Equal(RouteKind.Unknown, snapshot.RouteKind);
        Assert.Null(snapshot.Ping);
        Assert.Null(snapshot.RemoteAddress);
    }
}
