namespace JusSync.Core;

/// <summary>Fits source position to WASAPI queue time. Two read heads crossfade on a delay change.</summary>
public sealed class AdaptiveRenderer
{
    private const int Taps = 32;
    private const int Phases = 256;
    private readonly int inputRate;
    private readonly double nominalRatio;
    private readonly double outputRate;
    private readonly float[][] table;
    private double cursor;
    private double previousCursor;
    private double filteredError;
    private double appliedPpm;
    private int fadeLeft;
    private readonly int fadeDuration;
    private double delay = -1;
    private float gain;
    private float lastLeft;
    private float lastRight;
    private bool flowLost;
    public int Underruns { get; private set; }
    public double AppliedPpm => appliedPpm;
    public double ReadPosition => cursor;

    public AdaptiveRenderer(int inputRate, int outputRate)
    {
        this.inputRate = inputRate;
        this.outputRate = outputRate;
        nominalRatio = (double)inputRate / outputRate;
        fadeDuration = Math.Max(1, outputRate * 35 / 1000);
        table = BuildKernel(Math.Min(1.0, 1.0 / nominalRatio) * 0.96);
    }

    public float Render(FrameRing ring, Span<float> output, long nowQpc, int padding, int safetyMs,
        double delayMs, float requestedGain, double hardwarePpm)
    {
        RingPosition head = ring.Snapshot();
        if (head.End == 0)
        {
            output.Clear();
            return 0;
        }

        // WASAPI clock and packet QPC positions both use 100 ns units.
        double projectedEnd = head.End + Math.Clamp((nowQpc - head.EndQpc) / 10_000_000.0, -.075, .080) * inputRate;
        double hardwareRatio = nominalRatio / (1 + Math.Clamp(hardwarePpm, -2500, 2500) * 1e-6);
        double target = projectedEnd + padding * hardwareRatio - (safetyMs + delayMs) * (inputRate / 1000.0);
        if (delay < 0)
        {
            cursor = target;
            delay = delayMs;
        }
        else if (delay != delayMs)
        {
            if (fadeLeft == 0)
            {
                double shift = (delay - delayMs) * (inputRate / 1000.0);
                BeginFade(cursor + shift);
                delay = delayMs;
            }
            else
            {
                // Finish the short crossfade first. The next block will apply the latest slider value.
                target += (delayMs - delay) * (inputRate / 1000.0);
            }
        }

        double error = target - cursor;
        if (Math.Abs(error) > inputRate * .15 && fadeLeft == 0)
        {
            BeginFade(target);
            error = 0;
        }

        double duration = output.Length / (2 * outputRate);
        double smoothing = 1 - Math.Exp(-duration / .33);
        filteredError += (error - filteredError) * smoothing;
        appliedPpm = Math.Clamp(filteredError / inputRate * 300_000, -4200, 4200);
        double step = hardwareRatio * (1 + appliedPpm * 1e-6);

        float peak = 0;
        float maximumGainChange = (float)(140.0 / outputRate);
        for (int frame = 0; frame < output.Length; frame += 2)
        {
            bool available = cursor + Taps / 2 < head.End;
            if (!available && !flowLost) Underruns++;
            flowLost = !available;
            (float left, float right) = available ? Sample(ring, head, cursor) : (lastLeft * .985f, lastRight * .985f);
            if (fadeLeft > 0)
            {
                (float oldLeft, float oldRight) = Sample(ring, head, previousCursor);
                float blend = 1f - (float)fadeLeft / fadeDuration;
                left = oldLeft + (left - oldLeft) * blend;
                right = oldRight + (right - oldRight) * blend;
                previousCursor += step;
                fadeLeft--;
            }
            lastLeft = left;
            lastRight = right;
            gain += Math.Clamp(requestedGain - gain, -maximumGainChange, maximumGainChange);
            output[frame] = Math.Clamp(left * gain, -1, 1);
            output[frame + 1] = Math.Clamp(right * gain, -1, 1);
            peak = Math.Max(peak, Math.Max(Math.Abs(output[frame]), Math.Abs(output[frame + 1])));
            cursor += step;
        }

        if (flowLost && target < head.End - Taps && Math.Abs(target - cursor) > inputRate * .015)
            BeginFade(target);
        return peak;
    }

    private void BeginFade(double target)
    {
        previousCursor = cursor;
        cursor = target;
        fadeLeft = fadeDuration;
        filteredError = 0;
    }

    private (float Left, float Right) Sample(FrameRing ring, RingPosition head, double position)
    {
        if (position < head.First - Taps || position + Taps / 2 >= head.End) return (0, 0);
        long center = (long)Math.Floor(position);
        int phase = Math.Clamp((int)((position - center) * Phases), 0, Phases - 1);
        float[] weights = table[phase];
        long start = center - Taps / 2 + 1;
        float left = 0, right = 0;
        for (int tap = 0; tap < Taps; tap++)
            ring.Accumulate(start + tap, head, weights[tap], ref left, ref right);
        return (left, right);
    }

    private static float[][] BuildKernel(double cutoff)
    {
        var kernel = new float[Phases][];
        for (int phase = 0; phase < Phases; phase++)
        {
            double fraction = phase / (double)Phases;
            var weights = new float[Taps];
            double sum = 0;
            for (int tap = 0; tap < Taps; tap++)
            {
                double x = tap - Taps / 2 + 1 - fraction;
                double angle = Math.PI * x * cutoff;
                double sinc = Math.Abs(angle) < 1e-8 ? 1 : Math.Sin(angle) / angle;
                double window = .42 + .5 * Math.Cos(Math.PI * x / (Taps / 2))
                    + .08 * Math.Cos(2 * Math.PI * x / (Taps / 2));
                weights[tap] = (float)(cutoff * sinc * window);
                sum += weights[tap];
            }
            for (int tap = 0; tap < Taps; tap++) weights[tap] /= (float)sum;
            kernel[phase] = weights;
        }
        return kernel;
    }
}
