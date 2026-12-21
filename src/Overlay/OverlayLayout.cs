namespace RouteMonitor.Overlay;

/// <summary>
/// Overlay chrome geometry. Font, padding, and window size stay proportional so
/// the background hugs the text and scale never distorts the layout.
/// </summary>
public static class OverlayLayout
{
    public const double MinScale = 1;
    public const double MaxScale = 3;
    public const double BaseFontSize = 13;
    public const double BasePadding = 8;
    public const double BaseCornerRadius = 5;
    public const double BaseHandleWidth = 10;
    public const double BaseGripSize = 10;

    public static double ClampScale(double scale)
    {
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0) return MinScale;
        if (scale < MinScale) return MinScale;
        if (scale > MaxScale) return MaxScale;
        return scale;
    }

    public static double FontSize(double scale) => BaseFontSize * ClampScale(scale);
    public static double Padding(double scale) => BasePadding * ClampScale(scale);
    public static double CornerRadius(double scale) => BaseCornerRadius * ClampScale(scale);
    public static double HandleWidth(double scale) => BaseHandleWidth * ClampScale(scale);
    public static double GripSize(double scale) => BaseGripSize * ClampScale(scale);

    public static (double Width, double Height) FitContent(double textWidth, double textHeight, double scale)
    {
        var pad = Padding(scale);
        return (textWidth + pad * 2, textHeight + pad * 2);
    }

    public static double ScaleFromResize(double startScale, double startWidth, double newWidth)
    {
        var start = ClampScale(startScale);
        if (startWidth <= 0) return start;
        return ClampScale(start * (newWidth / startWidth));
    }
}
