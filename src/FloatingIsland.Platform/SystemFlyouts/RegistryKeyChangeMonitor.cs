using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class RegistryKeyChangeMonitor : IDisposable
{
    private const int KeyNotify = 0x0010;
    private const uint RegNotifyChangeName = 0x00000001;
    private const uint RegNotifyChangeLastSet = 0x00000004;
    private const int ErrorSuccess = 0;

    private static readonly IntPtr HkeyCurrentUser = unchecked((IntPtr)(int)0x80000001);
    private static readonly IntPtr HkeyLocalMachine = unchecked((IntPtr)(int)0x80000002);

    private readonly Action _onChanged;
    private readonly object _gate = new();
    private IntPtr _keyHandle;
    private AutoResetEvent? _waitEvent;
    private RegisteredWaitHandle? _registeredWait;
    private bool _disposed;

    public bool IsWatching { get; private set; }

    public RegistryKeyChangeMonitor(RegistryHive hive, string subKeyPath, Action onChanged)
    {
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));

        IntPtr root = hive switch
        {
            RegistryHive.CurrentUser => HkeyCurrentUser,
            RegistryHive.LocalMachine => HkeyLocalMachine,
            _ => IntPtr.Zero
        };

        if (root == IntPtr.Zero || string.IsNullOrWhiteSpace(subKeyPath))
            return;

        if (RegOpenKeyExW(root, subKeyPath, 0, KeyNotify, out _keyHandle) != ErrorSuccess || _keyHandle == IntPtr.Zero)
        {
            _keyHandle = IntPtr.Zero;
            return;
        }

        _waitEvent = new AutoResetEvent(false);
        if (!ArmNotificationLocked())
        {
            DisposeHandlesLocked();
            return;
        }

        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _waitEvent,
            OnWaitSignaled,
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
        IsWatching = true;
    }

    private bool ArmNotificationLocked()
    {
        if (_disposed || _keyHandle == IntPtr.Zero || _waitEvent is null)
            return false;

        SafeWaitHandle safeHandle = _waitEvent.SafeWaitHandle;
        int rc = RegNotifyChangeKeyValue(
            _keyHandle,
            bWatchSubtree: true,
            dwNotifyFilter: RegNotifyChangeName | RegNotifyChangeLastSet,
            hEvent: safeHandle.DangerousGetHandle(),
            fAsynchronous: true);
        return rc == ErrorSuccess;
    }

    private void OnWaitSignaled(object? state, bool timedOut)
    {
        bool invoke = false;
        RegisteredWaitHandle? regWait = null;
        IntPtr keyHandle = IntPtr.Zero;
        AutoResetEvent? ev = null;
        lock (_gate)
        {
            if (_disposed || _keyHandle == IntPtr.Zero)
                return;

            if (!ArmNotificationLocked())
            {
                IsWatching = false;
                regWait = _registeredWait;
                keyHandle = _keyHandle;
                ev = _waitEvent;
                _registeredWait = null;
                _keyHandle = IntPtr.Zero;
                _waitEvent = null;
            }
            else
            {
                invoke = true;
            }
        }

        if (regWait is not null || keyHandle != IntPtr.Zero || ev is not null)
        {
            DisposeHandlesOutsideLock(regWait, keyHandle, ev);
            return;
        }

        if (invoke)
        {
            try { _onChanged(); } catch { }
        }
    }

    public void Dispose()
    {
        RegisteredWaitHandle? regWait;
        IntPtr keyHandle;
        AutoResetEvent? ev;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            IsWatching = false;
            regWait = _registeredWait;
            keyHandle = _keyHandle;
            ev = _waitEvent;
            _registeredWait = null;
            _keyHandle = IntPtr.Zero;
            _waitEvent = null;
        }

        // Wait outside _gate so any in-flight OnWaitSignaled acquiring _gate cannot deadlock
        DisposeHandlesOutsideLock(regWait, keyHandle, ev);
    }

    private void DisposeHandlesLocked()
    {
        var regWait = _registeredWait;
        var keyHandle = _keyHandle;
        var ev = _waitEvent;
        _registeredWait = null;
        _keyHandle = IntPtr.Zero;
        _waitEvent = null;
        if (regWait is not null)
        {
            try { regWait.Unregister(null); } catch { }
        }
        if (keyHandle != IntPtr.Zero)
        {
            try { RegCloseKey(keyHandle); } catch { }
        }
        if (ev is not null)
        {
            try { ev.Dispose(); } catch { }
        }
    }

    private static void DisposeHandlesOutsideLock(RegisteredWaitHandle? regWait, IntPtr keyHandle, AutoResetEvent? ev)
    {
        if (regWait is not null)
        {
            using var done = new ManualResetEvent(false);
            try
            {
                if (regWait.Unregister(done))
                    done.WaitOne(TimeSpan.FromSeconds(2));
            }
            catch { }
        }

        if (keyHandle != IntPtr.Zero)
        {
            try { RegCloseKey(keyHandle); } catch { }
        }

        if (ev is not null)
        {
            try { ev.Dispose(); } catch { }
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, uint ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(IntPtr hKey, bool bWatchSubtree, uint dwNotifyFilter, IntPtr hEvent, bool fAsynchronous);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);
}
