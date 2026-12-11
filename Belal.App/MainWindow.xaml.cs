using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Belal.Core;
using Belal.Models;
using Belal.Services;
using Wpf.Ui.Controls;

namespace Belal.App;

public partial class MainWindow : FluentWindow
{
    private static readonly TimeSpan ShutdownStopTimeout = TimeSpan.FromSeconds(4);

    private readonly BelalSettingsService _settingsService = new();
    private readonly BelalSettings _settings;
    private readonly IConnectionEngine _engine;
    private readonly TrayIconService _trayIcon;
    private readonly bool _autoStartFromElevation;

    private bool _isExplicitExit;
    private bool _isShuttingDown;
    private bool _shutdownReadyToClose;
    private int _startupConnectInitiated;
    private int _cleanupCompleted;
    private int _settingsSavedOnExit;

    public MainWindow()
        : this(autoStartFromElevation: false, startedWithWindows: false)
    {
    }

    public MainWindow(bool autoStartFromElevation, bool startedWithWindows)
    {
        _autoStartFromElevation = autoStartFromElevation;
        _ = startedWithWindows;

        InitializeComponent();

        if (!WindowBackdrop.IsSupported(WindowBackdropType.Mica))
        {
            WindowBackdropType = WindowBackdropType.None;
            Background = TryFindResource("BelalFallbackBgBrush") as Brush
                ?? new SolidColorBrush(Color.FromRgb(0x0B, 0x10, 0x15));
        }

        _settings = _settingsService.Load();
        _settings.StartWithWindows = StartupTaskService.IsEnabled();

        if (_settings.FollowSystemMotion)
        {
            _settings.ReduceMotion = !SystemParameters.ClientAreaAnimation;
        }

        MotionPreferences.Instance.ReduceMotion = _settings.ReduceMotion;
        RestoreWindowBounds();

        _engine = new ConnectionEngine(DispatchToUiThread);
        _engine.StateChanged += Engine_StateChanged;

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += (_, _) => Dispatcher.BeginInvoke(BringToFront);
        _trayIcon.ToggleConnectionRequested += (_, _) => Dispatcher.BeginInvoke(() => _ = HandleTrayToggleConnectionAsync());
        _trayIcon.ExitRequested += (_, _) => Dispatcher.BeginInvoke(BeginFullExit);
        _trayIcon.UpdateEngineState(_engine.State);
        UpdateTrayVisibility();

        HeroMainView.Initialize(_engine, _settings);
        AppSettingsView.Initialize(_settings, _settingsService, _engine);

        HeroMainView.SettingsRequested += (_, _) => ShowSettings(true);

        AppSettingsView.BackRequested += (_, _) => ShowSettings(false);
        AppSettingsView.SettingsUpdated += (_, _) =>
        {
            MotionPreferences.Instance.ReduceMotion = _settings.ReduceMotion;
            _settingsService.Save(_settings);
            HeroMainView.SyncFromSettings();
            UpdateTrayVisibility();
        };

        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        StateChanged += MainWindow_StateChanged;
        LocationChanged += MainWindow_BoundsChanged;
        SizeChanged += MainWindow_BoundsChanged;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;

        if (Application.Current is not null)
        {
            Application.Current.Exit += CurrentApplication_Exit;
            Application.Current.SessionEnding += CurrentApplication_SessionEnding;
        }

        Loaded += MainWindow_Loaded;
    }

    public bool ShouldStartHiddenToTray => _settings.StartMinimizedToTray;

    public void ScheduleStartupConnectIfNeeded()
    {
        if (Interlocked.Exchange(ref _startupConnectInitiated, 1) != 0)
        {
            return;
        }

        Dispatcher.BeginInvoke(async () => await RunStartupConnectAsync());
    }

