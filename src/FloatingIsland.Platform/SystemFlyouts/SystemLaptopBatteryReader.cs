using System.Runtime.InteropServices;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Platform.SystemFlyouts;

public static class SystemLaptopBatteryReader
{
    private const byte BatteryFlagCharging = 8;
    private const byte BatteryFlagNoSystemBattery = 128;
    private const byte BatteryPercentUnknown = 255;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    public static RawBatteryDeviceReading? Read()
    {
        if (!GetSystemPowerStatus(out var status))
            return null;

        if ((status.BatteryFlag & BatteryFlagNoSystemBattery) != 0 || status.BatteryLifePercent == BatteryPercentUnknown)
            return null;

        int pct = Math.Clamp((int)status.BatteryLifePercent, 0, 100);
        bool isCharging = (status.BatteryFlag & BatteryFlagCharging) != 0;
        bool isAcOnline = status.ACLineStatus == 1;
        bool isFull = isAcOnline && pct >= 100 && !isCharging;

        return new RawBatteryDeviceReading(
            Key: "system:laptop",
            Name: "Laptop",
            Kind: BatteryDeviceKind.Laptop,
            Via: "System",
            Percent: pct,
            IsLive: true,
            IsDimmed: false,
            IsCharging: isCharging,
            IsChargeKnown: true,
            IsFull: isFull,
            IsAsleep: false,
            IsConnected: true,
            Detail: isAcOnline && !isCharging ? "Đang cắm sạc" : string.Empty,
            LevelText: string.Empty,
            State: "current",
            Reason: "none",
            LastReadingAtUtc: DateTimeOffset.UtcNow,
            ReadingAgeSeconds: 0,
            Batteries: Array.Empty<BatteryComponentReading>());
    }
}
