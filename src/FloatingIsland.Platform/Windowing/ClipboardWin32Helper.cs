using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FloatingIsland.Platform.Windowing;

public static class ClipboardWin32Helper
{
    public const int WmClipboardUpdate = NativeMethods.WM_CLIPBOARDUPDATE;

    private const string ExcludeMonitorFormatName = "ExcludeClipboardContentFromMonitorProcessing";
    private const string CanIncludeHistoryFormatName = "CanIncludeInClipboardHistory";
    private const string ViewerIgnoreFormatName = "Clipboard Viewer Ignore";

    private static readonly Lazy<uint> ExcludeMonitorFormat = new(() => NativeMethods.RegisterClipboardFormatW(ExcludeMonitorFormatName));
    private static readonly Lazy<uint> CanIncludeHistoryFormat = new(() => NativeMethods.RegisterClipboardFormatW(CanIncludeHistoryFormatName));
    private static readonly Lazy<uint> ViewerIgnoreFormat = new(() => NativeMethods.RegisterClipboardFormatW(ViewerIgnoreFormatName));

    public static bool ShouldExcludeClipboardContent(
        bool hasExcludeMonitorFormat,
        bool hasViewerIgnoreFormat,
        bool hasCanIncludeHistoryFormat,
        uint? canIncludeHistoryValue)
    {
        if (hasExcludeMonitorFormat || hasViewerIgnoreFormat)
            return true;

        if (hasCanIncludeHistoryFormat && canIncludeHistoryValue == 0)
            return true;

        return false;
    }

    public static bool IsCurrentClipboardExcluded()
    {
        try
        {
            uint excludeFmt = ExcludeMonitorFormat.Value;
            uint viewerIgnoreFmt = ViewerIgnoreFormat.Value;
            uint canIncludeFmt = CanIncludeHistoryFormat.Value;

            bool hasExclude = excludeFmt != 0 && NativeMethods.IsClipboardFormatAvailable(excludeFmt);
            bool hasViewerIgnore = viewerIgnoreFmt != 0 && NativeMethods.IsClipboardFormatAvailable(viewerIgnoreFmt);
            if (hasExclude || hasViewerIgnore)
                return ShouldExcludeClipboardContent(hasExclude, hasViewerIgnore, false, null);

            bool hasCanInclude = canIncludeFmt != 0 && NativeMethods.IsClipboardFormatAvailable(canIncludeFmt);
            if (!hasCanInclude)
                return false;

            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
                return false;

            try
            {
                IntPtr hData = NativeMethods.GetClipboardData(canIncludeFmt);
                if (hData == IntPtr.Zero)
                    return false;

                nuint size = NativeMethods.GlobalSize(hData);
                if (size < sizeof(uint))
                    return false;

                IntPtr ptr = NativeMethods.GlobalLock(hData);
                if (ptr == IntPtr.Zero)
                    return false;

                try
                {
                    uint allowValue = unchecked((uint)Marshal.ReadInt32(ptr));
                    return ShouldExcludeClipboardContent(false, false, true, allowValue);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(hData);
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool AddListener(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;
        return NativeMethods.AddClipboardFormatListener(hwnd);
    }

    public static bool RemoveListener(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;
        return NativeMethods.RemoveClipboardFormatListener(hwnd);
    }

    public static string GetForegroundProcessName()
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return string.Empty;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
                return string.Empty;

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
