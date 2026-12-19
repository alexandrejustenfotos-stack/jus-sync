using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using JusSync.Core;

namespace JusSync.Windows;

public sealed class OutputRow(string id, Action<ControlCommand> command) : INotifyPropertyChanged
{
    private string name = "", type = "", status = "", delayText = "", delayEntryText = "", volumeText = "", muteTitle = "Mutar";
    private Brush statusBrush = Brushes.LightGray;
    private double delay, volume, level;
    private decimal stepMs = DelayAdjustment.DefaultStepMs;
    private bool delayEditable, applying;
    private static readonly StepChoice[] choices = DelayAdjustment.StepsMs
        .Select(value => new StepChoice(value, DelayAdjustment.Format(value) + " ms")).ToArray();

    public sealed record StepChoice(decimal Amount, string Label);

    public string Id { get; } = id;
    public string Name { get => name; private set => Change(ref name, value); }
    public string Type { get => type; private set => Change(ref type, value); }
    public string Status { get => status; private set => Change(ref status, value); }
    public string DelayText { get => delayText; private set => Change(ref delayText, value); }
    public string DelayEntryText { get => delayEntryText; private set => Change(ref delayEntryText, value); }
    public string VolumeText { get => volumeText; private set => Change(ref volumeText, value); }
    public string MuteTitle { get => muteTitle; private set => Change(ref muteTitle, value); }
    public Brush StatusBrush { get => statusBrush; private set => Change(ref statusBrush, value); }
    public double Level { get => level; private set => Change(ref level, value); }
    public bool DelayEditable { get => delayEditable; private set => Change(ref delayEditable, value); }
    public IReadOnlyList<StepChoice> StepChoices => choices;
    public decimal StepMs { get => stepMs; set => Change(ref stepMs, value); }

    public double Delay
    {
        get => delay;
        set
        {
            if (!double.IsFinite(value)) return;
            if (Change(ref delay, value) && !applying)
                command(new("setDelay", Id, DelayAdjustment.Normalize((decimal)value), null));
        }
    }

    public double Volume
    {
        get => volume;
        set { if (Change(ref volume, value) && !applying) command(new("setVolume", Id, (int)Math.Round(value), null)); }
    }

    public void Apply(OutputState state, bool editable)
    {
        applying = true;
        try
        {
            Name = state.Name;
            Type = state.Type + (state.Reference && state.Active && state.Included ? " · Referência" : "");
            Status = "● " + state.Status;
            StatusBrush = state.Status is "Reproduzindo" or "Conectada" ? Brushes.GreenYellow :
                state.Status is "Em espera" or "Conectando" ? Brushes.LightSlateGray : Brushes.LightPink;
            DelayEditable = editable;
            Delay = (double)state.DelayMs;
            Volume = state.Volume;
            DelayEntryText = DelayAdjustment.Format(state.DelayMs);
            DelayText = $"+{DelayEntryText} ms";
            VolumeText = $"{state.Volume}%";
            MuteTitle = state.Muted ? "Ativar som" : "Mutar";
            Level = double.IsFinite(state.Level) ? Math.Clamp(state.Level, 0, 1) : 0;
        }
        finally { applying = false; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Change<T>(ref T current, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return false;
        current = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        return true;
    }
}
