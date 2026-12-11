using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Belal.Core;

namespace Belal.Services;

/// <summary>
/// Manages the bundled connection engine process lifecycle, output capture, Job Object binding, and clean WinDivert teardown.
/// </summary>
public sealed class ConnectionEngine : IConnectionEngine, IDisposable
{
    private const int StartupVerificationDelayMs = 1000;
    private const int MaxOutputLines = 100;
    private const int GracefulStopTimeoutMs = 1000;
    private const int ForceStopWaitTimeoutMs = 1500;
    private const int OutputDrainTimeoutMs = 150;
    private const int EmergencyExitWaitMs = 200;

    private static readonly object ConsoleSignalLock = new();

    private readonly object _sync = new();
    private readonly Func<string?> _executablePathProvider;
    private readonly Action<Action> _uiDispatch;
    private readonly Func<bool> _isAdministrator;
    private readonly bool _verifyIntegrity;
    private readonly Queue<string> _outputLines = new();

    private EngineState _state = EngineState.Stopped;
    private string? _lastError;
    private ProcessSession? _activeSession;
    private CancellationTokenSource? _startCts;
    private Task? _stopTask;
    private bool _disposed;

    public ConnectionEngine()
        : this(EngineEnvironment.ResolveBundledExecutablePath, null, null)
    {
    }

    public ConnectionEngine(Action<Action>? uiDispatch)
        : this(EngineEnvironment.ResolveBundledExecutablePath, uiDispatch, null)
    {
    }

    public ConnectionEngine(
        Func<string?> executablePathProvider,
        Action<Action>? uiDispatch = null,
        Func<bool>? isAdministrator = null,
        bool verifyIntegrity = true)
    {
        ArgumentNullException.ThrowIfNull(executablePathProvider);
        _executablePathProvider = executablePathProvider;
        _isAdministrator = isAdministrator ?? EngineEnvironment.IsRunningAsAdministrator;
        _verifyIntegrity = verifyIntegrity;

        if (uiDispatch is not null)
        {
            _uiDispatch = uiDispatch;
        }
        else
        {
            SynchronizationContext? captured = SynchronizationContext.Current;
            _uiDispatch = captured is not null
                ? action => captured.Post(static state => ((Action)state!)(), action)
                : static action => action();
        }
    }

    public EngineState State
    {
        get { lock (_sync) return _state; }
    }

    public string? LastError
    {
        get { lock (_sync) return _lastError; }
    }

    public IReadOnlyList<string> OutputLines
    {
        get
        {
            lock (_sync)
            {
                return _outputLines.ToArray();
            }
        }
    }

    public event EventHandler? StateChanged;

    public async Task StartAsync(string mode, CancellationToken ct)
    {
        CancellationTokenSource startCts;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_state is EngineState.Starting or EngineState.Running or EngineState.Stopping)
            {
                return;
            }

