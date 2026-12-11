using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Belal.Services;

public sealed record EngineAssetInspectionResult(
    string ExecutablePath,
    bool ExecutableFound,
    bool DriverDllFound,
    bool DriverSysFound,
    bool IntegrityValid)
{
    public bool AllAssetsFound => ExecutableFound && DriverDllFound && DriverSysFound;

    public IReadOnlyList<string> GetMissingFileNames()
    {
        var missing = new List<string>(3);
        if (!ExecutableFound)
        {
            missing.Add(Path.GetFileName(ExecutablePath));
        }

        if (!DriverDllFound)
        {
            missing.Add(EngineEnvironment.DriverDllName);
        }

        if (!DriverSysFound)
        {
            missing.Add(EngineEnvironment.DriverSysName);
        }

        return missing;
    }
}

/// <summary>
/// Resolves bundled engine runtime paths, verifies integrity and directory ACLs, and checks Windows elevation.
/// </summary>
public static class EngineEnvironment
{
    private const string CoreFolderName = "core";
    private const string CoreExecutableName = "belal-core.exe";
    public const string DriverDllName = "WinDivert.dll";
    public const string DriverSysName = "WinDivert64.sys";

    public static string BundledDirectory =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, CoreFolderName));

    public static string ResolveBundledExecutablePath()
    {
        return Path.GetFullPath(Path.Combine(BundledDirectory, CoreExecutableName));
    }

    public static string? ResolveCurrentExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        string? entryDll = Assembly.GetEntryAssembly()?.Location;
        if (string.IsNullOrWhiteSpace(entryDll))
        {
            return processPath;
        }

        string siblingExe = Path.ChangeExtension(entryDll, ".exe");
        return File.Exists(siblingExe) ? siblingExe : processPath;
    }

    public static EngineAssetInspectionResult InspectBundledAssets(
        string? overrideExecutablePath = null,
        bool verifyIntegrity = true)
    {
        string resolvedExe = string.IsNullOrWhiteSpace(overrideExecutablePath)
            ? ResolveBundledExecutablePath()
            : SafeGetFullPath(overrideExecutablePath.Trim().Trim('"'));

        if (verifyIntegrity)
        {
            EngineIntegrity.TryOpenAndVerify(resolvedExe, out List<FileStream> streams, out EngineAssetInspectionResult verifiedResult);
            EngineIntegrity.DisposeStreams(streams);
            return verifiedResult;
        }

        bool exeExists = File.Exists(resolvedExe);
        string? directory = Path.GetDirectoryName(resolvedExe);
        bool dllExists = !string.IsNullOrEmpty(directory) && File.Exists(Path.Combine(directory, DriverDllName));
        bool sysExists = !string.IsNullOrEmpty(directory) && File.Exists(Path.Combine(directory, DriverSysName));
        return new EngineAssetInspectionResult(resolvedExe, exeExists, dllExists, sysExists, IntegrityValid: exeExists && dllExists && sysExists);
    }

    public static bool IsInstallationWritableByNonAdmins()
    {
        string? exeDir = Path.GetDirectoryName(ResolveCurrentExecutablePath());
        return IsDirectoryWritableByNonAdmins(exeDir) || IsDirectoryWritableByNonAdmins(BundledDirectory);
    }

    public static bool IsDirectoryWritableByNonAdmins(string? directoryPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return false;
        }

        try
        {
            var dirInfo = new DirectoryInfo(directoryPath);
            DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);
            AuthorizationRuleCollection rules = security.GetAccessRules(
                includeExplicit: true,
                includeInherited: true,
                targetType: typeof(SecurityIdentifier));

            var nonAdminSids = new[]
            {
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                new SecurityIdentifier(WellKnownSidType.WorldSid, null)
            };

            FileSystemRights nonAdminWriteRights =
                FileSystemRights.WriteData
                | FileSystemRights.AppendData
                | FileSystemRights.Write
                | FileSystemRights.Modify
                | FileSystemRights.FullControl
                | FileSystemRights.ChangePermissions
                | FileSystemRights.TakeOwnership;

            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.AccessControlType != AccessControlType.Allow)
                {
                    continue;
                }

                if (rule.IdentityReference is not SecurityIdentifier sid)
                {
                    continue;
                }

                bool isNonAdminSid = false;
                foreach (SecurityIdentifier target in nonAdminSids)
                {
                    if (target.Equals(sid))
                    {
                        isNonAdminSid = true;
                        break;
                    }
                }

                if (!isNonAdminSid)
                {
                    continue;
                }

                if ((rule.FileSystemRights & nonAdminWriteRights) != 0)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    public static bool IsRunningAsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string SafeGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
