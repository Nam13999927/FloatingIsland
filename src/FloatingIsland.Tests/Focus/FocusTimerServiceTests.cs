using FloatingIsland.Core.Focus;

namespace FloatingIsland.Tests.Focus;

public sealed class FocusTimerServiceTests
{
    [Fact]
    public void Start_ClampsDurationTo1To180Minutes()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);

        service.Start(TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromMinutes(1), service.Snapshot.TotalDuration);
        Assert.Equal("01:00", service.Snapshot.FormattedRemaining);

        service.Start(TimeSpan.FromMinutes(300));
        Assert.Equal(TimeSpan.FromMinutes(180), service.Snapshot.TotalDuration);
        Assert.Equal("3:00:00", service.Snapshot.FormattedRemaining);

        service.Start(TimeSpan.FromMinutes(25));
        Assert.Equal(TimeSpan.FromMinutes(25), service.Snapshot.TotalDuration);
        Assert.Equal("25:00", service.Snapshot.FormattedRemaining);
        Assert.True(service.Snapshot.IsActive);
    }

    [Fact]
    public void Tick_CountsDownAndFiresSessionCompletedOnce()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);
        int completedCount = 0;
        TimeSpan completedDuration = TimeSpan.Zero;
        service.SessionCompleted += d =>
        {
            completedCount++;
            completedDuration = d;
        };

        service.Start(TimeSpan.FromMinutes(25));
        now = now.AddMinutes(25).AddSeconds(2);
        service.Tick();
        service.Tick();

        Assert.Equal(FocusTimerStatus.Completed, service.Snapshot.Status);
        Assert.Equal(TimeSpan.Zero, service.Snapshot.Remaining);
        Assert.False(service.Snapshot.IsActive);
        Assert.Equal(1, completedCount);
        Assert.Equal(TimeSpan.FromMinutes(25), completedDuration);

        service.AcknowledgeCompleted();
        Assert.Equal(FocusTimerStatus.Idle, service.Snapshot.Status);
    }

    [Fact]
    public void PauseAndResume_FreezesRemainingExactly()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);

        service.Start(TimeSpan.FromMinutes(25));
        now = now.AddMinutes(5);
        service.Pause();
        Assert.Equal(FocusTimerStatus.Paused, service.Snapshot.Status);
        Assert.Equal("20:00", service.Snapshot.FormattedRemaining);
        Assert.True(service.Snapshot.IsActive);

        now = now.AddMinutes(10);
        service.Tick();
        Assert.Equal("20:00", service.Snapshot.FormattedRemaining);

        service.Resume();
        Assert.Equal(FocusTimerStatus.Running, service.Snapshot.Status);
        now = now.AddMinutes(2);
        service.Tick();
        Assert.Equal("18:00", service.Snapshot.FormattedRemaining);
    }

    [Fact]
    public void AddMinutes_ClampsAndFormatsOverOneHour()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);

        service.Start(TimeSpan.FromMinutes(58));
        service.AddMinutes(5);
        Assert.Equal("1:03:00", service.Snapshot.FormattedRemaining);

        service.Start(TimeSpan.FromMinutes(178));
        service.AddMinutes(10);
        Assert.Equal("3:00:00", service.Snapshot.FormattedRemaining);

        service.Start(TimeSpan.FromMinutes(2));
        service.AddMinutes(-10);
        Assert.Equal(FocusTimerStatus.Running, service.Snapshot.Status);
        Assert.Equal("01:00", service.Snapshot.FormattedRemaining);
    }

    [Fact]
    public void Reset_ReturnsIdleWithZeroRemaining()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);

        service.Start(TimeSpan.FromMinutes(15));
        service.Reset();

        Assert.Equal(FocusTimerStatus.Idle, service.Snapshot.Status);
        Assert.Equal(TimeSpan.Zero, service.Snapshot.Remaining);
        Assert.False(service.Snapshot.IsActive);
    }

    [Fact]
    public void AddMinutes_MidSession_IncreasesTotalDurationForCompletionReport()
    {
        var now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var service = new FocusTimerService(() => now);
        TimeSpan completedDuration = TimeSpan.Zero;
        service.SessionCompleted += d => completedDuration = d;

        service.Start(TimeSpan.FromMinutes(25));
        now = now.AddMinutes(10);
        service.AddMinutes(5);
        Assert.Equal(TimeSpan.FromMinutes(30), service.Snapshot.TotalDuration);
        Assert.Equal("20:00", service.Snapshot.FormattedRemaining);

        now = now.AddMinutes(20).AddSeconds(1);
        service.Tick();

        Assert.Equal(FocusTimerStatus.Completed, service.Snapshot.Status);
        Assert.Equal(TimeSpan.FromMinutes(30), completedDuration);
    }
}