    public void BringToFront()
    {
        if (_isShuttingDown)
        {
            return;
        }

        ShowInTaskbar = true;
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public void PerformEmergencyCleanup()
    {
        if (Interlocked.Exchange(ref _cleanupCompleted, 1) != 0)
        {
            return;
        }

        _isShuttingDown = true;

        try
        {
            if (Dispatcher.CheckAccess())
            {
                HeroMainView.BeginShutdown();
                _trayIcon.Dispose();
            }
            else if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    HeroMainView.BeginShutdown();
                    _trayIcon.Dispose();
                });
            }
        }
        catch
        {
        }

        try
        {
            (_engine as IDisposable)?.Dispose();
        }
        catch
        {
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        if (Interlocked.Exchange(ref _startupConnectInitiated, 1) != 0)
        {
            return;
        }

        await RunStartupConnectAsync();
    }

    private async Task RunStartupConnectAsync()
    {
        if (_autoStartFromElevation)
        {
            await HeroMainView.StartOnLaunchAsync(allowElevation: false);
        }
        else if (_settings.ConnectAutomatically)
        {
            await HeroMainView.StartOnLaunchAsync(allowElevation: true);
        }
    }

    private void Engine_StateChanged(object? sender, EventArgs e)
    {
        if (!_isShuttingDown)
        {
            _trayIcon.UpdateEngineState(_engine.State);
        }
    }

    private void UpdateTrayVisibility()
    {
        _trayIcon.IsVisible = _settings.MinimizeToTray || ShouldStartHiddenToTray;
    }

    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!_settings.FollowSystemMotion)
        {
            return;
        }

        DispatchToUiThread(() =>
        {
            bool reduce = !SystemParameters.ClientAreaAnimation;
            if (_settings.ReduceMotion == reduce)
            {
                return;
            }

            _settings.ReduceMotion = reduce;
            MotionPreferences.Instance.ReduceMotion = reduce;
            HeroMainView.SyncFromSettings();
            AppSettingsView.SyncMotionFromSystem();
        });
    }

    private void DispatchToUiThread(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.BeginInvoke(action);
        }
    }

    private void ShowSettings(bool openSettings)
    {
        if (openSettings)
        {
            AppSettingsView.RefreshStatus();
            TransitionViews(MainViewContainer, MainViewTransform, SettingsViewContainer, SettingsViewTransform);
        }
        else
        {
            HeroMainView.SyncFromSettings();
            TransitionViews(SettingsViewContainer, SettingsViewTransform, MainViewContainer, MainViewTransform);
        }
    }

    private void TransitionViews(
        FrameworkElement outgoing,
        TranslateTransform outgoingTransform,
        FrameworkElement incoming,
        TranslateTransform incomingTransform)
    {
        incoming.Visibility = Visibility.Visible;

        if (MotionPreferences.Instance.ReduceMotion)
        {
            outgoing.BeginAnimation(OpacityProperty, null);
            outgoingTransform.BeginAnimation(TranslateTransform.YProperty, null);
            outgoing.Opacity = 0;
            outgoing.Visibility = Visibility.Collapsed;

            incoming.BeginAnimation(OpacityProperty, null);
            incomingTransform.BeginAnimation(TranslateTransform.YProperty, null);
            incoming.Opacity = 1;
            incomingTransform.Y = 0;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var outFade = new DoubleAnimation(outgoing.Opacity, 0, duration) { EasingFunction = ease };
        var outSlide = new DoubleAnimation(0, -12, duration) { EasingFunction = ease };
        outFade.Completed += (_, _) =>
        {
            if (outgoing.Opacity < 0.05)
            {
                outgoing.Visibility = Visibility.Collapsed;
            }
        };

        outgoing.BeginAnimation(OpacityProperty, outFade);
        outgoingTransform.BeginAnimation(TranslateTransform.YProperty, outSlide);

        incoming.Opacity = 0;
        incomingTransform.Y = 12;

        var inFade = new DoubleAnimation(0, 1, duration) { EasingFunction = ease };
        var inSlide = new DoubleAnimation(12, 0, duration) { EasingFunction = ease };

        incoming.BeginAnimation(OpacityProperty, inFade);
        incomingTransform.BeginAnimation(TranslateTransform.YProperty, inSlide);
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (!_isExplicitExit && _settings.MinimizeToTray && WindowState == WindowState.Minimized)
        {
            HideToTray();
        }
    }

    private void HideToTray()
    {
        _trayIcon.IsVisible = true;
        ShowInTaskbar = false;
        Hide();
    }

    private void MainWindow_BoundsChanged(object? sender, EventArgs e)
    {
        if (IsLoaded && WindowState == WindowState.Normal && IsVisible)
        {
            CaptureWindowBounds();
        }
    }

    private void RestoreWindowBounds()
    {
        double targetWidth = _settings.WindowWidth is >= 400 and <= 2400
            ? _settings.WindowWidth.Value
            : 420;
        double targetHeight = _settings.WindowHeight is >= 560 and <= 2000
            ? _settings.WindowHeight.Value
            : 640;

        Width = Math.Min(targetWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Min(targetHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
        {
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            bool visibleOnScreen =
                left + Width > vLeft + 40
                && left < vRight - 40
                && top + 40 > vTop
                && top < vBottom - 40;

            if (visibleOnScreen)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
                return;
            }
        }

        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void CaptureWindowBounds()
    {
        if (!IsLoaded
            || WindowState != WindowState.Normal
            || double.IsNaN(Left)
            || double.IsNaN(Top)
            || double.IsNaN(Width)
            || double.IsNaN(Height))
        {
            return;
        }

        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.WindowWidth = Width;
        _settings.WindowHeight = Height;
    }

    private void SaveSettingsSafely(bool markFinalExitSave = false)
    {
        if (markFinalExitSave && Interlocked.Exchange(ref _settingsSavedOnExit, 1) != 0)
        {
            return;
        }

        try
        {
            CaptureWindowBounds();
            _settingsService.Save(_settings);
        }
        catch
        {
        }
    }

    private async Task HandleTrayToggleConnectionAsync()
    {
        if (_isShuttingDown)
        {
            return;
        }

        try
        {
            await HeroMainView.ToggleConnectionAsync();
        }
        catch (Exception ex)
        {
            HeroMainView.ReportError(ex.Message);
        }
    }

    private void BeginFullExit()
    {
        _isExplicitExit = true;
        if (!_isShuttingDown)
        {
            Close();
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_shutdownReadyToClose)
        {
            return;
        }

        if (_isShuttingDown)
        {
            e.Cancel = true;
            return;
        }

        if (!_isExplicitExit && _settings.MinimizeToTray)
        {
            SaveSettingsSafely();
            e.Cancel = true;
            HideToTray();
            return;
        }

        _isShuttingDown = true;
        SaveSettingsSafely(markFinalExitSave: true);
        HeroMainView.BeginShutdown();
        _trayIcon.IsVisible = false;

        if (_engine.State is EngineState.Stopped or EngineState.Error)
        {
            PerformEmergencyCleanup();
            _shutdownReadyToClose = true;
            return;
        }

        e.Cancel = true;

        // Hide the window immediately so close feels instant while async cleanup completes off the UI thread.
        ShowInTaskbar = false;
        if (IsVisible)
        {
            Hide();
        }

        try
        {
            using var shutdownCts = new CancellationTokenSource(ShutdownStopTimeout);
            await _engine.StopAsync(shutdownCts.Token);
        }
        catch
        {
        }

        PerformEmergencyCleanup();
        _shutdownReadyToClose = true;
        Close();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _engine.StateChanged -= Engine_StateChanged;
        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

        if (Application.Current is not null)
        {
            Application.Current.Exit -= CurrentApplication_Exit;
            Application.Current.SessionEnding -= CurrentApplication_SessionEnding;
        }

        SaveSettingsSafely(markFinalExitSave: true);
        PerformEmergencyCleanup();
    }

    private void CurrentApplication_Exit(object? sender, ExitEventArgs e)
    {
        PerformEmergencyCleanup();
    }

    private void CurrentApplication_SessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        _isExplicitExit = true;
        _isShuttingDown = true;
        SaveSettingsSafely(markFinalExitSave: true);
        PerformEmergencyCleanup();
    }
}
