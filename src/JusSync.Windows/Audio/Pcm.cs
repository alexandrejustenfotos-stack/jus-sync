using System.Buffers.Binary;
using System.IO;
using NAudio.Wave;

namespace JusSync.Windows.Audio;

internal sealed class Pcm
{
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00AA00389B71");
    private static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00AA00389B71");
    private readonly bool floating;
    private readonly int bytes;
    private readonly int stride;
    private readonly int channels;
    private readonly float[] left;
    private readonly float[] right;
    private readonly int[] speaker;
    private readonly int frontLeft;
    private readonly int frontRight;

    public Pcm(WaveFormat format)
    {
        var extensible = format as WaveFormatExtensible;
        floating = format.Encoding == WaveFormatEncoding.IeeeFloat || extensible?.SubFormat == FloatSubtype;
        bool integer = format.Encoding == WaveFormatEncoding.Pcm || extensible?.SubFormat == PcmSubtype;
        bytes = format.BitsPerSample / 8;
        channels = format.Channels;
        stride = format.BlockAlign;
        if ((!floating && !integer) || (floating ? bytes is not (4 or 8) : bytes is < 1 or > 4)
            || channels is < 1 or > 32 || stride < bytes * channels || format.SampleRate is < 8000 or > 384000)
            throw new NotSupportedException($"Formato WASAPI não suportado: {format}.");

        left = new float[channels];
        right = new float[channels];
        speaker = new int[channels];
        uint mask = ReadMask(extensible);
        int bit = 0;
        for (int channel = 0; channel < channels; channel++)
        {
            while (bit < 32 && (mask & (1u << bit)) == 0) bit++;
            int role = bit < 32 ? bit++ : channel;
            speaker[channel] = role;
            (left[channel], right[channel]) = role switch
            {
                0 => (1, 0), 1 => (0, 1), 2 => (.707f, .707f), 3 => (0, 0),
                4 or 6 or 9 or 12 or 15 => (.707f, 0),
                5 or 7 or 10 or 14 or 17 => (0, .707f),
                _ => (.5f, .5f)
            };
        }

        frontLeft = Array.IndexOf(speaker, 0);
        frontRight = Array.IndexOf(speaker, 1);
        if (channels > 2)
        {
            float scale = 1f / Math.Max(1, Math.Max(left.Sum(), right.Sum()));
            for (int c = 0; c < channels; c++) { left[c] *= scale; right[c] *= scale; }
        }
    }

    private static uint ReadMask(WaveFormatExtensible? format)
    {
        if (format == null) return 0;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        format.Serialize(writer);
        return stream.Length >= 28 ? BinaryPrimitives.ReadUInt32LittleEndian(stream.GetBuffer().AsSpan(24, 4)) : 0;
    }

    public unsafe void Decode(IntPtr bufferPointer, int frames, Span<float> stereo)
    {
        var raw = new ReadOnlySpan<byte>((void*)bufferPointer, frames * stride);
        for (int frame = 0; frame < frames; frame++)
        {
            int offset = frame * stride;
            if (channels == 1)
            {
                stereo[frame * 2] = stereo[frame * 2 + 1] = Read(raw.Slice(offset, bytes));
                continue;
            }

            float l = 0, r = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                float sample = Read(raw.Slice(offset + ch * bytes, bytes));
                l += left[ch] * sample;
                r += right[ch] * sample;
            }
            stereo[frame * 2] = l;
            stereo[frame * 2 + 1] = r;
        }
    }

    public unsafe void Encode(ReadOnlySpan<float> stereo, int frames, IntPtr bufferPointer)
    {
        var raw = new Span<byte>((void*)bufferPointer, frames * stride);
        if (floating && bytes == 4 && channels == 2 && stride == 8 && frontLeft == 0 && frontRight == 1)
        {
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(stereo).CopyTo(raw);
            return;
        }

        if (channels > 2 || stride != bytes * channels) raw.Clear();
        for (int frame = 0; frame < frames; frame++)
        {
            int offset = frame * stride;
            float leftValue = stereo[frame * 2], rightValue = stereo[frame * 2 + 1];
            if (channels == 1)
            {
                Write(raw.Slice(offset, bytes), (leftValue + rightValue) * .5f);
                continue;
            }

            // Only map the stereo pair to physical front channels, independent of channel count.
            int l = frontLeft >= 0 ? frontLeft : 0;
            int r = frontRight >= 0 && frontRight != l ? frontRight : l == 0 ? 1 : 0;
            if (!floating && bytes == 1)
                raw.Slice(offset, bytes * channels).Fill(128);
            Write(raw.Slice(offset + l * bytes, bytes), leftValue);
            Write(raw.Slice(offset + r * bytes, bytes), rightValue);
        }
    }

    private float Read(ReadOnlySpan<byte> sample)
    {
        if (floating)
        {
            float n = bytes == 4 ? BinaryPrimitives.ReadSingleLittleEndian(sample)
                : (float)BinaryPrimitives.ReadDoubleLittleEndian(sample);
            return float.IsFinite(n) ? Math.Clamp(n, -4, 4) : 0;
        }
        return bytes switch
        {
            1 => (sample[0] - 128) * (1f / 128),
            2 => BinaryPrimitives.ReadInt16LittleEndian(sample) * (1f / 32768),
            3 => ((sample[0] << 8) | (sample[1] << 16) | (sample[2] << 24)) * (1f / 2147483648f),
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample) * (1f / 2147483648f)
        };
    }

    private void Write(Span<byte> sample, float number)
    {
        if (floating)
        {
            if (bytes == 4) BinaryPrimitives.WriteSingleLittleEndian(sample, number);
            else BinaryPrimitives.WriteDoubleLittleEndian(sample, number);
            return;
        }
        switch (bytes)
        {
            case 1: sample[0] = (byte)Math.Round((number + 1) * 127.5); break;
            case 2: BinaryPrimitives.WriteInt16LittleEndian(sample, (short)Math.Round(number * 32767)); break;
            case 3:
                int value = (int)Math.Round(number * 8388607.0);
                sample[0] = (byte)value;
                sample[1] = (byte)(value >> 8);
                sample[2] = (byte)(value >> 16);
                break;
            case 4: BinaryPrimitives.WriteInt32LittleEndian(sample, (int)Math.Round(number * 2147483647.0)); break;
        }
    }
}
