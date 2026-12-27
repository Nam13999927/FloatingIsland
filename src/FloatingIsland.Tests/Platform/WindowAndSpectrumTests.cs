using System.Runtime.InteropServices;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;
using NAudio.Wave;

namespace FloatingIsland.Tests.Platform;

public sealed class WindowAndSpectrumTests
{
    [Fact]
    public void GetAllMonitors_ReturnsAtLeastOneMonitorWithValidBoundsAndDpi()
    {
        var monitors = MonitorInfoHelper.GetAllMonitors();

        Assert.NotEmpty(monitors);
        Assert.Contains(monitors, m => m.IsPrimary);
        foreach (var m in monitors)
        {
            Assert.True(m.Bounds.Width > 0);
            Assert.True(m.Bounds.Height > 0);
            Assert.True(m.DpiScale > 0);
        }
    }

    [Fact]
    public void ComputeBands_ProducesNormalizedValuesAndDecaysOnSilence()
    {
        var samples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float v = MathF.Sin(2f * MathF.PI * i / 32f) * 0.8f;
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }

        var prev = new float[5];
        var active = WasapiSpectrumService.ComputeBands(samples, channels: 2, bandCount: 5, prev);

        Assert.Equal(5, active.Length);
        Assert.Contains(active, b => b > 0.05f);
        Assert.All(active, b => Assert.InRange(b, 0f, 1f));

