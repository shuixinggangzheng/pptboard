using System.Windows;
using PPTBoard.App.Host;
using PPTBoard.Core.Bridges;
using PPTBoard.Core.Layout;
using PPTBoard.Wps;

namespace PPTBoard.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\PPTBoardOverlaySingleInstance";
    private Mutex? _instanceMutex;
    private SlideshowHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            AppLog.Warn("overlay already running, exiting duplicate instance");
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            AppLog.Error("unhandled UI exception", ex.Exception);
            ex.Handled = true;
        };

        bool debugShow = e.Args.Any(a => string.Equals(a, "--debug-show", StringComparison.OrdinalIgnoreCase));
        bool fakeShow = string.Equals(Environment.GetEnvironmentVariable("PPTBOARD_DEBUG_FAKE_SHOW"), "1", StringComparison.Ordinal);
        AppLog.DebugShow = debugShow;

        ISlideshowBridge bridge = fakeShow ? new FakeSlideshowBridge() : new ComSlideshowBridge();
        bridge.Refresh();

        // v0.1.1: show loading / windows ONLY if a slideshow is genuinely running at startup.
        bool showNow = debugShow || fakeShow || bridge.IsShowRunning || ShowWindowProbe.IsRunning();
        AppLog.Info($"startup v1.0.0 debugShow={debugShow} fakeShow={fakeShow} showNow={showNow} diag={bridge.Diagnostics}");

        if (showNow)
            await BootAsync(bridge, fakeShow);
        else
            await BootWithoutLoaderAsync(bridge, fakeShow);
    }

    private async Task BootAsync(ISlideshowBridge bridge, bool fakeShow)
    {
        var loader = new LoadingWindow();
        var m = LayoutSpec.Compute(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        loader.ApplyRect(m.LoadingRect);
        loader.Show();

        await Task.Yield();
        _host = new SlideshowHost(bridge, useWindowProbe: !fakeShow);
        _host.Start(initialShowVisible: true);
        loader.Close();
    }

    private async Task BootWithoutLoaderAsync(ISlideshowBridge bridge, bool fakeShow)
    {
        await Task.Yield();
        _host = new SlideshowHost(bridge, useWindowProbe: !fakeShow);
        _host.Start(initialShowVisible: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
