namespace Belal.Models;

/// <summary>
/// Persisted application preferences for Belal.
/// </summary>
public sealed class BelalSettings
{
    public string DefaultMode { get; set; } = "-5";
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool ConnectAutomatically { get; set; }
    public bool ReduceMotion { get; set; }
    public bool FollowSystemMotion { get; set; } = true;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
}