            _outputLines.Clear();
            _startCts?.Dispose();
            _startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            startCts = _startCts;
            _state = EngineState.Starting;
            _lastError = null;
        }

        RaiseStateChangedOnUiThread();

        List<FileStream> lockedStreams = new();

        try
        {
            // Perform SHA-256 verification and ACL inspection off the UI thread.
            (bool ok, EngineAssetInspectionResult inspection, string? preflightError, List<FileStream> streams) =
                await Task.Run(() => RunStartPreflight(), startCts.Token).ConfigureAwait(false);
            lockedStreams = streams;

            if (!ok)
            {
                EngineIntegrity.DisposeStreams(lockedStreams);
                lockedStreams.Clear();
                SetState(EngineState.Error, preflightError ?? "Unable to start the connection service.");
                return;
            }

            startCts.Token.ThrowIfCancellationRequested();

            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (startCts.IsCancellationRequested || _state != EngineState.Starting)
                {
                    EngineIntegrity.DisposeStreams(lockedStreams);
                    lockedStreams.Clear();
                    return;
                }
            }

            string resolvedExe = inspection.ExecutablePath;
            string workingDirectory = Path.GetDirectoryName(resolvedExe) ?? AppContext.BaseDirectory;
            string normalizedMode = CommandLineHelper.NormalizeMode(mode);

            var startInfo = new ProcessStartInfo
            {
                FileName = resolvedExe,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add(normalizedMode);

            ProcessSession? session = null;
            try
            {
                var process = new Process
                {
                    StartInfo = startInfo,
                    EnableRaisingEvents = true
                };

                session = new ProcessSession(process);

                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is null)
                    {
                        session.StdOutEof.TrySetResult(true);
                    }
                    else
                    {
                        AppendOutputLine(e.Data);
                    }
                };

                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is null)
                    {
                        session.StdErrEof.TrySetResult(true);
                    }
                    else
                    {
                        AppendOutputLine(e.Data);
                    }
                };

                process.Exited += (_, _) => HandleUnexpectedProcessExit(session);

                lock (_sync)
                {
                    if (_disposed || startCts.IsCancellationRequested || _state != EngineState.Starting)
                    {
                        session.Dispose();
                        return;
                    }

                    _activeSession = session;
                }

                if (!process.Start())
                {
                    ClearSessionIfActive(session);
                    session.Dispose();
                    SetState(EngineState.Error, "Unable to start the connection service.");
                    return;
                }

                session.HasStarted = true;
                session.JobObject = ProcessJobObject.TryCreateAndAssign(process);
                if (session.JobObject is null)
                {
                    Debug.WriteLine("[Belal] Warning: Unable to assign engine process to Job Object; continuing with fallback cleanup.");
                    AppendOutputLine("[Belal] Warning: Unable to assign engine process to Job Object.");
                }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                Task exitTask = process.WaitForExitAsync(startCts.Token);
                Task delayTask = Task.Delay(StartupVerificationDelayMs, startCts.Token);
                await Task.WhenAny(exitTask, delayTask).ConfigureAwait(false);

                startCts.Token.ThrowIfCancellationRequested();

                if (SafeHasExited(process))
                {
                    await WaitForOutputDrainAsync(session).ConfigureAwait(false);
                    int exitCode = SafeGetExitCode(process);
                    ClearSessionIfActive(session);
                    await Task.Run(() => WinDivertCleanup.TryStopDriverServices(300)).ConfigureAwait(false);
                    session.Dispose();
                    SetState(EngineState.Error, $"Unable to start the connection service (code {exitCode}).");
                    return;
                }

                bool exitedDuringPromotion = false;
                bool shouldNotifyRunning = false;

                lock (_sync)
                {
                    if (_disposed || session.StopRequested || !ReferenceEquals(_activeSession, session))
                    {
                        return;
                    }

                    session.MonitoringEnabled = true;
                    if (SafeHasExited(process))
                    {
                        exitedDuringPromotion = true;
                        session.MonitoringEnabled = false;
                        _activeSession = null;
                    }
                    else
                    {
                        _state = EngineState.Running;
                        _lastError = null;
                        shouldNotifyRunning = true;
                    }
                }

                if (exitedDuringPromotion)
                {
                    await WaitForOutputDrainAsync(session).ConfigureAwait(false);
                    int exitCode = SafeGetExitCode(process);
                    await Task.Run(() => WinDivertCleanup.TryStopDriverServices(300)).ConfigureAwait(false);
                    session.Dispose();
                    SetState(EngineState.Error, $"Unable to start the connection service (code {exitCode}).");
                    return;
                }

                if (shouldNotifyRunning)
                {
                    RaiseStateChangedOnUiThread();
                }
            }
            catch (OperationCanceledException)
            {
                await HandleStartInterruptionAsync(session, isFailure: false, errorMessage: null).ConfigureAwait(false);
            }
            catch
            {
                await HandleStartInterruptionAsync(
                    session,
                    isFailure: true,
                    errorMessage: "Unable to start the connection service.").ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            SetState(EngineState.Stopped, null);
        }
        finally
        {
            EngineIntegrity.DisposeStreams(lockedStreams);

            lock (_sync)
            {
                if (ReferenceEquals(_startCts, startCts))
                {
                    _startCts = null;
                }
            }

            startCts.Dispose();
        }
    }

    private (bool Ok, EngineAssetInspectionResult Inspection, string? ErrorMessage, List<FileStream> Streams) RunStartPreflight()
    {
        List<FileStream> lockedStreams = new();
        EngineAssetInspectionResult inspection;

        if (_verifyIntegrity)
        {
            string targetExe = _executablePathProvider() ?? EngineEnvironment.ResolveBundledExecutablePath();
            bool verified = EngineIntegrity.TryOpenAndVerify(targetExe, out lockedStreams, out inspection);
            if (!inspection.AllAssetsFound)
            {
                EngineIntegrity.DisposeStreams(lockedStreams);
                lockedStreams.Clear();
                return (false, inspection, "Required application files are missing. Reinstall Belal to repair.", lockedStreams);
            }

            if (!verified || !inspection.IntegrityValid)
            {
                EngineIntegrity.DisposeStreams(lockedStreams);
                lockedStreams.Clear();
                return (false, inspection, "Engine files failed integrity check. Reinstall Belal.", lockedStreams);
            }
        }
        else
        {
            inspection = EngineEnvironment.InspectBundledAssets(_executablePathProvider(), verifyIntegrity: false);
            if (!inspection.AllAssetsFound)
            {
                return (false, inspection, "Required application files are missing. Reinstall Belal to repair.", lockedStreams);
            }
        }

        if (!_isAdministrator())
        {
            EngineIntegrity.DisposeStreams(lockedStreams);
            lockedStreams.Clear();
            return (false, inspection, "Administrator permission is required to connect.", lockedStreams);
        }

        // Check install ACL before elevated launch (non-blocking warning shown in Settings).
        _ = EngineEnvironment.IsInstallationWritableByNonAdmins();
        return (true, inspection, null, lockedStreams);
    }

    public Task StopAsync(CancellationToken ct)
    {
        Task? stopToAwait = null;
        ProcessSession? sessionToStop = null;
        CancellationTokenSource? startCtsToCancel = null;
        TaskCompletionSource? stopTcs = null;
        bool raiseStopping = false;
        bool raiseStopped = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            if (_stopTask is { IsCompleted: false })
            {
                stopToAwait = _stopTask;
            }
            else if (_activeSession is not null)
            {
                sessionToStop = _activeSession;
                sessionToStop.StopRequested = true;
                sessionToStop.MonitoringEnabled = false;
                _activeSession = null;

                startCtsToCancel = _startCts;
                _state = EngineState.Stopping;
                _lastError = null;
                raiseStopping = true;

                stopTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _stopTask = stopTcs.Task;
                stopToAwait = stopTcs.Task;
            }
            else
            {
                startCtsToCancel = _startCts;
                if (_state != EngineState.Stopped || _lastError is not null)
                {
                    _state = EngineState.Stopped;
                    _lastError = null;
                    raiseStopped = true;
                }
            }
        }

        if (raiseStopping)
        {
            RaiseStateChangedOnUiThread();
        }

        CancelSafe(startCtsToCancel);

        if (raiseStopped)
        {
            RaiseStateChangedOnUiThread();
        }

        if (sessionToStop is not null && stopTcs is not null)
        {
            // Execute all process signaling, termination, and WinDivert cleanup off the UI thread.
            _ = Task.Run(() => FinishStopSessionAsync(sessionToStop, stopTcs));
        }

        return stopToAwait is not null
            ? WaitStopTaskAsync(stopToAwait, ct)
            : Task.CompletedTask;
    }

    public void Dispose()
    {
        ProcessSession? sessionToStop;
        CancellationTokenSource? startCts;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            sessionToStop = _activeSession;
            if (sessionToStop is not null)
            {
                sessionToStop.StopRequested = true;
                sessionToStop.MonitoringEnabled = false;
                _activeSession = null;
            }

            startCts = _startCts;
            _startCts = null;
            _state = EngineState.Stopped;
            _lastError = null;
        }

        CancelSafe(startCts);

        if (sessionToStop is not null)
        {
            try
            {
                if (sessionToStop.HasStarted && !SafeHasExited(sessionToStop.Process))
                {
                    // Emergency synchronous path: try graceful CTRL_C briefly before termination fallback,
                    // without blocking the UI thread for multi-second timeouts.
                    if (TrySendCtrlCToProcess(sessionToStop.Process.Id))
                    {
                        sessionToStop.Process.WaitForExit(EmergencyExitWaitMs);
                    }

                    if (!SafeHasExited(sessionToStop.Process))
                    {
                        try
                        {
                            sessionToStop.Process.Kill(entireProcessTree: true);
                        }
                        catch
                        {
                            sessionToStop.JobObject?.TryTerminate();
                        }

                        sessionToStop.Process.WaitForExit(EmergencyExitWaitMs);
                    }
                }

                WinDivertCleanup.TryStopDriverServices(200);
            }
            catch
            {
            }
            finally
            {
                sessionToStop.Dispose();
            }
        }
    }

    private async Task FinishStopSessionAsync(ProcessSession session, TaskCompletionSource stopTcs)
    {
        try
        {
            await TerminateSessionAsync(session).ConfigureAwait(false);
        }
        finally
        {
            session.Dispose();

            bool raiseStopped = false;
            lock (_sync)
            {
                if (ReferenceEquals(_stopTask, stopTcs.Task))
                {
                    _stopTask = null;
                }

                if (!_disposed && _state == EngineState.Stopping)
                {
                    _state = EngineState.Stopped;
                    _lastError = null;
                    raiseStopped = true;
                }
            }

            if (raiseStopped)
            {
                RaiseStateChangedOnUiThread();
            }

            stopTcs.TrySetResult();
        }
    }

    private async Task HandleStartInterruptionAsync(ProcessSession? session, bool isFailure, string? errorMessage)
    {
        if (session is null)
        {
            bool shouldNotify = false;
            lock (_sync)
            {
                if (!_disposed && _state == EngineState.Starting)
                {
                    _state = isFailure ? EngineState.Error : EngineState.Stopped;
                    _lastError = isFailure ? errorMessage : null;
                    shouldNotify = true;
                }
            }

            if (shouldNotify)
            {
                RaiseStateChangedOnUiThread();
            }
            return;
        }

        TaskCompletionSource? ownedStopTcs = null;
        bool ownedByUs = false;

        lock (_sync)
        {
            if (!session.StopRequested && ReferenceEquals(_activeSession, session))
            {
                ownedByUs = true;
                session.StopRequested = true;
                session.MonitoringEnabled = false;
                _activeSession = null;

                if (!isFailure && !_disposed)
                {
                    ownedStopTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _stopTask = ownedStopTcs.Task;
                }
            }
        }

        if (!ownedByUs)
        {
            return;
        }

        try
        {
            await Task.Run(() => TerminateSessionAsync(session)).ConfigureAwait(false);
        }
        finally
        {
            session.Dispose();

            bool shouldNotify = false;
            lock (_sync)
            {
                if (ownedStopTcs is not null && ReferenceEquals(_stopTask, ownedStopTcs.Task))
                {
                    _stopTask = null;
                }

                if (!_disposed)
                {
                    _state = isFailure ? EngineState.Error : EngineState.Stopped;
                    _lastError = isFailure ? errorMessage : null;
                    shouldNotify = true;
                }
            }

            if (shouldNotify)
            {
                RaiseStateChangedOnUiThread();
            }

            ownedStopTcs?.TrySetResult();
        }
    }

    private void HandleUnexpectedProcessExit(ProcessSession session)
    {
        lock (_sync)
        {
            if (_disposed || session.StopRequested || !session.MonitoringEnabled || !ReferenceEquals(_activeSession, session))
            {
                return;
            }

            session.MonitoringEnabled = false;
            _activeSession = null;
        }

        _ = Task.Run(() => FinalizeUnexpectedExitAsync(session));
    }

    private async Task FinalizeUnexpectedExitAsync(ProcessSession session)
    {
        try
        {
            await WaitForOutputDrainAsync(session).ConfigureAwait(false);
            WinDivertCleanup.TryStopDriverServices(300);

            int exitCode = SafeGetExitCode(session.Process);
            string? errorMessage = exitCode == 0 ? null : $"Connection stopped unexpectedly (code {exitCode}).";
            EngineState nextState = exitCode == 0 ? EngineState.Stopped : EngineState.Error;

            bool shouldNotify = false;
            lock (_sync)
            {
                if (_disposed || session.StopRequested || _state != EngineState.Running)
                {
                    return;
                }

                _state = nextState;
                _lastError = errorMessage;
                shouldNotify = true;
            }

            if (shouldNotify)
            {
                RaiseStateChangedOnUiThread();
            }
        }
        finally
        {
            session.Dispose();
        }
    }

    private void ClearSessionIfActive(ProcessSession session)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_activeSession, session))
            {
                session.MonitoringEnabled = false;
                _activeSession = null;
            }
        }
    }

    private void SetState(EngineState nextState, string? error)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_state == nextState && string.Equals(_lastError, error, StringComparison.Ordinal))
            {
                return;
            }

            _state = nextState;
            _lastError = error;
        }

        RaiseStateChangedOnUiThread();
    }

    private void RaiseStateChangedOnUiThread()
    {
        if (StateChanged is null)
        {
            return;
        }

        try
        {
            _uiDispatch(() => StateChanged?.Invoke(this, EventArgs.Empty));
        }
        catch
        {
        }
    }

    private void AppendOutputLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_sync)
        {
            while (_outputLines.Count >= MaxOutputLines)
            {
                _outputLines.Dequeue();
            }

            _outputLines.Enqueue(line.TrimEnd());
        }
    }

    private static async Task WaitStopTaskAsync(Task stopTask, CancellationToken ct)
    {
        if (ct.CanBeCanceled)
        {
            await stopTask.WaitAsync(ct).ConfigureAwait(false);
        }
        else
        {
            await stopTask.ConfigureAwait(false);
        }
    }

    private static async Task TerminateSessionAsync(ProcessSession session)
    {
        if (!session.HasStarted)
        {
            return;
        }

        try
        {
            if (!SafeHasExited(session.Process))
            {
                // First request a graceful shutdown so GoodbyeDPI runs WinDivertShutdown/WinDivertClose.
                if (TrySendCtrlCToProcess(session.Process.Id))
                {
                    try
                    {
                        using var graceCts = new CancellationTokenSource(GracefulStopTimeoutMs);
                        await session.Process.WaitForExitAsync(graceCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }
            }

            if (!SafeHasExited(session.Process))
            {
                try
                {
                    session.Process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
                catch (Win32Exception)
                {
                    session.JobObject?.TryTerminate();
                }
                catch (NotSupportedException)
                {
                    session.JobObject?.TryTerminate();
                }

                try
                {
                    using var forceCts = new CancellationTokenSource(ForceStopWaitTimeoutMs);
                    await session.Process.WaitForExitAsync(forceCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
        finally
        {
            await WaitForOutputDrainAsync(session).ConfigureAwait(false);
            WinDivertCleanup.TryStopDriverServices(400);
        }
    }

    private static bool TrySendCtrlCToProcess(int processId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (ConsoleSignalLock)
        {
            // Never detach if the host process already owns a console (e.g., dotnet run from terminal).
            if (GetConsoleWindow() != IntPtr.Zero)
            {
                return false;
            }

            bool attached = false;
            bool handlerSuppressed = false;
            try
            {
                if (!AttachConsole((uint)processId))
                {
                    return false;
                }

                attached = true;
                handlerSuppressed = SetConsoleCtrlHandler(IntPtr.Zero, add: true);
                return GenerateConsoleCtrlEvent(0 /* CTRL_C_EVENT */, 0);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (attached)
                {
                    FreeConsole();
                }

                if (handlerSuppressed)
                {
                    SetConsoleCtrlHandler(IntPtr.Zero, add: false);
                }
            }
        }
    }

    private static async Task WaitForOutputDrainAsync(ProcessSession session)
    {
        try
        {
            Task allEof = Task.WhenAll(session.StdOutEof.Task, session.StdErrEof.Task);
            await Task.WhenAny(allEof, Task.Delay(OutputDrainTimeoutMs)).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static bool SafeHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static int SafeGetExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }

    private static void CancelSafe(CancellationTokenSource? cts)
    {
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
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handlerRoutine, [MarshalAs(UnmanagedType.Bool)] bool add);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    private sealed class ProcessSession : IDisposable
    {
        private int _disposed;

        public ProcessSession(Process process)
        {
            Process = process;
        }

        public Process Process { get; }
        public ProcessJobObject? JobObject { get; set; }
        public TaskCompletionSource<bool> StdOutEof { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> StdErrEof { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HasStarted { get; set; }
        public bool StopRequested { get; set; }
        public bool MonitoringEnabled { get; set; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                StdOutEof.TrySetResult(true);
                StdErrEof.TrySetResult(true);
                Process.Dispose();
                JobObject?.Dispose();
            }
        }
    }
}
