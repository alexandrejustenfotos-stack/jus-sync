using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JusSync.Windows.Audio;

internal static class AudioTime
{
    public static long Qpc => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

    public static IDisposable Prioritize()
    {
        IntPtr handle = AvSetMmThreadCharacteristics("Audio", out _);
        return new Revert(handle);
    }

    [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", CharSet = CharSet.Unicode)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string taskName, out uint index);
    [DllImport("avrt.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    private sealed class Revert(IntPtr handle) : IDisposable
    {
        public void Dispose()
        {
            if (handle != IntPtr.Zero) AvRevertMmThreadCharacteristics(handle);
        }
    }
}
