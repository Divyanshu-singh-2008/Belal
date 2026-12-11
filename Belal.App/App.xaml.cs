using System.Windows;

namespace Belal.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private SingleInstanceManager? _singleInstance;
    private Action? _emergencyCleanup;
    private int _cleanupRan;

    public static void ReleaseSingleInstanceForElevation()
    {
        if (Current is App app)
        {
            app._singleInstance?.Dispose();
            app._singleInstance = null;
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool fromElevation = e.Args.Any(arg =>
            string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase));
        bool startedWithWindows = e.Args.Any(arg =>
            string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase));

        _singleInstance = new SingleInstanceManager();
        if (!_singleInstance.TryAcquire(waitBrieflyForHandoff: fromElevation))
        {
            SingleInstanceManager.SignalExistingInstance();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, _) => RunEmergencyCleanup();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RunEmergencyCleanup();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RunEmergencyCleanup();
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        var mainWindow = new MainWindow(fromElevation, startedWithWindows);
        _emergencyCleanup = mainWindow.PerformEmergencyCleanup;
        MainWindow = mainWindow;

        _singleInstance.StartListening(() =>
        {
            if (!mainWindow.Dispatcher.HasShutdownStarted && !mainWindow.Dispatcher.HasShutdownFinished)
            {
                mainWindow.Dispatcher.BeginInvoke(mainWindow.BringToFront);
            }
        });

        if (mainWindow.ShouldStartHiddenToTray)
        {
            mainWindow.ScheduleStartupConnectIfNeeded();
        }
        else
        {
            mainWindow.Show();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        RunEmergencyCleanup();
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }

    private void RunEmergencyCleanup()
    {
        Action? cleanup = Volatile.Read(ref _emergencyCleanup);
        if (cleanup is null || Interlocked.Exchange(ref _cleanupRan, 1) != 0)
        {
            return;
        }

        _emergencyCleanup = null;

        try
        {
            cleanup.Invoke();
        }
        catch
        {
        }
    }
}
