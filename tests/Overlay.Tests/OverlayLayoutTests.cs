using RouteMonitor.Overlay;

namespace RouteMonitor.Overlay.Tests;

public class OverlayLayoutTests
{
    [Theory]
    [InlineData(0.2, 1)]
    [InlineData(1, 1)]
    [InlineData(2.4, 2.4)]
    [InlineData(3, 3)]
    [InlineData(4.8, 3)]
    [InlineData(double.NaN, 1)]
    [InlineData(0, 1)]
    [InlineData(-2, 1)]
    public void ClampScale_LimitsToOneThroughThree(double input, double expected) =>
        Assert.Equal(expected, OverlayLayout.ClampScale(input));

    [Fact]
    public void FontAndPadding_ScaleProportionally()
    {
        Assert.Equal(OverlayLayout.BaseFontSize, OverlayLayout.FontSize(1));
        Assert.Equal(OverlayLayout.BaseFontSize * 3, OverlayLayout.FontSize(3));
        Assert.Equal(OverlayLayout.BaseFontSize * 3, OverlayLayout.FontSize(9));
        Assert.Equal(OverlayLayout.BasePadding, OverlayLayout.Padding(1));
        Assert.Equal(OverlayLayout.BasePadding * 2, OverlayLayout.Padding(2));
    }

    [Fact]
    public void FitContent_WrapsTextWithUniformPadding()
    {
        var (w, h) = OverlayLayout.FitContent(120, 16, 1);
        Assert.Equal(120 + OverlayLayout.BasePadding * 2, w);
        Assert.Equal(16 + OverlayLayout.BasePadding * 2, h);
        var longer = OverlayLayout.FitContent(240, 16, 1);
        Assert.Equal(w + 120, longer.Width);
        Assert.Equal(h, longer.Height);
        var scaled = OverlayLayout.FitContent(120, 16, 2);
        Assert.Equal(120 + OverlayLayout.BasePadding * 4, scaled.Width);
        Assert.Equal(16 + OverlayLayout.BasePadding * 4, scaled.Height);
    }

    [Fact]
    public void FitContent_HasNoExtraEmptyRegionBeyondPadding()
    {
        var (w, h) = OverlayLayout.FitContent(80, 12, 1.5);
        var pad = OverlayLayout.Padding(1.5);
        Assert.Equal(80 + pad * 2, w);
        Assert.Equal(12 + pad * 2, h);
        Assert.Equal(pad * 2, w - 80);
        Assert.Equal(pad * 2, h - 12);
    }

    [Theory]
    [InlineData(1, 100, 100, 1)]
    [InlineData(1, 100, 200, 2)]
    [InlineData(1, 100, 400, 3)]
    [InlineData(1, 100, 40, 1)]
    [InlineData(2, 200, 100, 1)]
    [InlineData(1.5, 100, 250, 3)]
    public void ScaleFromResize_ClampsToOneThroughThree(double start, double startWidth, double newWidth, double expected) =>
        Assert.Equal(expected, OverlayLayout.ScaleFromResize(start, startWidth, newWidth));
}

public class OverlayConfigTests
{
    [Fact]
    public void Parse_LegacyPositionArray_DefaultsScaleToOne()
    {
        var settings = OverlayConfig.Parse("[152.5, 80]");
        Assert.Equal(152.5, settings.Left);
        Assert.Equal(80, settings.Top);
        Assert.Equal(1, settings.Scale);
    }

    [Fact]
    public void Parse_Object_ReadsPositionAndClampsScale()
    {
        var settings = OverlayConfig.Parse("""{"Left":10,"Top":20,"Scale":8}""");
        Assert.Equal(10, settings.Left);
        Assert.Equal(20, settings.Top);
        Assert.Equal(3, settings.Scale);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsPositionAndScale()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frm-overlay-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            OverlayConfig.Save(path, new OverlaySettings { Left = 41, Top = 42, Scale = 2.25 });
            var loaded = OverlayConfig.TryLoad(path);
            Assert.NotNull(loaded);
            Assert.Equal(41, loaded!.Left);
            Assert.Equal(42, loaded.Top);
            Assert.Equal(2.25, loaded.Scale);
        }
        finally { try { System.IO.File.Delete(path); } catch { } }
    }

    [Fact]
    public void Save_ClampsScaleBeforeWriting()
    {
        var json = OverlayConfig.Serialize(new OverlaySettings { Left = 1, Top = 2, Scale = 12 });
        var loaded = OverlayConfig.Parse(json);
        Assert.Equal(3, loaded.Scale);
        Assert.Equal(1, loaded.Left);
        Assert.Equal(2, loaded.Top);
    }

    [Fact]
    public void TryLoad_MissingFile_ReturnsNull()
    {
        Assert.Null(OverlayConfig.TryLoad(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frm-missing-" + Guid.NewGuid().ToString("N") + ".json")));
    }
}

public class OverlayInteractionTests
{
    [Fact]
    public void HoverPoll_OnlyWhileClickThroughAndIdle()
    {
        Assert.True(OverlayInteraction.ShouldPollHover(clickThrough: true, dragging: false, resizing: false));
        Assert.False(OverlayInteraction.ShouldPollHover(clickThrough: false, dragging: false, resizing: false));
        Assert.False(OverlayInteraction.ShouldPollHover(clickThrough: true, dragging: true, resizing: false));
        Assert.False(OverlayInteraction.ShouldPollHover(clickThrough: true, dragging: false, resizing: true));
        Assert.True(OverlayInteraction.HoverPollInterval >= TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public void SamplingAndConfig_StayOffTheDragPath()
    {
        Assert.False(OverlayInteraction.ShouldSampleRoutes(true, false));
        Assert.False(OverlayInteraction.ShouldSampleRoutes(false, true));
        Assert.True(OverlayInteraction.ShouldSampleRoutes(false, false));
        Assert.False(OverlayInteraction.ShouldWriteConfigOnMove);
        Assert.Equal(System.Windows.Threading.DispatcherPriority.ApplicationIdle, OverlayInteraction.SnapshotPriority);
    }

    [Fact]
    public void LiveVisualScale_IsRelativeToBakedScale()
    {
        Assert.Equal(1, OverlayInteraction.LiveVisualScale(1, 1));
        Assert.Equal(2, OverlayInteraction.LiveVisualScale(1, 2));
        Assert.Equal(1.5, OverlayInteraction.LiveVisualScale(2, 3));
    }

    [Fact]
    public void DragMetrics_FromIntervals_ReportsFpsAndP95()
    {
        var report = OverlayDragMetrics.FromIntervals([16.0, 16.2, 15.8, 16.5, 40.0], 1000);
        Assert.Equal(5, report.Frames);
        Assert.Equal(40.0, report.MaxIntervalMs);
        Assert.True(report.EstimatedFps > 40 && report.EstimatedFps < 70);
        Assert.True(report.P95IntervalMs >= 16.5);
    }

    [Fact]
    public void Probe_ComponentTimings_WriteReport()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frm-overlay-perf.json");
        OverlayConfig.Save(path, new OverlaySettings { Left = 1, Top = 1, Scale = 1 });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) OverlayConfig.Save(path, new OverlaySettings { Left = i, Top = i, Scale = 1 });
        sw.Stop();
        var saveMs = sw.Elapsed.TotalMilliseconds / 20;
        try { System.IO.File.Delete(path); } catch { }
        Assert.True(saveMs < 50, $"overlay.json save too slow: {saveMs:0.00} ms");
        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frm-overlay-save-ms.txt"), saveMs.ToString("0.000"));
    }
}
