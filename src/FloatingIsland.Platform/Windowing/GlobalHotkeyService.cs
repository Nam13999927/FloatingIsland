using FloatingIsland.Core.Config;

namespace FloatingIsland.Platform.Windowing;

public sealed class GlobalHotkeyService : IDisposable
{
    private IntPtr _hwnd;
    private readonly HashSet<int> _registeredIds = new();

    public event Action<int>? HotkeyPressed;

    public void Attach(IntPtr hwnd)
    {
        if (_hwnd == hwnd)
            return;

        UnregisterAll();
        _hwnd = hwnd;
    }

    public bool TryRegister(int id, string? hotkeyText, out string? error)
    {
        error = null;
        if (!HotkeyParser.TryParse(hotkeyText, out var parsed))
        {
            error = "Phím tắt không hợp lệ (cần ít nhất 1 phím bổ trợ Ctrl/Alt/Shift/Win).";
            return false;
        }

        if (_hwnd == IntPtr.Zero)
        {
            error = "Chưa sẵn sàng đăng ký phím tắt hệ thống.";
            return false;
        }

        Unregister(id);

        try
        {
            bool ok = NativeMethods.RegisterHotKey(_hwnd, id, (uint)parsed.Modifiers, parsed.VirtualKey);
            if (!ok)
            {
                error = $"Phím tắt {parsed.NormalizedText} đang bị ứng dụng khác sử dụng.";
                return false;
            }

            _registeredIds.Add(id);
            return true;
        }
        catch
        {
            error = $"Không thể đăng ký phím tắt {parsed.NormalizedText}.";
            return false;
        }
    }

    public void Unregister(int id)
    {
        if (_hwnd == IntPtr.Zero || !_registeredIds.Remove(id))
            return;

        try
        {
            NativeMethods.UnregisterHotKey(_hwnd, id);
        }
        catch
        {
            // Ignore shutdown unregister failures
        }
    }

    public void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero)
        {
            _registeredIds.Clear();
            return;
        }

        foreach (var id in _registeredIds.ToList())
        {
            try
            {
                NativeMethods.UnregisterHotKey(_hwnd, id);
            }
            catch
            {
                // Ignore
            }
        }
        _registeredIds.Clear();
    }

    public bool ProcessWndProcMessage(int msg, IntPtr wParam)
    {
        if (msg != NativeMethods.WM_HOTKEY)
            return false;

        int id = wParam.ToInt32();
        if (!_registeredIds.Contains(id))
            return false;

        HotkeyPressed?.Invoke(id);
        return true;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwnd = IntPtr.Zero;
    }
}
