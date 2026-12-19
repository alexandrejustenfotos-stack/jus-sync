using JusSync.Core;
using JusSync.Windows.Platform;
using NAudio.CoreAudioApi;

namespace JusSync.Windows.Audio;

internal sealed class CaptureStream : IDisposable
{
    private readonly ManualResetEvent stop = new(false);
    private readonly Thread thread;
    public int Rate => Volatile.Read(ref rate);
    private int rate;
    public long LastPacket => Volatile.Read(ref lastPacket);
    private long lastPacket;
    public string? Error => Volatile.Read(ref error);
    private string? error;
    public int Gaps => Volatile.Read(ref gaps);
    private int gaps;
    public long StartedAt { get; } = Environment.TickCount64;

    public CaptureStream(string? id, Action<float[], int, int, long> publish)
    {
        thread = new Thread(() => Start(id, publish)) { IsBackground = true, Name = "Jus Sync WASAPI capture" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void Start(string? id, Action<float[], int, int, long> publish)
    {
        try
        {
            using var priority = AudioTime.Prioritize();
            if (id == null) Silence(publish);
            else Loopback(id, publish);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref error, $"Captura indisponível ({ex.HResult:X8}).");
            AppFiles.Error("Captura WASAPI", ex);
        }
        finally { stop.Dispose(); }
    }

    private void Silence(Action<float[], int, int, long> publish)
    {
        const int sampleRate = 48000, block = 480;
        float[] audio = new float[block * 2];
        Volatile.Write(ref rate, sampleRate);
        long stamp = AudioTime.Qpc;
        while (!stop.WaitOne(4))
        {
            long now = AudioTime.Qpc;
            if (now - stamp > 1_000_000) stamp = now - 100_000;
            while (now - stamp >= 100_000)
            {
                stamp += 100_000;
                Array.Clear(audio);
                Volatile.Write(ref lastPacket, Environment.TickCount64);
                publish(audio, block, sampleRate, stamp);
            }
        }
    }

    private void Loopback(string id, Action<float[], int, int, long> publish)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDevice(id);
        using var capture = device.AudioClient;
        using var keepAlive = device.AudioClient;
        using var ready = new AutoResetEvent(false);

        var format = capture.MixFormat;
        var pcm = new Pcm(format);
        capture.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback
            | AudioClientStreamFlags.NoPersist, 600_000, 0, format, Guid.Empty);
        capture.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
        keepAlive.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.NoPersist,
            600_000, 0, format, Guid.Empty);

        var consumer = capture.AudioCaptureClient;
        var silent = keepAlive.AudioRenderClient;
        int keeperFrames = keepAlive.BufferSize;
        int sampleRate = format.SampleRate;
        var audio = new float[Math.Max(capture.BufferSize * 2, sampleRate / 5) * 2];
        WaitHandle[] wait = [stop, ready];
        silent.GetBuffer(keeperFrames);
        silent.ReleaseBuffer(keeperFrames, AudioClientBufferFlags.Silent);
        capture.Start();
        try
        {
            keepAlive.Start();
            Volatile.Write(ref rate, sampleRate);
            try
            {
                long previousStamp = AudioTime.Qpc;
                long synthesizedThrough = 0;
                long lastRealOnWall = previousStamp;
                int silenceFrames = sampleRate / 100;
                var silence = new float[silenceFrames * 2];
                long silenceDuration = silenceFrames * 10_000_000L / sampleRate;
                long silenceThreshold = Math.Max(420_000, capture.DefaultDevicePeriod * 4);
                while (WaitHandle.WaitAny(wait, 6) != 0)
                {
                    int fill = keeperFrames - keepAlive.CurrentPadding;
                    if (fill > 0)
                    {
                        silent.GetBuffer(fill);
                        silent.ReleaseBuffer(fill, AudioClientBufferFlags.Silent);
                    }

                    while (consumer.GetNextPacketSize() > 0 && !stop.WaitOne(0))
                    {
                        IntPtr pointer = consumer.GetBuffer(out int frames, out var flags, out _, out long qpc);
                        int acquiredFrames = frames;
                        try
                        {
                            if (frames == 0) continue;
                            if (audio.Length < frames * 2) audio = new float[frames * 2];
                            var target = audio.AsSpan(0, frames * 2);
                            if ((flags & AudioClientBufferFlags.Silent) != 0) target.Clear();
                            else pcm.Decode(pointer, frames, target);
                            long now = AudioTime.Qpc;
                            lastRealOnWall = now;
                            long packetDuration = frames * 10_000_000L / sampleRate;
                            long stamp = qpc + packetDuration;
                            if ((flags & AudioClientBufferFlags.TimestampError) != 0 || Math.Abs(stamp - now) > 1_500_000)
                                stamp = Math.Min(now, previousStamp + packetDuration);
                            long overlap = synthesizedThrough - (stamp - packetDuration);
                            if (overlap > 0)
                            {
                                int skip = (int)Math.Min(frames, Math.Ceiling(overlap * sampleRate / 10_000_000.0));
                                if (skip >= frames) continue;
                                target[(skip * 2)..].CopyTo(target);
                                frames -= skip;
                                packetDuration = frames * 10_000_000L / sampleRate;
                            }
                            if (stamp <= previousStamp) stamp = previousStamp + packetDuration;
                            if (previousStamp != 0 && ((flags & AudioClientBufferFlags.DataDiscontinuity) != 0 ||
                                stamp - previousStamp - packetDuration > 200_000))
                                Interlocked.Increment(ref gaps);
                            previousStamp = stamp;
                            Volatile.Write(ref lastPacket, Environment.TickCount64);
                            publish(audio, frames, sampleRate, stamp);
                        }
                        finally { consumer.ReleaseBuffer(acquiredFrames); }
                    }

                    // Some drivers suppress loopback packets while the system is silent.
                    // Keep time moving so silence and protected playback cannot flip the default route.
                    long qpcNow = AudioTime.Qpc;
                    if (qpcNow - lastRealOnWall > silenceThreshold)
                    {
                        const long targetPacketAge = 140_000;
                        if (qpcNow - previousStamp > 3_000_000)
                        {
                            previousStamp = qpcNow - targetPacketAge - silenceDuration;
                            Interlocked.Increment(ref gaps);
                        }
                        while (qpcNow - previousStamp >= targetPacketAge + silenceDuration)
                        {
                            previousStamp += silenceDuration;
                            synthesizedThrough = previousStamp;
                            Array.Clear(silence);
                            Volatile.Write(ref lastPacket, Environment.TickCount64);
                            publish(silence, silenceFrames, sampleRate, previousStamp);
                        }
                    }
                }
            }
            finally { keepAlive.Stop(); }
        }
        finally { capture.Stop(); }
    }

    public void Dispose()
    {
        try { stop.Set(); } catch (ObjectDisposedException) { }
        _ = thread.Join(600);
    }
}

