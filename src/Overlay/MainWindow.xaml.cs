using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RouteMonitor.Core;

namespace RouteMonitor.Overlay;

public partial class MainWindow : Window, IRouteSnapshotSink
{
    private const int WsExNoActivate = 0x08000000;
    private const int GwlExStyle = -20;
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const uint SwpNosize = 0x0001;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpNoactivate = 0x0010;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _hoverTimer;
    private readonly NotifyIcon _trayIcon;
    private readonly string _configPath;
    private readonly object _gate = new();
    private readonly OverlayDragMetrics _dragMetrics = new();
    private RouteSnapshot[] _snapshots = [];
    private RouteSnapshot[]? _pending;
    private bool _locked = true;
    private bool _mockEnabled;
    private bool _dragging;
    private bool _resizing;
    private bool _clickThrough = true;
    private bool _renderingHooked;
    private int _busy;
    private double _scale = OverlayLayout.MinScale;
    private double _liveVisual = 1;
    private long _lastScaleTick;
    private POINT _grabCursor;
    private int _grabScreenX, _grabScreenY, _grabPixelW, _grabPixelH;
    private double _grabScale, _grabWidth;
    private HwndSource? _source;
    private IntPtr _hwnd;

    public MainWindow() : this(OverlayConfig.DefaultPath) { }

