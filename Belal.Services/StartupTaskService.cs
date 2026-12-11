using System.Diagnostics;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace Belal.Services;

public sealed record StartupTaskResult(bool Success, string? ErrorMessage, string? WarningMessage = null);

/// <summary>
/// Manages the Windows Task Scheduler logon task so Belal can start elevated at user logon.
/// </summary>
public static class StartupTaskService
{
    public const string TaskName = "Belal";

    private static string PrivateTempDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Belal", "tmp");

    public static bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            (int exitCode, string xmlOutput) = RunSchtasks($"/Query /TN \"{TaskName}\" /XML");
            if (exitCode != 0 || string.IsNullOrWhiteSpace(xmlOutput))
            {
                return false;
            }

            string? currentExe = EngineEnvironment.ResolveCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(currentExe))
            {
                return false;
            }

            return IsValidTaskXml(xmlOutput, currentExe);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsValidTaskXml(string xmlText, string expectedExePath)
    {
        try
        {
            var doc = XDocument.Parse(xmlText);
            string? commandValue = doc
                .Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "Command", StringComparison.Ordinal))
                ?.Value;
            string? runLevelValue = doc
                .Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "RunLevel", StringComparison.Ordinal))
                ?.Value;

            if (string.IsNullOrWhiteSpace(commandValue) || string.IsNullOrWhiteSpace(runLevelValue))
            {
                return false;
            }

            string normalizedCommand = NormalizeComparablePath(commandValue);
            string normalizedExpected = NormalizeComparablePath(expectedExePath);

            return string.Equals(normalizedCommand, normalizedExpected, StringComparison.OrdinalIgnoreCase)
                && string.Equals(runLevelValue.Trim(), "HighestAvailable", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static StartupTaskResult SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new StartupTaskResult(false, "Startup tasks are only supported on Windows.");
        }

        if (!EngineEnvironment.IsRunningAsAdministrator())
        {
            return new StartupTaskResult(false, "Run Belal as administrator to change this.");
        }

        if (!enabled)
        {
            if (!TaskExists())
            {
                return new StartupTaskResult(true, null);
            }

            (int deleteExit, string deleteOut) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            if (deleteExit == 0 || !TaskExists())
            {
                return new StartupTaskResult(true, null);
            }

            return new StartupTaskResult(
                false,
                string.IsNullOrWhiteSpace(deleteOut) ? "Failed to remove startup task." : deleteOut.Trim());
        }

        string? exePath = EngineEnvironment.ResolveCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return new StartupTaskResult(false, "Could not locate the application executable.");
        }

        string? warningMessage = null;
        if (EngineEnvironment.IsInstallationWritableByNonAdmins())
        {
#if DEBUG
            warningMessage = "Warning: Belal's folder is user-writable; move Belal to Program Files for release.";
#else
            return new StartupTaskResult(false, "Install Belal in Program Files before enabling Start with Windows");
#endif
        }

        string userId;
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            userId = identity.Name;
        }
        catch
        {
            userId = $"{Environment.UserDomainName}\\{Environment.UserName}";
        }

        string workingDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        string xml = BuildTaskXml(userId, exePath, workingDir);

        string? tempXmlPath = null;
        try
        {
            string secureFolder = EnsurePrivateAdminTempDirectory();
            tempXmlPath = Path.Combine(secureFolder, $"{Guid.NewGuid():N}.xml");

            using (var fs = new FileStream(tempXmlPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, Encoding.Unicode))
            {
                writer.Write(xml);
            }

            (int createExit, string createOut) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            if (createExit == 0)
            {
                return new StartupTaskResult(true, null, warningMessage);
            }

            return new StartupTaskResult(
                false,
                string.IsNullOrWhiteSpace(createOut) ? "Failed to create startup task." : createOut.Trim());
        }
        catch (Exception ex)
        {
            return new StartupTaskResult(false, ex.Message);
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempXmlPath))
            {
                try
                {
                    if (File.Exists(tempXmlPath))
                    {
                        File.Delete(tempXmlPath);
                    }
                }
                catch
                {
                }
            }
        }
    }

    private static bool TaskExists()
    {
        try
        {
            (int exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
            return exitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string EnsurePrivateAdminTempDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows is required.");
        }

        string dir = PrivateTempDirectory;
        var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            adminSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            systemSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        string? parentDir = Path.GetDirectoryName(dir);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var dirInfo = new DirectoryInfo(dir);
        if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new UnauthorizedAccessException("Private temp directory cannot be a reparse point.");
        }

        dirInfo.SetAccessControl(security);
        return dir;
    }

    private static string NormalizeComparablePath(string path)
    {
        string trimmed = path.Trim().Trim('"').Trim();
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch
        {
            return trimmed;
        }
    }

    private static string BuildTaskXml(string userId, string exePath, string workingDir)
    {
        string escapedUser = SecurityElement.Escape(userId) ?? string.Empty;
        string escapedExe = SecurityElement.Escape(exePath) ?? string.Empty;
        string escapedDir = SecurityElement.Escape(workingDir) ?? string.Empty;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Start Belal automatically at user logon.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <Arguments>--startup</Arguments>
                  <WorkingDirectory>{escapedDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        string schtasksPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var startInfo = new ProcessStartInfo
        {
            FileName = schtasksPath,
            Arguments = arguments,
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return (-1, "Unable to launch schtasks.exe.");
        }

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(10000);

        string combined = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return (process.ExitCode, combined);
    }
}
