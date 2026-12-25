using FloatingIsland.Core.Theme;
using Vortice.Direct3D11;

namespace FloatingIsland.Platform.LiquidGlass;

public static class BackdropCaptureFactory
{
    public const int WgcBorderlessMinBuild = 20348;

    public static bool IsWgcBorderlessSupported() =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, WgcBorderlessMinBuild);

    public static IBackdropCaptureSource? Create(
        ID3D11Device device,
        string? monitorDeviceName,
        RectPx monitorBoundsPx,
        out string? fallbackReason)
    {
        var dxgi = DxgiDuplicationBackdropSource.TryCreate(
            device,
            monitorDeviceName,
            monitorBoundsPx,
            out bool shouldFallbackToWgc,
            out string? dxgiReason);

        if (dxgi is not null)
        {
            fallbackReason = null;
            return dxgi;
        }

        if (shouldFallbackToWgc && IsWgcBorderlessSupported())
        {
            var wgc = WgcBackdropSource.TryCreate(device, monitorBoundsPx, out string? wgcReason);
            if (wgc is not null)
            {
                fallbackReason = null;
                return wgc;
            }
            fallbackReason = wgcReason ?? dxgiReason;
            return null;
        }

        fallbackReason = dxgiReason ?? "Không thể khởi tạo chụp nền GPU cho Liquid Glass.";
        return null;
    }
}
