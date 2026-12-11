using System.Security.Cryptography;

namespace Belal.Services;

/// <summary>
/// Pinned SHA-256 verification for bundled engine binaries.
/// </summary>
public static class EngineIntegrity
{
    // Update when engine binaries are replaced
    public const string CoreExecutableSha256 = "8D412B094BB9C137FF25BA9A794D1122ECC84BB776DEBFF6C249723A13CC31CD";
    public const string DriverDllSha256 = "6110BFA44667405179C3E15E12AF1B62037E447ED59B054B19042032995E6C7E";
    public const string DriverSysSha256 = "E69B5BA3F0CD6CFB2983E442636E7F0B342B61B15264B0328317D4559C82CF50";

    public static bool TryOpenAndVerify(
        string executablePath,
        out List<FileStream> lockedStreams,
        out EngineAssetInspectionResult inspection)
    {
        lockedStreams = new List<FileStream>(3);

        string resolvedExe = executablePath;
        string directory = Path.GetDirectoryName(resolvedExe) ?? string.Empty;
        string dllPath = Path.Combine(directory, EngineEnvironment.DriverDllName);
        string sysPath = Path.Combine(directory, EngineEnvironment.DriverSysName);

        bool exeExists = File.Exists(resolvedExe);
        bool dllExists = !string.IsNullOrEmpty(directory) && File.Exists(dllPath);
        bool sysExists = !string.IsNullOrEmpty(directory) && File.Exists(sysPath);

        if (!exeExists || !dllExists || !sysExists)
        {
            inspection = new EngineAssetInspectionResult(resolvedExe, exeExists, dllExists, sysExists, IntegrityValid: false);
            return false;
        }

        try
        {
            FileStream exeStream = new(resolvedExe, FileMode.Open, FileAccess.Read, FileShare.Read);
            lockedStreams.Add(exeStream);

            FileStream dllStream = new(dllPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            lockedStreams.Add(dllStream);

            FileStream sysStream = new(sysPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            lockedStreams.Add(sysStream);

            bool allMatch =
                MatchesSha256(exeStream, CoreExecutableSha256)
                && MatchesSha256(dllStream, DriverDllSha256)
                && MatchesSha256(sysStream, DriverSysSha256);

            inspection = new EngineAssetInspectionResult(resolvedExe, true, true, true, IntegrityValid: allMatch);
            if (!allMatch)
            {
                DisposeStreams(lockedStreams);
                lockedStreams.Clear();
                return false;
            }

            return true;
        }
        catch
        {
            DisposeStreams(lockedStreams);
            lockedStreams.Clear();
            inspection = new EngineAssetInspectionResult(resolvedExe, exeExists, dllExists, sysExists, IntegrityValid: false);
            return false;
        }
    }

    public static bool MatchesSha256(Stream stream, string expectedHex)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        byte[] hash = SHA256.HashData(stream);
        string actualHex = Convert.ToHexString(hash);
        return string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase);
    }

    public static void DisposeStreams(IEnumerable<FileStream> streams)
    {
        foreach (FileStream stream in streams)
        {
            try
            {
                stream.Dispose();
            }
            catch
            {
            }
        }
    }
}
