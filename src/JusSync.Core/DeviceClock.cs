namespace JusSync.Core;

public sealed class DeviceClock
{
    private ulong previousPosition;
    private ulong previousQpc;
    public double Ppm { get; private set; }

    public void Observe(ulong position, ulong qpc, ulong frequency)
    {
        if (frequency == 0 || qpc == 0) return;
        if (previousQpc == 0 || qpc < previousQpc || position < previousPosition)
        {
            previousPosition = position;
            previousQpc = qpc;
            return;
        }
        ulong elapsed = qpc - previousQpc;
        if (elapsed < 20_000_000) return;
        double expected = elapsed * (frequency / 10_000_000.0);
        double ppm = ((position - previousPosition) / expected - 1) * 1e6;
        previousPosition = position;
        previousQpc = qpc;
        if (Math.Abs(ppm) <= 4000) Ppm = .75 * Ppm + .25 * Math.Clamp(ppm, -2500, 2500);
    }
}
