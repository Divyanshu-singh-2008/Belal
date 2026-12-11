namespace Belal.Core;

/// <summary>
/// Represents the lifecycle state of the connection engine.
/// </summary>
public enum EngineState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}
