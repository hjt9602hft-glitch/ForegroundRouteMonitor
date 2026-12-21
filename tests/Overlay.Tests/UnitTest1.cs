using RouteMonitor.Core;
using RouteMonitor.Overlay;
using System.Windows.Media;

namespace RouteMonitor.Overlay.Tests;

public class OverlayTests
{
    [Theory]
    [InlineData(null, "--")]
    [InlineData(79.6, "80 ms")]
    [InlineData(80.0, "80 ms")]
    [InlineData(150.0, "150 ms")]
    public void PingFormattingIsStable(double? milliseconds, string expected) => Assert.Equal(expected, MainWindow.FormatPing(milliseconds is null ? null : TimeSpan.FromMilliseconds(milliseconds.Value)));

    [Fact]
    public void PingColorsUseRequestedBoundaries()
    {
        Assert.Same(Brushes.LimeGreen, MainWindow.PingBrush(TimeSpan.FromMilliseconds(79)));
        Assert.Same(Brushes.Gold, MainWindow.PingBrush(TimeSpan.FromMilliseconds(80)));
        Assert.Same(Brushes.Gold, MainWindow.PingBrush(TimeSpan.FromMilliseconds(150)));
        Assert.Same(Brushes.OrangeRed, MainWindow.PingBrush(TimeSpan.FromMilliseconds(151)));
        Assert.Same(Brushes.White, MainWindow.PingBrush(null));
    }

    [Fact]
    public void NullSnapshotShowsNoFakeRouteOrPing() => Assert.Equal("-- | -- | PING --", MainWindow.Format(null));

    [Fact]
    public void StartupHandler_DoesNotRecurseWhenBaseOnStartupReraisesEvent()
    {
        var bodyRuns = 0;
        var entries = OverlayStartup.InvokeHandlerSimulatingBaseOnStartupReraise(() => bodyRuns++);
        Assert.Equal(2, entries);
        Assert.Equal(1, bodyRuns);
    }
}

