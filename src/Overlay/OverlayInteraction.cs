using System.Windows.Threading;

namespace RouteMonitor.Overlay;

/// <summary>
/// Interaction policy: hover is event-driven once the window is hittable;
/// click-through enter detection polls slowly at idle priority; sampling and
/// config writes stay off the drag path.
/// </summary>
public static class OverlayInteraction
{
    public static readonly TimeSpan HoverPollInterval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan LiveScaleThrottle = TimeSpan.FromMilliseconds(16);
    public static DispatcherPriority SnapshotPriority => DispatcherPriority.ApplicationIdle;

    public static bool ShouldPollHover(bool clickThrough, bool dragging, bool resizing) =>
        clickThrough && !dragging && !resizing;

    public static bool ShouldSampleRoutes(bool dragging, bool resizing) => !dragging && !resizing;

    public static bool ShouldWriteConfigOnMove => false;

    public static double LiveVisualScale(double bakedScale, double liveScale)
    {
        var baked = OverlayLayout.ClampScale(bakedScale);
        if (baked <= 0) baked = OverlayLayout.MinScale;
        return OverlayLayout.ClampScale(liveScale) / baked;
    }
}