        var silence = new float[512 * 2];
        var decayed = WasapiSpectrumService.ComputeBands(silence, channels: 2, bandCount: 5, active);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(decayed[i] <= active[i]);
            Assert.InRange(decayed[i], 0f, 1f);
        }
    }

    [Fact]
    public void ComputeBands_SeparatesLowAndHighFrequencies()
    {
        var lowSamples = new float[512 * 2];
        var highSamples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float low = MathF.Sin(2f * MathF.PI * 0.004f * i) * 0.8f;
            float high = MathF.Sin(2f * MathF.PI * 0.18f * i) * 0.8f;
            lowSamples[i * 2] = lowSamples[i * 2 + 1] = low;
            highSamples[i * 2] = highSamples[i * 2 + 1] = high;
        }

        var lowBands = WasapiSpectrumService.ComputeBands(lowSamples, channels: 2, bandCount: 5, new float[5]);
        var highBands = WasapiSpectrumService.ComputeBands(highSamples, channels: 2, bandCount: 5, new float[5]);

        Assert.True(lowBands[0] > lowBands[4]);
        Assert.True(highBands[4] > highBands[0]);
    }

    [Fact]
    public void ComputeBands_FourBandFft_StaysLivelyAtLowVolumeWithAgc()
    {
        const int sampleRate = 48000;
        const int frames = 1024;
        var lowVolume = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            // Simulate quiet ~20% Windows volume melody + bass
            float v = (MathF.Sin(2f * MathF.PI * 110f * i / sampleRate) * 0.025f)
                    + (MathF.Sin(2f * MathF.PI * 1200f * i / sampleRate) * 0.015f);
            lowVolume[i * 2] = v;
            lowVolume[i * 2 + 1] = v;
        }

        var bands = WasapiSpectrumService.ComputeBands(lowVolume, channels: 2, bandCount: 4, new float[4], sampleRate, agcPeak: 0.05f);

        Assert.Equal(4, bands.Length);
        Assert.Contains(bands, b => b > 0.35f);
        Assert.All(bands, b => Assert.InRange(b, 0f, 1f));
        // Bass band (50-180Hz) and Melody band (650-2600Hz) should be energized
        Assert.True(bands[0] > 0.2f);
        Assert.True(bands[2] > 0.2f);

        var silence = new float[frames * 2];
        var decayed = WasapiSpectrumService.ComputeBands(silence, channels: 2, bandCount: 4, bands, sampleRate, agcPeak: 0.05f);
        for (int i = 0; i < 4; i++)
            Assert.True(decayed[i] <= bands[i]);
        Assert.True(decayed[0] < bands[0]);
        Assert.True(decayed[2] < bands[2]);
    }

    [Fact]
    public void IsSupportedAudioFormat_AcceptsWaveFormatExtensibleFloat32AndPcm16()
    {
        var extFloat = new WaveFormatExtensible(48000, 32, 2);
        Assert.True(WasapiSpectrumService.IsSupportedFloatFormat(extFloat));
        Assert.False(WasapiSpectrumService.IsSupportedPcm16Format(extFloat));

        var extPcm16 = new WaveFormatExtensible(48000, 16, 2);
        Assert.True(WasapiSpectrumService.IsSupportedPcm16Format(extPcm16));
        Assert.False(WasapiSpectrumService.IsSupportedFloatFormat(extPcm16));

        Assert.True(WasapiSpectrumService.IsSupportedFloatFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)));
        Assert.True(WasapiSpectrumService.IsSupportedPcm16Format(new WaveFormat(48000, 16, 2)));
    }

    private sealed class FakeLoopbackCaptureSession : ILoopbackCaptureSession
    {
        public string? DeviceId { get; }
        public WaveFormat WaveFormat { get; }
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;

        public FakeLoopbackCaptureSession(string deviceId, int sampleRate = 48000, int channels = 2)
        {
            DeviceId = deviceId;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public void StartRecording() => Started = true;

        public void StopRecording() => Stopped = true;

        public void EmitSineWave(float amplitude = 0.6f, int frames = 1024, float freqHz = 440f)
        {
            var floats = new float[frames * WaveFormat.Channels];
            for (int i = 0; i < frames; i++)
            {
                float sample = MathF.Sin(2f * MathF.PI * freqHz * i / WaveFormat.SampleRate) * amplitude;
                for (int c = 0; c < WaveFormat.Channels; c++)
                    floats[i * WaveFormat.Channels + c] = sample;
            }
            var bytes = MemoryMarshal.AsBytes(floats.AsSpan()).ToArray();
            DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, bytes.Length));
        }

        public void RaiseRecordingStopped() =>
            RecordingStopped?.Invoke(this, new StoppedEventArgs());

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task HandleOutputDeviceChanged_WhenRunning_SwitchesToNewDeviceAndContinuesEmittingSpectrum()
    {
        var sessionA = new FakeLoopbackCaptureSession("device-a");
        var sessionB = new FakeLoopbackCaptureSession("device-b");
        var sessionBCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        using var service = new WasapiSpectrumService(
            () =>
            {
                callCount++;
                if (callCount == 1)
                    return sessionA;
                sessionBCreated.TrySetResult();
                return sessionB;
            },
            reconnectDelayMs: 25,
            deviceSwitchDebounceMs: 15);

        float[]? latestBands = null;
        int updateCount = 0;
        service.SpectrumUpdated += bands =>
        {
            latestBands = bands;
            Interlocked.Increment(ref updateCount);
        };

        service.Start();
        Assert.True(service.IsRunning);
        Assert.True(sessionA.Started);
        Assert.Equal("device-a", service.AttachedDeviceId);

        service.HandleOutputDeviceChanged("device-b");
        await sessionBCreated.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Wait briefly for AttachAndStartLocked to finish after factory returns.
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while ((!service.IsRunning || service.AttachedDeviceId != "device-b") && DateTime.UtcNow < deadline)
            await Task.Delay(5);

        Assert.True(sessionA.Disposed);
        Assert.True(sessionB.Started);
        Assert.Equal("device-b", service.AttachedDeviceId);

        int updatesBeforeStale = Volatile.Read(ref updateCount);
        sessionA.EmitSineWave(0.8f);
        Assert.Equal(updatesBeforeStale, Volatile.Read(ref updateCount));

        sessionB.EmitSineWave(0.8f);
        Assert.True(Volatile.Read(ref updateCount) > updatesBeforeStale);
        Assert.NotNull(latestBands);
        Assert.Contains(latestBands!, b => b > 0.1f);
    }

    [Fact]
    public async Task HandleOutputDeviceChanged_SameDeviceId_DoesNotRestartCapture()
    {
        int callCount = 0;
        var sessionA = new FakeLoopbackCaptureSession("device-a");

        using var service = new WasapiSpectrumService(
            () =>
            {
                callCount++;
                return sessionA;
            },
            reconnectDelayMs: 25,
            deviceSwitchDebounceMs: 15);

        service.Start();
        service.HandleOutputDeviceChanged("device-a");
        await Task.Delay(80);

        Assert.Equal(1, callCount);
        Assert.False(sessionA.Disposed);
        Assert.True(service.IsRunning);
        Assert.Equal("device-a", service.AttachedDeviceId);
    }

    [Fact]
    public async Task HandleOutputDeviceChanged_WhenStopped_DoesNotStartCapture()
    {
        int callCount = 0;

        using var service = new WasapiSpectrumService(
            () =>
            {
                callCount++;
                return new FakeLoopbackCaptureSession("device-b");
            },
            reconnectDelayMs: 25,
            deviceSwitchDebounceMs: 15);

        service.HandleOutputDeviceChanged("device-b");
        await Task.Delay(80);

        Assert.Equal(0, callCount);
        Assert.False(service.IsRunning);

        service.Start();
        Assert.Equal(1, callCount);
        service.Stop();

        service.HandleOutputDeviceChanged("device-c");
        await Task.Delay(80);

        Assert.Equal(1, callCount);
        Assert.False(service.IsRunning);
    }

    [Fact]
    public async Task HandleOutputDeviceChanged_TransientFailure_RetriesAndRecovers()
    {
        var sessionA = new FakeLoopbackCaptureSession("device-a");
        var sessionB = new FakeLoopbackCaptureSession("device-b");
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var zeroBandsEmitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        using var service = new WasapiSpectrumService(
            () =>
            {
                callCount++;
                if (callCount == 1)
                    return sessionA;
                if (callCount == 2)
                    throw new COMException("Endpoint temporarily unavailable");
                recovered.TrySetResult();
                return sessionB;
            },
            reconnectDelayMs: 25,
            deviceSwitchDebounceMs: 15);

        service.SpectrumUpdated += bands =>
        {
            if (bands.All(b => b == 0f))
                zeroBandsEmitted.TrySetResult();
        };

        service.Start();
        service.HandleOutputDeviceChanged("device-b");

        await zeroBandsEmitted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while ((!service.IsRunning || service.AttachedDeviceId != "device-b") && DateTime.UtcNow < deadline)
            await Task.Delay(5);

        Assert.Equal(3, callCount);
        Assert.True(service.IsRunning);
        Assert.True(sessionB.Started);
        Assert.Equal("device-b", service.AttachedDeviceId);
    }

    [Fact]
    public async Task Stop_DuringPendingDeviceSwitch_CancelsRestartAndNeverAttaches()
    {
        int callCount = 0;
        var sessionA = new FakeLoopbackCaptureSession("device-a");

        using var service = new WasapiSpectrumService(
            () =>
            {
                callCount++;
                return callCount == 1 ? sessionA : new FakeLoopbackCaptureSession("device-b");
            },
            reconnectDelayMs: 25,
            deviceSwitchDebounceMs: 120);

        service.Start();
        service.HandleOutputDeviceChanged("device-b");
        service.Stop();

        await Task.Delay(220);

        Assert.Equal(1, callCount);
        Assert.False(service.IsRunning);
        Assert.True(sessionA.Disposed);
    }
}