internal sealed record RenderParams(double Delay, float Gain, int SafetyMs);
internal sealed record RenderTelemetry(bool Playing, float Level, int Underruns, double Ppm, int Rate, string? Error = null);

internal sealed class RenderStream : IDisposable
{
    private readonly ManualResetEvent stop = new(false);
    private readonly Thread thread;
    private RenderParams parameters;
    private RenderTelemetry telemetry = new(false, 0, 0, 0, 0);
    private long lastProgress = Environment.TickCount64;
    public long LastProgress => Volatile.Read(ref lastProgress);
    public bool IsAlive => thread.IsAlive;
    public RenderTelemetry Telemetry => Volatile.Read(ref telemetry);
    public void Configure(RenderParams value) => Volatile.Write(ref parameters, value);

    public RenderStream(string id, FrameRing ring, int sourceRate, RenderParams initial)
    {
        parameters = initial;
        thread = new Thread(() => Play(id, ring, sourceRate)) { IsBackground = true, Name = "Jus Sync WASAPI render" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void Play(string id, FrameRing ring, int sourceRate)
    {
        try
        {
            using var priority = AudioTime.Prioritize();
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(id);
            using var client = device.AudioClient;
            using var ready = new AutoResetEvent(false);
            var mixFormat = client.MixFormat;
            var pcm = new Pcm(mixFormat);
            var dsp = new AdaptiveRenderer(sourceRate, mixFormat.SampleRate);
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.NoPersist,
                600_000, 0, mixFormat, Guid.Empty);
            client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());

            var clock = client.AudioClockClient;
            ulong frequency = clock.Frequency;
            var estimate = new DeviceClock();
            var output = client.AudioRenderClient;
            int capacity = client.BufferSize;
            int rate = mixFormat.SampleRate;
            int targetPadding = Math.Min(capacity, Math.Max(rate * 24 / 1000,
                (int)Math.Ceiling(client.DefaultDevicePeriod * rate * 2.1 / 10_000_000.0)));
            var audio = new float[capacity * 2];
            WaitHandle[] wait = [stop, ready];
            float meter = 0;
            int gaps = 0;
            long nextTelemetry = 0;
            long nextClock = 0;

            output.GetBuffer(targetPadding);
            output.ReleaseBuffer(targetPadding, AudioClientBufferFlags.Silent);
            client.Start();
            try
            {
                while (WaitHandle.WaitAny(wait, 18) != 0)
                {
                    int padding = client.CurrentPadding;
                    int frames = Math.Min(capacity - padding, targetPadding - padding);
                    long now = AudioTime.Qpc;
                    if (now >= nextClock)
                    {
                        nextClock = now + 1_000_000;
                        if (clock.GetPosition(out ulong position, out ulong stamp))
                            estimate.Observe(position, stamp, frequency);
                    }
                    if (frames <= 0) continue;
                    if (padding == 0 && nextTelemetry != 0) gaps++;
                    RenderParams config = Volatile.Read(ref parameters);
                    int minSafety = (int)Math.Ceiling(targetPadding * 1000.0 / rate) + 26;
                    var block = audio.AsSpan(0, frames * 2);
                    float peak = dsp.Render(ring, block, now, padding, Math.Max(config.SafetyMs, minSafety),
                        config.Delay, config.Gain, estimate.Ppm);
                    IntPtr pointer = output.GetBuffer(frames);
                    try { pcm.Encode(block, frames, pointer); }
                    finally { output.ReleaseBuffer(frames, AudioClientBufferFlags.None); }
                    meter = Math.Max(peak, meter * .92f);
                    if (now >= nextTelemetry)
                    {
                        Volatile.Write(ref telemetry, new(true, meter, dsp.Underruns + gaps, estimate.Ppm, rate));
                        Volatile.Write(ref lastProgress, Environment.TickCount64);
                        nextTelemetry = now + 800_000;
                    }
                }
            }
            finally { client.Stop(); }
        }
        catch (Exception ex)
        {
            Volatile.Write(ref telemetry, new(false, 0, Telemetry.Underruns, 0, 0,
                $"WASAPI 0x{ex.HResult:X8} · {ex.GetType().Name}: {ex.Message}"));
        }
        finally { stop.Dispose(); }
    }

    public void Dispose()
    {
        try { stop.Set(); } catch (ObjectDisposedException) { }
        _ = thread.Join(450);
    }
}
