using FloatingIsland.Core.Config;

namespace FloatingIsland.Platform.Windowing;

public sealed class GlobalHotkeyService : IDisposable
{
    private readonly Func<IntPtr, int, uint, uint, bool> _registerFunc;
    private readonly Func<IntPtr, int, bool> _unregisterFunc;
    private IntPtr _hwnd;
    private readonly Dictionary<int, ParsedHotkey> _registeredSpecs = new();

    public event Action<int>? HotkeyPressed;

    public GlobalHotkeyService(
        Func<IntPtr, int, uint, uint, bool>? registerFunc = null,
        Func<IntPtr, int, bool>? unregisterFunc = null)
    {
        _registerFunc = registerFunc ?? NativeMethods.RegisterHotKey;
        _unregisterFunc = unregisterFunc ?? NativeMethods.UnregisterHotKey;
    }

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

        bool hadPrevious = _registeredSpecs.TryGetValue(id, out var previous);
        if (hadPrevious && previous == parsed)
            return true;

        Unregister(id);

        try
        {
            bool ok = _registerFunc(_hwnd, id, (uint)parsed.Modifiers, parsed.VirtualKey);
            if (!ok)
            {
                // Restore previous working hotkey so a conflict never strips the user's active binding
                if (hadPrevious && _registerFunc(_hwnd, id, (uint)previous.Modifiers, previous.VirtualKey))
                    _registeredSpecs[id] = previous;

                error = $"Phím tắt {parsed.NormalizedText} đang bị ứng dụng khác sử dụng.";
                return false;
            }

            _registeredSpecs[id] = parsed;
            return true;
        }
        catch
        {
            if (hadPrevious)
            {
                try
                {
                    if (_registerFunc(_hwnd, id, (uint)previous.Modifiers, previous.VirtualKey))
                        _registeredSpecs[id] = previous;
                }
                catch { }
            }

            error = $"Không thể đăng ký phím tắt {parsed.NormalizedText}.";
            return false;
        }
    }

    public string? GetRegisteredHotkeyText(int id) =>
        _registeredSpecs.TryGetValue(id, out var spec) ? spec.NormalizedText : null;

    public void Unregister(int id)
    {
        if (_hwnd == IntPtr.Zero || !_registeredSpecs.Remove(id))
            return;

        try
        {
            _unregisterFunc(_hwnd, id);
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
            _registeredSpecs.Clear();
            return;
        }

        foreach (var id in _registeredSpecs.Keys.ToList())
        {
            try
            {
                _unregisterFunc(_hwnd, id);
            }
            catch
            {
                // Ignore
            }
        }
        _registeredSpecs.Clear();
    }

    public bool ProcessWndProcMessage(int msg, IntPtr wParam)
    {
        if (msg != NativeMethods.WM_HOTKEY)
            return false;

        int id = wParam.ToInt32();
        if (!_registeredSpecs.ContainsKey(id))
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
