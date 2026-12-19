using JusSync.Core;
using NAudio.Wave;

namespace JusSync.Windows.Audio;

internal sealed record VideoMarker(int Kind, int Number, long Qpc);

internal sealed class TestSignal
{
    private static readonly Lazy<float[][]> Speech = new(LoadSpeech);
    private float[][] voices = [];
    private ToneMode previous;
    private long phase;
    private int lastStage = -1;
    private float duck = 1;
    private VideoMarker? marker;

    public VideoMarker? Marker => Volatile.Read(ref marker);
    public static void WarmUp() => _ = Speech.Value;

    public void Mix(Span<float> audio, int rate, ToneMode mode, long endQpc)
    {
        if (mode != previous)
        {
            previous = mode;
            phase = 0;
            lastStage = -1;
            Volatile.Write(ref marker, null);
            if (mode == ToneMode.Video) voices = Speech.Value;
        }

        if (mode == ToneMode.Off && duck >= 1) return;
        int frames = audio.Length / 2;
        int segment = mode == ToneMode.Click ? rate * 3 / 4 : rate * 5 / 4;
        for (int i = 0; i < frames; i++)
        {
            duck += Math.Clamp((mode == ToneMode.Off ? 1 : .17f) - duck, -70f / rate, 70f / rate);
            double t = (phase % segment) / (double)rate;
            int stage = (int)((phase / segment) % 6);
            float tone = 0;
            if (mode == ToneMode.Click)
            {
                if (t < .018) tone = (float)(.50 * Math.Sin(t * Math.Tau * 1750) * Math.Exp(-270 * t)
                    * Math.Min(1, t * 12_000));
            }
            else if (mode == ToneMode.Video)
            {
                if (stage != lastStage)
                {
                    Volatile.Write(ref marker, new VideoMarker(stage, stage is >= 2 and <= 4 ? 5 - stage : 0,
                        endQpc - (long)((frames - i) * (10_000_000.0 / rate))));
                    lastStage = stage;
                }
                tone = stage switch
                {
                    0 when t < .11 => (float)(.47 * Noise(phase) * Math.Exp(-155 * t) * Math.Min(1, t * 8000)),
                    1 when t < .25 => (float)(.46 * Math.Sin((77 * t + .11 * (1 - Math.Exp(-38 * t))) * Math.Tau)
                        * Math.Exp(-20 * t) * Math.Min(1, t * 3000)),
                    >= 2 and <= 4 => Speak(voices[stage - 2], t),
                    5 when t < .045 => (float)(.36 * Math.Sin(t * Math.Tau * 1050) * Math.Sin(Math.PI * t / .045)),
                    _ => 0
                };
            }
            audio[i * 2] = audio[i * 2] * duck + tone;
            audio[i * 2 + 1] = audio[i * 2 + 1] * duck + tone;
            phase++;
        }
    }

    private static double Noise(long index)
    {
        uint value = unchecked((uint)index * 747796405u + 2891336453u);
        value = ((value >> ((int)(value >> 28) + 4)) ^ value) * 277803737u;
        return ((value >> 22) ^ value) / 2147483648.0 - 1;
    }

    private static float Speak(float[] samples, double seconds)
    {
        double position = seconds * 22050;
        int i = (int)position;
        if (i + 1 >= samples.Length) return 0;
        float blend = (float)(position - i);
        return (samples[i] + (samples[i + 1] - samples[i]) * blend) * .52f;
    }

    private static float[][] LoadSpeech()
    {
        return new[] { 3, 2, 1 }.Select(number =>
        {
            using var stream = typeof(TestSignal).Assembly.GetManifestResourceStream($"JusSync.Windows.Assets.count-{number}.wav");
            if (stream == null) return Array.Empty<float>();
            using var wave = new WaveFileReader(stream);
            var provider = wave.ToSampleProvider();
            var samples = new float[22050];
            int count = provider.Read(samples, 0, samples.Length);
            return samples[..count];
        }).ToArray();
    }
}