    public MainWindow(string configPath)
    {
        _configPath = configPath;
        InitializeComponent();
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _refreshTimer.Tick += (_, _) => { if (!IsBusy) RenderLatest(); };
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = OverlayInteraction.HoverPollInterval };
        _hoverTimer.Tick += (_, _) => PollHoverEnter();
        var menu = new ContextMenuStrip();
        var lockItem = new ToolStripMenuItem("Unlock and move");
        lockItem.Click += (_, _) => SetLocked(!_locked, lockItem);
        menu.Items.Add(lockItem);
        var mockItem = new ToolStripMenuItem("Enable mock data") { CheckOnClick = true };
        mockItem.CheckedChanged += (_, _) => { _mockEnabled = mockItem.Checked; if (!_mockEnabled) _snapshots = []; RenderLatest(); };
        menu.Items.Add(mockItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => System.Windows.Application.Current.Shutdown());
        _trayIcon = new NotifyIcon { Icon = SystemIcons.Application, Text = "Route monitor", ContextMenuStrip = menu, Visible = true };
    }

    public bool IsBusy => System.Threading.Volatile.Read(ref _busy) != 0;

    public void StartSyntheticDrag(TimeSpan duration)
    {
        StartDrag();
        var start = System.Diagnostics.Stopwatch.StartNew();
        EventHandler? move = null;
        move = (_, _) =>
        {
            var t = start.Elapsed.TotalSeconds;
            SetWindowPos(Hwnd(), IntPtr.Zero,
                _grabScreenX + (int)(80 * Math.Sin(t * 2.2)),
                _grabScreenY + (int)(50 * Math.Cos(t * 1.7)),
                0, 0, SwpNosize | SwpNozorder | SwpNoactivate);
            if (start.Elapsed < duration) return;
            CompositionTarget.Rendering -= move;
            EndBusy();
        };
        CompositionTarget.Rendering += move;
    }

    public ValueTask PresentAsync(IReadOnlyList<RouteSnapshot> snapshots, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var copy = snapshots.ToArray();
        lock (_gate)
        {
            if (IsBusy)
            {
                _pending = copy;
                return ValueTask.CompletedTask;
            }
        }
        _ = Dispatcher.BeginInvoke(() => ApplySnapshots(copy), OverlayInteraction.SnapshotPriority);
        return ValueTask.CompletedTask;
    }

    public static string Format(RouteSnapshot? snapshot) => snapshot is null ? "-- | -- | PING --" : $"{snapshot.ProcessName} | {snapshot.DisplayName} | PING {FormatPing(snapshot.Ping)}";
    public static string FormatPing(TimeSpan? ping) => ping is null ? "--" : $"{ping.Value.TotalMilliseconds:0} ms";
    public static System.Windows.Media.Brush PingBrush(TimeSpan? ping) => ping is null ? System.Windows.Media.Brushes.White : ping.Value.TotalMilliseconds < 80 ? System.Windows.Media.Brushes.LimeGreen : ping.Value.TotalMilliseconds <= 150 ? System.Windows.Media.Brushes.Gold : System.Windows.Media.Brushes.OrangeRed;

    internal OverlaySettings CurrentSettings() => new() { Left = Left, Top = Top, Scale = _scale };

    private void ApplySnapshots(RouteSnapshot[] copy)
    {
        if (_mockEnabled || IsBusy) return;
        _snapshots = copy;
        RenderLatest();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var loaded = OverlayConfig.TryLoad(_configPath);
        if (loaded is not null)
        {
            Left = loaded.Left;
            Top = loaded.Top;
            ApplyScale(loaded.Scale);
        }
        else ApplyScale(OverlayLayout.MinScale);
        if (_hwnd == IntPtr.Zero) _hwnd = new WindowInteropHelper(this).Handle;
        _refreshTimer.Start();
        StartHoverTimer();
        PollHoverEnter();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        var ex = GetWindowLong(_hwnd, GwlExStyle);
        SetWindowLong(_hwnd, GwlExStyle, ex | WsExNoActivate);
        SetClickThrough(true);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        StopRenderingHook();
        StopHoverTimer();
        _refreshTimer.Stop();
        SaveSettings();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private void OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragging || _resizing || !_locked) return;
        SetClickThrough(true);
        SetChromeVisible(false);
        StartHoverTimer();
    }

    private void OnMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_dragging || _resizing || _clickThrough) return;
        if (ResizeGrip.IsMouseOver) return;
        StartDrag();
        CaptureMouse();
        e.Handled = true;
    }

    private void OnDragMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        StartDrag();
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void StartDrag()
    {
        if (_dragging) return;
        BeginBusy(dragging: true);
        GetCursorPos(out _grabCursor);
        if (GetWindowRect(Hwnd(), out var rect))
        {
            _grabScreenX = rect.Left;
            _grabScreenY = rect.Top;
        }
    }

    private void OnDragMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        GetCursorPos(out var cursor);
        SetWindowPos(Hwnd(), IntPtr.Zero,
            _grabScreenX + (cursor.X - _grabCursor.X),
            _grabScreenY + (cursor.Y - _grabCursor.Y),
            0, 0, SwpNosize | SwpNozorder | SwpNoactivate);
    }

    private void OnDragMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        if (sender is UIElement el) el.ReleaseMouseCapture();
        ReleaseMouseCapture();
        EndBusy();
        e.Handled = true;
    }

    private void OnResizeMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        BeginBusy(dragging: false);
        GetCursorPos(out _grabCursor);
        _grabScale = _scale;
        _grabWidth = Math.Max(1, ActualWidth);
        var grabHeight = Math.Max(1, ActualHeight);
        if (GetWindowRect(Hwnd(), out var rect))
        {
            _grabPixelW = Math.Max(1, rect.Right - rect.Left);
            _grabPixelH = Math.Max(1, rect.Bottom - rect.Top);
        }
        else
        {
            _grabPixelW = Math.Max(1, (int)_grabWidth);
            _grabPixelH = Math.Max(1, (int)grabHeight);
        }
        SizeToContent = SizeToContent.Manual;
        Width = _grabWidth;
        Height = grabHeight;
        _liveVisual = 1;
        _lastScaleTick = 0;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void OnResizeMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_resizing || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        GetCursorPos(out var cursor);
        var next = OverlayLayout.ScaleFromResize(_grabScale, _grabPixelW, _grabPixelW + (cursor.X - _grabCursor.X));
        var visual = OverlayInteraction.LiveVisualScale(_grabScale, next);
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var elapsedMs = (now - _lastScaleTick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (_lastScaleTick != 0 && elapsedMs < OverlayInteraction.LiveScaleThrottle.TotalMilliseconds && Math.Abs(visual - _liveVisual) < 0.01) return;
        _lastScaleTick = now;
        _scale = next;
        _liveVisual = visual;
        ScaleHost.RenderTransform = Math.Abs(visual - 1) < 0.001 ? Transform.Identity : new ScaleTransform(visual, visual);
        SetWindowPos(Hwnd(), IntPtr.Zero, 0, 0,
            Math.Max(1, (int)Math.Round(_grabPixelW * visual)),
            Math.Max(1, (int)Math.Round(_grabPixelH * visual)),
            SwpNomove | SwpNozorder | SwpNoactivate);
    }

    private void OnResizeMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_resizing) return;
        ((UIElement)sender).ReleaseMouseCapture();
        ScaleHost.RenderTransform = Transform.Identity;
        SizeToContent = SizeToContent.WidthAndHeight;
        Width = double.NaN;
        Height = double.NaN;
        ApplyScale(_scale);
        EndBusy();
        e.Handled = true;
    }

    private void BeginBusy(bool dragging)
    {
        _dragging = dragging;
        _resizing = !dragging;
        System.Threading.Volatile.Write(ref _busy, 1);
        StopHoverTimer();
        _dragMetrics.Begin();
        StartRenderingHook();
    }

    private void EndBusy()
    {
        StopRenderingHook();
        var report = _dragMetrics.End();
        if (report.DurationMs >= 500) OverlayDragMetrics.Write(report);
        _dragging = false;
        _resizing = false;
        System.Threading.Volatile.Write(ref _busy, 0);
        SyncPositionFromHwnd();
        SaveSettings();
        FlushPending();
        if (CursorOverWindow() || !_locked)
        {
            SetClickThrough(false);
            SetChromeVisible(true);
        }
        else
        {
            SetClickThrough(true);
            SetChromeVisible(false);
            StartHoverTimer();
        }
    }

    private void StartRenderingHook()
    {
        if (_renderingHooked) return;
        CompositionTarget.Rendering += OnRendering;
        _renderingHooked = true;
    }

    private void StopRenderingHook()
    {
        if (!_renderingHooked) return;
        CompositionTarget.Rendering -= OnRendering;
        _renderingHooked = false;
    }

    private void OnRendering(object? sender, EventArgs e) => _dragMetrics.OnFrame();

    private void SetLocked(bool locked, ToolStripMenuItem item)
    {
        _locked = locked;
        item.Text = locked ? "Unlock and move" : "Lock position";
        if (!locked)
        {
            StopHoverTimer();
            SetClickThrough(false);
            SetChromeVisible(true);
        }
        else
        {
            StartHoverTimer();
            PollHoverEnter();
        }
    }

    private void RenderLatest()
    {
        var snapshot = _mockEnabled ? MockSnapshot() : _snapshots.FirstOrDefault();
        var text = Format(snapshot);
        if (StatusText.Text != text) StatusText.Text = text;
        var brush = PingBrush(snapshot?.Ping);
        if (!ReferenceEquals(StatusText.Foreground, brush)) StatusText.Foreground = brush;
    }

    private RouteSnapshot? MockSnapshot() => new(DateTimeOffset.Now, "MockApp", 1, "203.0.113.1", 443, "TCP", "Mock adapter", null, null, null, RouteKind.Direct, "Mock route", TimeSpan.FromMilliseconds(72));

    private void ApplyScale(double scale)
    {
        _scale = OverlayLayout.ClampScale(scale);
        var font = OverlayLayout.FontSize(_scale);
        if (Math.Abs(StatusText.FontSize - font) > 0.01) StatusText.FontSize = font;
        var pad = OverlayLayout.Padding(_scale);
        Chrome.Padding = new Thickness(pad);
        Chrome.CornerRadius = new CornerRadius(OverlayLayout.CornerRadius(_scale));
        DragHandle.Width = OverlayLayout.HandleWidth(_scale);
        var grip = OverlayLayout.GripSize(_scale);
        ResizeGrip.Width = grip;
        ResizeGrip.Height = grip;
    }

    private void SaveSettings()
    {
        try { OverlayConfig.Save(_configPath, CurrentSettings()); }
        catch { }
    }

    private void StartHoverTimer()
    {
        if (!_hoverTimer.IsEnabled) _hoverTimer.Start();
    }

    private void StopHoverTimer()
    {
        if (_hoverTimer.IsEnabled) _hoverTimer.Stop();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmNcHitTest && _clickThrough && !_dragging && !_resizing)
        {
            handled = true;
            return new IntPtr(HtTransparent);
        }
        return IntPtr.Zero;
    }

    private void PollHoverEnter()
    {
        if (!OverlayInteraction.ShouldPollHover(_clickThrough, _dragging, _resizing)) return;
        if (!CursorOverWindow()) return;
        SetClickThrough(false);
        SetChromeVisible(true);
        StopHoverTimer();
    }

    private void SetChromeVisible(bool visible)
    {
        var o = visible ? 1.0 : 0.0;
        if (DragHandle.Opacity != o) DragHandle.Opacity = o;
        if (ResizeGrip.Opacity != o) ResizeGrip.Opacity = o;
    }

    private void SetClickThrough(bool clickThrough) => _clickThrough = clickThrough;

    private void FlushPending()
    {
        RouteSnapshot[]? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
        }
        if (pending is not null) ApplySnapshots(pending);
    }

    private void SyncPositionFromHwnd()
    {
        if (!GetWindowRect(Hwnd(), out var rect)) return;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is { } target)
        {
            var p = target.TransformFromDevice.Transform(new System.Windows.Point(rect.Left, rect.Top));
            Left = p.X;
            Top = p.Y;
        }
        else
        {
            Left = rect.Left;
            Top = rect.Top;
        }
    }

    private bool CursorOverWindow()
    {
        var hwnd = Hwnd();
        if (hwnd == IntPtr.Zero) return false;
        if (!GetWindowRect(hwnd, out var rect) || !GetCursorPos(out var cursor)) return false;
        return cursor.X >= rect.Left && cursor.X < rect.Right && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
    }

    private IntPtr Hwnd() => _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
}
