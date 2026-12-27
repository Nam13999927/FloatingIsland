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

        return Parse(status.ACLineStatus, status.BatteryFlag, status.BatteryLifePercent, DateTimeOffset.UtcNow);
    }

    internal static RawBatteryDeviceReading? Parse(byte acLineStatus, byte batteryFlag, byte batteryLifePercent, DateTimeOffset nowUtc)
    {
        if ((batteryFlag & BatteryFlagNoSystemBattery) != 0 || batteryLifePercent == BatteryPercentUnknown)
            return null;

        int pct = Math.Clamp((int)batteryLifePercent, 0, 100);
        bool isActivelyCharging = (batteryFlag & BatteryFlagCharging) != 0;
        bool isAcOnline = acLineStatus == 1;
        bool isChargingOrPlugged = isActivelyCharging || isAcOnline;
        bool isFull = isAcOnline && pct >= 100 && !isActivelyCharging;
        string detail = isAcOnline && !isActivelyCharging && !isFull ? "Đang cắm nguồn" : string.Empty;

        return new RawBatteryDeviceReading(
            Key: "system:laptop",
            Name: "Laptop",
            Kind: BatteryDeviceKind.Laptop,
            Via: "System",
            Percent: pct,
            IsLive: true,
            IsDimmed: false,
            IsCharging: isChargingOrPlugged,
            IsChargeKnown: true,
            IsFull: isFull,
            IsAsleep: false,
            IsConnected: true,
            Detail: detail,
            LevelText: string.Empty,
            State: "current",
            Reason: "none",
            LastReadingAtUtc: nowUtc,
            ReadingAgeSeconds: 0,
            Batteries: Array.Empty<BatteryComponentReading>());
    }
}
