namespace FloatingIsland.Core.Config;

public enum NotchDisplayMode
{
    AutoSlim,
    AlwaysFullPill
}

public sealed class AppSettings
{
    public NotchDisplayMode DisplayMode { get; set; } = NotchDisplayMode.AutoSlim;
    public bool HideOnExclusiveFullscreen { get; set; } = true;
    public bool Use24HourClock { get; set; } = true;
    public bool ShowClockSeconds { get; set; } = false;
    public double AnimationSpeed { get; set; } = 1.0;
    public string Language { get; set; } = "vi";
    public string? SelectedMonitorDeviceName { get; set; }

    public string DeviceAlias { get; set; } = Environment.MachineName;
    public int LocalSendPort { get; set; } = 53317;
    public bool LocalSendEnabled { get; set; } = true;
    public string LocalSendDownloadDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "FloatingIsland");

    public bool AutoAcceptTrustedFingerprints { get; set; } = false;
    public List<string> TrustedFingerprints { get; set; } = new();
}
