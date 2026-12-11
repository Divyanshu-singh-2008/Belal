namespace Belal.Core;

/// <summary>
/// Abstraction for controlling the connection engine lifecycle.
/// </summary>
public interface IConnectionEngine
{
    EngineState State { get; }
    string? LastError { get; }
    event EventHandler? StateChanged;

    Task StartAsync(string mode, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
}
