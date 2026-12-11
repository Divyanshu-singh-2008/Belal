using Belal.Core;

namespace Belal.Services;

/// <summary>
/// Neutral stub implementation of IConnectionEngine for UI testing without spawning a process.
/// </summary>
public sealed class StubConnectionEngine : IConnectionEngine
{
    private readonly object _sync = new();
    private EngineState _state = EngineState.Stopped;
    private string? _lastError;

    public EngineState State
    {
        get { lock (_sync) return _state; }
    }

    public string? LastError
    {
        get { lock (_sync) return _lastError; }
    }

    public event EventHandler? StateChanged;

    public async Task StartAsync(string mode, CancellationToken ct)
    {
        SetState(EngineState.Starting, null);

        try
        {
            await Task.Delay(1200, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SetState(EngineState.Stopped, null);
            return;
        }

        SetState(EngineState.Error, "Connection engine is not active in stub mode.");
    }

    public Task StopAsync(CancellationToken ct)
    {
        SetState(EngineState.Stopped, null);
        return Task.CompletedTask;
    }

    private void SetState(EngineState nextState, string? error)
    {
        lock (_sync)
        {
            _state = nextState;
            _lastError = error;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
