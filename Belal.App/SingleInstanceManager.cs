using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Belal.App;

/// <summary>
/// Ensures only one Belal instance runs per user session and signals the active instance to surface its window.
/// </summary>
public sealed class SingleInstanceManager : IDisposable
{
    private const string MutexName = @"Local\Belal_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\Belal_SingleInstance_ActivateEvent";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _waitRegistration;
    private bool _ownsMutex;

    public bool TryAcquire(bool waitBrieflyForHandoff)
    {
        int attempts = waitBrieflyForHandoff ? 40 : 1;
        for (int i = 0; i < attempts; i++)
        {
            Mutex? mutex = null;
            try
            {
                mutex = new Mutex(initiallyOwned: false, MutexName, out _);
                try
                {
                    if (mutex.WaitOne(0, exitContext: false))
                    {
                        _mutex = mutex;
                        _ownsMutex = true;
                        mutex = null;
                        return true;
                    }
                }
                catch (AbandonedMutexException)
                {
                    _mutex = mutex;
                    _ownsMutex = true;
                    mutex = null;
                    return true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance of the same user already owns the mutex.
                return false;
            }
            finally
            {
                mutex?.Dispose();
            }

            if (i + 1 < attempts)
            {
                Thread.Sleep(50);
            }
        }

        return false;
    }

    public void StartListening(Action onSecondInstanceActivated)
    {
        if (!_ownsMutex || _activateEvent is not null)
        {
            return;
        }

        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            SecurityIdentifier? currentUserSid = identity.User;
            if (currentUserSid is null)
            {
                throw new InvalidOperationException("Current user SID could not be resolved.");
            }

            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(
                currentUserSid,
                EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize,
                AccessControlType.Allow));

            _activateEvent = EventWaitHandleAcl.Create(
                initialState: false,
                mode: EventResetMode.AutoReset,
                name: ActivateEventName,
                createdNew: out _,
                eventSecurity: security);

            // Allow a non-elevated (Medium IL) launch of the same user to signal an elevated (High IL) instance.
            TrySetMediumIntegrityLabel(_activateEvent.SafeWaitHandle);
        }
        catch
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        }

        _waitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    onSecondInstanceActivated();
                }
            },
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
    }

    public static void SignalExistingInstance()
    {
        try
        {
            using EventWaitHandle existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
            existingEvent.Set();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _waitRegistration?.Unregister(null);
        _waitRegistration = null;

        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                }
            }

            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }

    internal static bool TrySetMediumIntegrityLabel(SafeHandle handle)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        const uint labelSecurityInformation = 0x00000010;
        const uint sddlRevision1 = 1;
        const int seKernelObject = 6;

        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;;NW;;;ME)", sddlRevision1, out IntPtr pSd, out _))
        {
            return false;
        }

        try
        {
            if (!GetSecurityDescriptorSacl(pSd, out bool saclPresent, out IntPtr pSacl, out _) || !saclPresent || pSacl == IntPtr.Zero)
            {
                return false;
            }

            return SetSecurityInfo(handle, seKernelObject, labelSecurityInformation, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, pSacl) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            LocalFree(pSd);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string stringSecurityDescriptor,
        uint stringSdRevision,
        out IntPtr securityDescriptor,
        out uint securityDescriptorSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSecurityDescriptorSacl(
        IntPtr pSecurityDescriptor,
        [MarshalAs(UnmanagedType.Bool)] out bool lpbSaclPresent,
        out IntPtr pSacl,
        [MarshalAs(UnmanagedType.Bool)] out bool lpbSaclDefaulted);

    [DllImport("advapi32.dll")]
    private static extern uint SetSecurityInfo(
        SafeHandle handle,
        int objectType,
        uint securityInfo,
        IntPtr psidOwner,
        IntPtr psidGroup,
        IntPtr pDacl,
        IntPtr pSacl);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
