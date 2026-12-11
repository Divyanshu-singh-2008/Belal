using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Belal.Services;

/// <summary>
/// Attempts clean SCM teardown of WinDivert kernel driver services after GoodbyeDPI stops.
/// Always runs safely on background threads and ignores missing or busy driver services.
/// </summary>
internal static class WinDivertCleanup
{
    private static readonly string[] DriverServiceNames =
    [
        "WinDivert",
        "WinDivert1.4",
        "WinDivert14"
    ];

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceStopped = 0x00000001;
    private const uint ServiceStopPending = 0x00000003;

    public static void TryStopDriverServices(int waitTimeoutMs = 500)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            using SafeScHandle scm = OpenSCManagerW(null, null, ScManagerConnect);
            if (scm.IsInvalid)
            {
                return;
            }

            foreach (string serviceName in DriverServiceNames)
            {
                TryStopSingleService(scm, serviceName, waitTimeoutMs);
            }
        }
        catch
        {
        }
    }

    private static void TryStopSingleService(SafeScHandle scm, string serviceName, int waitTimeoutMs)
    {
        using SafeScHandle service = OpenServiceW(scm, serviceName, ServiceQueryStatus | ServiceStop);
        if (service.IsInvalid)
        {
            return;
        }

        if (!QueryServiceStatus(service, out ServiceStatus status) || status.CurrentState == ServiceStopped)
        {
            return;
        }

        if (status.CurrentState != ServiceStopPending)
        {
            if (!ControlService(service, ServiceControlStop, out status))
            {
                return;
            }
        }

        int waitedMs = 0;
        while (status.CurrentState == ServiceStopPending && waitedMs < waitTimeoutMs)
        {
            Thread.Sleep(40);
            waitedMs += 40;
            if (!QueryServiceStatus(service, out status))
            {
                break;
            }
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeScHandle OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeScHandle OpenServiceW(SafeScHandle hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(SafeScHandle hService, out ServiceStatus lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(SafeScHandle hService, uint dwControl, out ServiceStatus lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);

    private sealed class SafeScHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private SafeScHandle() : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }
}
