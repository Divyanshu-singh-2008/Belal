namespace Belal.Core;

/// <summary>
/// Shared helpers for normalizing connection mode flags.
/// </summary>
public static class CommandLineHelper
{
    public const string Mode5 = "-5";
    public const string Mode9 = "-9";

    /// <summary>
    /// Ensures the mode is strictly one of the supported preset flags ("-5" or "-9").
    /// </summary>
    public static string NormalizeMode(string? mode)
    {
        return string.Equals(mode?.Trim(), Mode9, StringComparison.Ordinal) ? Mode9 : Mode5;
    }
}
