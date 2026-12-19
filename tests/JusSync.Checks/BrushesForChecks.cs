// The portable checks link the shipping OutputRow model. Only the WPF color handles
// are substituted because PresentationCore requires Windows. The native checks use it directly.
namespace System.Windows.Media;

public sealed record Brush(string Name);

internal static class Brushes
{
    public static Brush LightGray { get; } = new(nameof(LightGray));
    public static Brush GreenYellow { get; } = new(nameof(GreenYellow));
    public static Brush LightSlateGray { get; } = new(nameof(LightSlateGray));
    public static Brush LightPink { get; } = new(nameof(LightPink));
}
