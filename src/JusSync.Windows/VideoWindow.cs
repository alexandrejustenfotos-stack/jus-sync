using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using JusSync.Windows.Audio;

namespace JusSync.Windows;

internal sealed class VideoWindow : Window
{
    private readonly IAudioEngine engine;
    private readonly TextBlock caption = new() { FontSize = 37, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock timing = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Ellipse pulse = new() { Width = 160, Height = 160, StrokeThickness = 3, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock symbol = new() { FontSize = 64, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Ellipse mouth = new()
    {
        Width = 22, Height = 9, Fill = Brushes.Black, Stroke = Brushes.White, StrokeThickness = 1.5,
        VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 24), Visibility = Visibility.Collapsed
    };
    private static readonly Brush Active = new SolidColorBrush(Color.FromRgb(195, 251, 120));
    private static readonly Brush Inactive = new SolidColorBrush(Color.FromRgb(41, 56, 80));
    private static readonly Brush InactiveInk = new SolidColorBrush(Color.FromRgb(225, 234, 255));

    public VideoWindow(IAudioEngine engine)
    {
        this.engine = engine;
        Title = "Jus Sync · Teste audiovisual";
        Width = 660;
        Height = 490;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var eventVisual = new Grid { Margin = new Thickness(0, 15, 0, 15) };
        eventVisual.Children.Add(pulse);
        eventVisual.Children.Add(symbol);
        eventVisual.Children.Add(mouth);
        stack.Children.Add(caption);
        stack.Children.Add(eventVisual);
        stack.Children.Add(timing);
        var fullscreen = new Button
        {
            Content = "Tela cheia",
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0)
        };
        fullscreen.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        stack.Children.Add(fullscreen);
        Content = stack;
        Closed += (_, _) => CompositionTarget.Rendering -= Update;
        KeyDown += (_, args) => { if (args.Key == Key.Escape) Close(); };
        CompositionTarget.Rendering += Update;
    }

    private void Update(object? sender, EventArgs args)
    {
        var marker = engine.Marker;
        if (marker == null)
        {
            caption.Text = "Aguardando áudio";
            pulse.Fill = Inactive;
            return;
        }

        bool flash = AudioTime.Qpc - marker.Qpc < 1_250_000;
        pulse.Fill = flash ? Active : Inactive;
        pulse.Stroke = flash ? Brushes.White : Inactive;
        symbol.Foreground = flash ? Brushes.Black : InactiveInk;
        (caption.Text, symbol.Text) = marker.Kind switch
        {
            0 => ("Palma", "✦"),
            1 => ("Batida", "●"),
            2 or 3 or 4 => ("Contagem falada", marker.Number.ToString()),
            _ => ("Pulso", "○")
        };
        bool speech = marker.Kind is >= 2 and <= 4;
        mouth.Visibility = speech ? Visibility.Visible : Visibility.Collapsed;
        double elapsed = Math.Max(0, (AudioTime.Qpc - marker.Qpc) / 10_000_000.0);
        mouth.Height = speech && elapsed < .65 ? 6 + 13 * Math.Abs(Math.Sin(elapsed * 22)) * (1 - elapsed / .65) : 6;
        timing.Text = "Arraste para a TV. Compare o começo do som com o pulso visual. Esc para fechar.";
    }
}
