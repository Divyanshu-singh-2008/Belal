using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Belal.Core;
using Belal.Models;
using Belal.Services;

namespace Belal.App.Views;

public partial class MainView : UserControl
{
    public event EventHandler? SettingsRequested;

    private IConnectionEngine? _engine;
    private BelalSettings _settings = new();
    private CancellationTokenSource? _operationCts;
    private bool _isShuttingDown;

    public MainView()
    {
        InitializeComponent();
    }

    public void Initialize(IConnectionEngine engine, BelalSettings settings)
    {
        if (_engine is not null)
        {
            _engine.StateChanged -= Engine_StateChanged;
        }

        _engine = engine;
        _settings = settings;
        _engine.StateChanged += Engine_StateChanged;

        SyncFromSettings();
        RefreshEngineUi();
    }

    public void BeginShutdown()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;

        if (_engine is not null)
        {
            _engine.StateChanged -= Engine_StateChanged;
        }

        CancelOperationCts();
    }

    public void ReportError(string message)
    {
        if (_isShuttingDown)
        {
            return;
        }

        HeroPowerButton.State = EngineState.Error;
        HeroStatusText.State = EngineState.Error;
        HeroStatusText.SecondaryMessage = string.IsNullOrWhiteSpace(message)
            ? "Failed to toggle connection."
            : message;
    }

    public void SyncFromSettings()
    {
        HeroPowerButton.ReduceMotion = _settings.ReduceMotion;
    }

    public Task StartOnLaunchAsync(bool allowElevation)
    {
        return StartEngineAsync(allowElevation);
    }

    public async Task ToggleConnectionAsync()
    {
        if (_isShuttingDown || _engine is null)
        {
            return;
        }

        EngineState state = _engine.State;
        if (state is EngineState.Starting or EngineState.Stopping)
        {
            return;
        }

        if (state == EngineState.Running)
        {
            await StopEngineAsync();
        }
        else
        {
            await StartEngineAsync(allowElevation: true);
        }
    }

    private void SettingsGearButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isShuttingDown)
        {
            return;
        }

        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void HeroPowerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isShuttingDown || _engine is null)
        {
            return;
        }

        EngineState state = _engine.State;
        if (state is EngineState.Starting or EngineState.Stopping)
        {
            return;
        }

        if (state == EngineState.Running)
        {
            await StopEngineAsync();
        }
        else
        {
            await StartEngineAsync(allowElevation: true);
        }
    }

    private async Task StartEngineAsync(bool allowElevation)
    {
        if (_isShuttingDown || _engine is null)
        {
            return;
        }

        if (allowElevation)
        {
            EngineAssetInspectionResult preflight = await Task.Run(() => EngineEnvironment.InspectBundledAssets());
            if (_isShuttingDown)
            {
                return;
            }

            if (preflight.AllAssetsFound
                && preflight.IntegrityValid
                && !EngineEnvironment.IsRunningAsAdministrator())
            {
                if (TryRelaunchElevated("--autostart"))
                {
                    App.ReleaseSingleInstanceForElevation();
                    Application.Current?.Shutdown();
                    return;
                }
            }
        }

        if (_isShuttingDown)
        {
            return;
        }

        CancellationTokenSource cts = ReplaceOperationCts();
        string selectedMode = CommandLineHelper.NormalizeMode(_settings.DefaultMode);

        try
        {
            await _engine.StartAsync(selectedMode, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }

        if (!_isShuttingDown)
        {
            RefreshEngineUi();
        }
    }

    private async Task StopEngineAsync()
    {
        if (_isShuttingDown || _engine is null)
        {
            return;
        }

        CancellationTokenSource cts = ReplaceOperationCts();

        try
        {
            await _engine.StopAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
        }

        if (!_isShuttingDown)
        {
            RefreshEngineUi();
        }
    }

    private CancellationTokenSource ReplaceOperationCts()
    {
        CancelOperationCts();
        _operationCts = new CancellationTokenSource();
        return _operationCts;
    }

    private void CancelOperationCts()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _operationCts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void Engine_StateChanged(object? sender, EventArgs e)
    {
        if (_isShuttingDown)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            RefreshEngineUi();
        }
        else if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isShuttingDown)
                {
                    RefreshEngineUi();
                }
            });
        }
    }

    private void RefreshEngineUi()
    {
        if (_isShuttingDown || _engine is null)
        {
            return;
        }

        EngineState state = _engine.State;
        HeroPowerButton.State = state;
        HeroStatusText.State = state;

        HeroStatusText.SecondaryMessage = state switch
        {
            EngineState.Starting => "Starting connection...",
            EngineState.Running => "Connection is active",
            EngineState.Stopping => "Stopping connection...",
            EngineState.Error => string.IsNullOrWhiteSpace(_engine.LastError) ? "Failed to start connection." : _engine.LastError!,
            _ => "Belal is not running"
        };
    }

    private static bool TryRelaunchElevated(string arguments)
    {
        try
        {
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return false;
            }

            string fileName = processPath;
            string args = arguments;

            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                string? entryDll = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrWhiteSpace(entryDll))
                {
                    return false;
                }

                string siblingExe = Path.ChangeExtension(entryDll, ".exe");
                if (File.Exists(siblingExe))
                {
                    fileName = siblingExe;
                }
                else
                {
                    args = $"\"{entryDll}\" {arguments}";
                }
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = true,
                Verb = "runas"
            };

            using Process? launched = Process.Start(startInfo);
            return launched is not null;
        }
        catch
        {
            return false;
        }
    }
}
