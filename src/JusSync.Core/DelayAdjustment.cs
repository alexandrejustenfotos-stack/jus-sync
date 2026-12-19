using System.Globalization;

namespace JusSync.Core;

public static class DelayAdjustment
{
    public const int MaximumMs = 2000;
    public const decimal DefaultStepMs = 25m;
    public static IReadOnlyList<decimal> StepsMs { get; } =
        Array.AsReadOnly(new[] { .1m, .25m, .5m, 1m, 5m, 10m, 25m, 50m, 100m });

    private static readonly CultureInfo BrazilianPortuguese = CultureInfo.GetCultureInfo("pt-BR");

    public static decimal Normalize(decimal value) =>
        Math.Round(Math.Clamp(value, 0, MaximumMs), 2, MidpointRounding.AwayFromZero);

    public static decimal Adjust(decimal current, decimal delta) =>
        Normalize(current + Math.Clamp(delta, -MaximumMs, MaximumMs));

    public static string Format(decimal value) => value.ToString("0.##", BrazilianPortuguese);

    public static bool TryParse(string text, out decimal value)
    {
        string normalized = text.Trim().Replace(',', '.');
        int separator = normalized.IndexOf('.');
        if ((separator < 0 || normalized.Length - separator <= 3)
            && decimal.TryParse(normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value)
            && value is >= 0 and <= MaximumMs)
            return true;

        value = 0;
        return false;
    }
}
