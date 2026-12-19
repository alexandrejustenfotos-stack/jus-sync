namespace JusSync.Core;

public readonly record struct RingPosition(long First, long End, long EndQpc);

/// <summary>One producer and one render thread. Positions are in stereo source frames.</summary>
public sealed class FrameRing
{
    private readonly float[] data;
    private readonly int mask;
    private long first = long.MaxValue;
    private long end;
    private long endQpc;
    private int revision;

    public FrameRing(int minimumFrames)
    {
        if (minimumFrames is < 64 or > 2_097_152) throw new ArgumentOutOfRangeException(nameof(minimumFrames));
        int size = 1;
        while (size < minimumFrames) size *= 2;
        mask = size - 1;
        data = new float[size * 2];
    }

    public void Write(ReadOnlySpan<float> stereo, long start, long qpc)
    {
        Interlocked.Increment(ref revision);
        if (first == long.MaxValue || end != start) Volatile.Write(ref first, start);
        int frames = stereo.Length / 2;
        int skipped = Math.Max(0, frames - (mask + 1));
        int index = (int)((start + skipped) & mask) * 2;
        stereo = stereo[(skipped * 2)..];
        int contiguous = Math.Min(stereo.Length, data.Length - index);
        stereo[..contiguous].CopyTo(data.AsSpan(index));
        stereo[contiguous..].CopyTo(data);
        Volatile.Write(ref endQpc, qpc);
        Volatile.Write(ref end, start + frames);
        Interlocked.Increment(ref revision);
    }

    public RingPosition Snapshot()
    {
        var spin = new SpinWait();
        while (true)
        {
            int before = Volatile.Read(ref revision);
            long written = Volatile.Read(ref end);
            long stamp = Volatile.Read(ref endQpc);
            long writtenFirst = Volatile.Read(ref first);
            if ((before & 1) == 0 && before == Volatile.Read(ref revision))
                return new(Math.Max(writtenFirst, written - (mask + 1L)), written, stamp);
            spin.SpinOnce();
        }
    }

    public void Accumulate(long index, RingPosition snapshot, float weight, ref float left, ref float right)
    {
        if (index < snapshot.First || index >= snapshot.End) return;
        int offset = (int)(index & mask) * 2;
        left += data[offset] * weight;
        right += data[offset + 1] * weight;
    }
}
