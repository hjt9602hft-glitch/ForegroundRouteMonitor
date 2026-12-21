using System.Windows;
using System.Windows.Threading;
using RouteMonitor.App;
using RouteMonitor.Core;
using RouteMonitor.Latency;
using System.IO;

namespace RouteMonitor.Overlay;

/// <summary>
/// Reentrancy gate for the XAML <c>Startup=</c> handler.
/// <c>Application.OnStartup</c> raises the Startup event; calling <c>base.OnStartup</c>
/// from that handler re-enters the same handler until the stack overflows.
/// </summary>
public static class OverlayStartup
{
    public static bool TryEnter(ref int gate) => Interlocked.CompareExchange(ref gate, 1, 0) == 0;

    /// <summary>
    /// Models <c>Startup="OnStartup"</c> plus a mistaken <c>base.OnStartup</c> re-raise.
    /// The body must run once; a nested raise must not grow the stack.
    /// </summary>
    public static int InvokeHandlerSimulatingBaseOnStartupReraise(Action body)
    {
        var gate = 0;
        var entries = 0;
        void Handler()
        {
            entries++;
            if (entries > 32) throw new InvalidOperationException("Startup handler recursed without a reentrancy gate.");
            if (!TryEnter(ref gate)) return;
            Handler();
            body();
        }
        Handler();
        return entries;
    }
}

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    private CancellationTokenSource? _shutdown;
    private Task? _routeTask;
    private int _startupGate;

    private void OnStartup(object sender, StartupEventArgs e)
    {
        if (!OverlayStartup.TryEnter(ref _startupGate)) return;
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Any(a => string.Equals(a, "--bench-drag", StringComparison.OrdinalIgnoreCase)))
            window.Dispatcher.BeginInvoke(() => window.StartSyntheticDrag(TimeSpan.FromSeconds(10)), DispatcherPriority.Loaded);
        var rulesPath = Path.Combine(AppContext.BaseDirectory, "route-rules.json");
        StartMonitoring(new RouteMonitor.Core.ForegroundRouteMonitor(new RouteMonitorOptions
        {
            RulesPath = rulesPath,
            IsBusy = () => window.IsBusy
        }));
    }

    /// <summary>Called by the final Core composition root; test hosts may inject a fake monitor.</summary>
    public void StartMonitoring(IRouteMonitor monitor)
    {
        if (_routeTask is not null) throw new InvalidOperationException("Monitoring has already started.");
        if (MainWindow is not MainWindow window) throw new InvalidOperationException("Show the overlay window before starting monitoring.");
        _shutdown = new CancellationTokenSource();
        var coordinator = new RouteCoordinator(monitor, new LatencyMeasurer(), window);
        _routeTask = Task.Run(() => coordinator.RunAsync(_shutdown.Token));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shutdown?.Cancel();
        _shutdown?.Dispose();
        base.OnExit(e);
    }
}


