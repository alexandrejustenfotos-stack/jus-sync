using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JusSync.Core;
using JusSync.Remote;
using JusSync.Windows.Audio;
using JusSync.Windows.Platform;
using Microsoft.Win32;
using QRCoder;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace JusSync.Windows;

public partial class MainWindow : Window
{
    private readonly SettingsStore store;
    private readonly IAudioEngine audio;
    private readonly DispatcherTimer timer;
    private readonly ObservableCollection<OutputRow> rows = [];
    private Preferences preferences;
    private Endpoint[] devices = [];
    private bool ready, refreshing, running, testOnly, calibrating, closing, remoteBusy;
    private int generation;
    private long saveAt;
    private ToneMode tone;
    private ControlState snapshot = new(Environment.MachineName, "Áudio parado", false, false, false,
        ToneMode.Off, ListeningMode.Together, [], []);
    private RemoteHost? remote;
    private InvitationInfo? invitation;
    private VideoWindow? video;
    private string deviceNotice = "";
    private PhoneChoice[] phones = [];
    private Setup Setup => preferences.Setup;
    private static readonly string Version = typeof(MainWindow).Assembly.GetName().Version!.ToString(3);

    private sealed record Choice(string Id, string Label);
    private sealed record PhoneChoice(string Id, string Label, bool Connected);

    public MainWindow() : this(new SettingsStore(AppFiles.Settings), null) { }

    internal MainWindow(SettingsStore store, IAudioEngine? audio)
    {
        this.store = store;
        preferences = store.Load();
        InitializeComponent();
        OutputList.ItemsSource = rows;
        this.audio = audio ?? new AudioEngine();
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(170), DispatcherPriority.Background, Tick, Dispatcher);
        timer.Stop();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        ready = true;
        RefreshPickers();
        RefreshProfiles();
        Tick(this, EventArgs.Empty);
        SendAudioRequest();
        timer.Start();
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (closing) return;
        if (audio.Responsive) WindowsRouting.Beat();
        EngineState live = audio.State;
        if (!devices.SequenceEqual(live.Endpoints))
        {
            devices = live.Endpoints;
            RefreshNames();
            if (Setup.SourceId == null && Setup.InputMode == InputMode.VirtualAudio &&
                devices.FirstOrDefault(d => d.Active && d.Kind == EndpointKind.Virtual) is { } initial)
            {
                ApplySetup(Setup with { SourceId = initial.Id });
            }
            else RefreshPickers();
        }
        if (saveAt != 0 && Environment.TickCount64 >= saveAt) SaveSettings();

        var active = new HashSet<string>(Setup.AudibleOutputs().Select(item => item.Id), StringComparer.OrdinalIgnoreCase);
        var reference = Setup.Outputs.Where(o => active.Contains(o.Id)).OrderBy(o => o.DelayMs)
            .ThenByDescending(o => o.Kind == EndpointKind.Bluetooth).FirstOrDefault();
        OutputState[] outputs = Setup.Outputs.Select(output =>
        {
            bool connected = devices.Any(e => Same(e.Id, output.Id) && e.Active);
            bool included = active.Contains(output.Id);
            live.Branches.TryGetValue(output.Id, out var branch);
            var endpoint = devices.FirstOrDefault(e => Same(e.Id, output.Id));
            string type = (endpoint ?? new Endpoint(output.Id, output.Name, output.Kind, connected)).TypeLabel;
            string status = !connected ? "Desconectada" : !included ? "Em espera" :
                running ? branch?.Status ?? "Conectando" : "Conectada";
            return new OutputState(output.Id, output.DisplayName, type, status,
                included && Setup.Mode != ListeningMode.Together ? 0 : output.DelayMs,
                output.Volume, output.Muted, Setup.Outputs.Length > 1 && Same(reference?.Id, output.Id),
                Finite(branch?.Telemetry.Level ?? 0), branch?.Telemetry.Underruns ?? 0, Finite(branch?.Telemetry.Ppm ?? 0),
                included, connected);
        }).ToArray();
        string summary = running || live.Status == "Áudio parado · restauração pendente" ? live.Status : "Áudio parado";
        var updated = new ControlState(Environment.MachineName, summary, running, testOnly, calibrating, tone, Setup.Mode, outputs,
            preferences.Profiles.Select(p => p.Name).ToArray(),
            remote?.Valid == true ? OutputSelection.Panel(Setup, devices, Version) : null);
        Volatile.Write(ref snapshot, updated);
        SyncRows(outputs);
        AudioHeadline.Text = summary;
        AudioHeadline.Foreground = running && live.Capturing ? Brushes.GreenYellow : (Brush)FindResource("Muted");
        OutputCount.Text = $"Conectadas {outputs.Count(o => o.Active)} de {outputs.Length}";
        NoOutputPanel.Visibility = outputs.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = outputs.Length != 0 && (!running || testOnly);
        StopButton.IsEnabled = running;
        CalibrationButton.IsEnabled = outputs.Length >= 2 && !calibrating;
        GuidePanel.Visibility = calibrating ? Visibility.Visible : Visibility.Collapsed;
        ClickButton.Content = tone == ToneMode.Click ? "Parar clique" : "Teste de clique";
        UpdateRemote(updated);
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;

    private void SyncRows(OutputState[] outputs)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!outputs.Any(output => Same(output.Id, rows[i].Id))) rows.RemoveAt(i);
        for (int index = 0; index < outputs.Length; index++)
        {
            OutputState output = outputs[index];
            OutputRow? row = rows.FirstOrDefault(r => Same(r.Id, output.Id));
            if (row == null)
            {
                row = new OutputRow(output.Id, command => Report(LocalCommand(command, false)));
                row.Apply(output, Setup.Mode == ListeningMode.Together);
                rows.Insert(index, row);
                continue;
            }
            if (rows[index] != row) rows.Move(rows.IndexOf(row), index);
            row.Apply(output, Setup.Mode == ListeningMode.Together);
        }
    }

    private void RefreshNames()
    {
        var outputs = Setup.Outputs.Select(output =>
        {
            var endpoint = devices.FirstOrDefault(e => Same(e.Id, output.Id));
            if (endpoint is not null && !Same(endpoint.Name, output.Name))
                Say($"O Windows renomeou {output.Name} para {endpoint.Name}.");
            if (endpoint == null || !endpoint.Active)
            {
                Endpoint? replacement = OutputSelection.Replacement(output, devices, Setup.SourceId);
                if (replacement != null && deviceNotice != replacement.Id)
                {
                    deviceNotice = replacement.Id;
                    Say($"O ID de {output.Name} mudou. Adicione a saída reconhecida pelo Windows para recuperar o ajuste.");
                }
            }
            return endpoint is null ? output : output with { Name = endpoint.Name };
        }).ToArray();
        if (!outputs.SequenceEqual(Setup.Outputs))
        {
            preferences = preferences with { Setup = Setup with { Outputs = outputs } };
            ScheduleSave();
        }
    }

    private void RefreshPickers()
    {
        refreshing = true;
        try
        {
            SelectEnum(InputModeBox, Setup.InputMode);
            SelectEnum(ListeningBox, Setup.Mode);
            var sources = devices.Where(e => e.Active && (Setup.InputMode == InputMode.VirtualAudio
                ? e.Kind == EndpointKind.Virtual : e.Kind != EndpointKind.HandsFree)).ToArray();
            var sourceChoices = new List<Choice>();
            if (sources.Length == 0) sourceChoices.Add(new("", "Nenhuma origem disponível"));
            else sourceChoices.Add(new("", "Escolha a origem"));
            sourceChoices.AddRange(sources.Select(d => new Choice(d.Id, d.Name)));
            if (Setup.SourceId is { } selected && !sources.Any(e => Same(e.Id, selected)))
                sourceChoices.Add(new(selected, "Origem salva · desconectada"));
            SourceBox.ItemsSource = sourceChoices;
            SourceBox.SelectedValue = Setup.SourceId ?? "";
            string previous = CandidatesBox.SelectedValue as string ?? "";
            Choice[] possible = devices.Where(e => OutputSelection.IsCandidate(Setup, e))
                .Select(e => new Choice(e.Id, $"{e.Name} · {e.TypeLabel}")).ToArray();
            CandidatesBox.ItemsSource = possible.Length != 0 ? possible : [new("", "Nenhuma saída disponível")];
            CandidatesBox.SelectedValue = previous;
            if (CandidatesBox.SelectedIndex < 0) CandidatesBox.SelectedIndex = 0;
            ForceDefaultBox.IsChecked = Setup.ForceDefault;
            ForceDefaultBox.Visibility = Setup.InputMode == InputMode.VirtualAudio ? Visibility.Visible : Visibility.Collapsed;
            DriverButton.Visibility = Setup.InputMode == InputMode.VirtualAudio && sources.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            SourceNote.Text = Setup.InputMode == InputMode.Loopback
                ? "A origem deve ser uma saída diferente das que recebem áudio do Jus Sync."
                : sources.Length == 0 ? "Instale um cabo de áudio virtual compatível, como o VB-CABLE."
                : "Selecione a entrada de reprodução do cabo virtual. O Jus Sync captura o áudio por ela.";
            AutoStartBox.IsChecked = preferences.StartOnSignIn;
            ConfirmRestoreBox.IsChecked = preferences.ConfirmRestore;
        }
        finally { refreshing = false; }
    }

    private static void SelectEnum<T>(ComboBox box, T option) where T : struct, Enum =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == option.ToString());

    private void RefreshProfiles(string? select = null)
    {
        var names = preferences.Profiles.Select(p => p.Name).ToArray();
        ProfilesBox.ItemsSource = names;
        if (select != null) ProfilesBox.SelectedItem = names.FirstOrDefault(n => Same(n, select));
        if (ProfilesBox.SelectedIndex < 0 && names.Length > 0) ProfilesBox.SelectedIndex = 0;
    }

    private void ApplySetup(Setup desired, bool refreshPickers = true)
    {
        Setup current = Setup;
        Setup next = SettingsStore.Normalize(desired);
        preferences = preferences with { Setup = next };
        try { if (refreshPickers) RefreshPickers(); }
        catch
        {
            preferences = preferences with { Setup = current };
            throw;
        }
        if (current.InputMode != next.InputMode || !Same(current.SourceId, next.SourceId) ||
            current.ForceDefault != next.ForceDefault) generation++;
        RememberCombination(current);
        RememberCombination(next);
        SendAudioRequest();
        ScheduleSave();
    }

    private void RememberCombination(Setup setup)
    {
        if (setup.Outputs.Length == 0) return;
        var combinations = preferences.Combinations;
        if (combinations.Count >= 96 && !combinations.ContainsKey(setup.Combination))
            combinations.Remove(combinations.Keys.First());
        combinations[setup.Combination] = setup.Outputs;
    }

    private bool ChangeOutputs(Setup selection, string operation)
    {
        var current = Setup;
        var next = SettingsStore.Normalize(selection);
        if (preferences.Combinations.TryGetValue(next.Combination, out var last))
        {
            next = next with
            {
                Outputs = next.Outputs.Select(output =>
                {
                    var saved = last.FirstOrDefault(item => Same(item.Id, output.Id));
                    return saved == null ? output : output with
                    {
                        Alias = string.IsNullOrWhiteSpace(output.Alias) ? saved.Alias : output.Alias,
                        DelayMs = saved.DelayMs, Volume = saved.Volume, Muted = saved.Muted
                    };
                }).ToArray()
            };
        }
        try
        {
            ApplySetup(next);
            AppFiles.Log($"{operation} · {string.Join(" | ", next.Outputs.Select(output => $"{output.Kind} {output.DisplayName}"))}.");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Windows.Markup.XamlParseException)
        {
            preferences = preferences with { Setup = current };
            SendAudioRequest();
            ScheduleSave();
            AppFiles.Error(operation, ex);
            Say("A alteração de saídas falhou. A seleção anterior foi mantida. Use Copiar diagnóstico.");
            return false;
        }
    }

    private void SendAudioRequest() => audio.Set(new(Setup, running, testOnly, tone, generation));
    private void ScheduleSave() => saveAt = Environment.TickCount64 + 370;

    private bool SaveSettings()
    {
        saveAt = 0;
        try { store.Save(preferences); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say("As configurações não puderam ser salvas.");
            AppFiles.Error("Salvar configurações", ex);
            return false;
        }
    }

    private void InputModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ready || refreshing || InputModeBox.SelectedItem is not ComboBoxItem item) return;
        if (!Enum.TryParse((string)item.Tag, out InputMode mode)) return;
        SetInputMode(mode);
    }

    private void SetInputMode(InputMode mode)
    {
        if (mode == Setup.InputMode) return;
        string? source = mode == InputMode.VirtualAudio
            ? devices.FirstOrDefault(d => d.Active && d.Kind == EndpointKind.Virtual)?.Id : null;
        ApplySetup(Setup with { InputMode = mode, SourceId = source });
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ready || refreshing) return;
        string? id = SourceBox.SelectedValue as string;
        if (string.IsNullOrEmpty(id)) id = null;
        if (id != null && Setup.Outputs.Any(o => Same(o.Id, id)))
        {
            Say("Escolha uma origem que não esteja na lista de saídas.");
            RefreshPickers();
            return;
        }
        ApplySetup(Setup with { SourceId = id });
    }

    private void ListeningChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ready || refreshing || ListeningBox.SelectedItem is not ComboBoxItem item) return;
        if (!Enum.TryParse((string)item.Tag, out ListeningMode mode)) return;
        SetListeningMode(mode);
    }

    private void SetListeningMode(ListeningMode mode)
    {
        if (calibrating && mode != ListeningMode.Together) _ = FinishCalibration();
        ApplySetup(Setup with { Mode = mode });
        if (Setup.Outputs.Length > 0 && !Setup.AudibleOutputs().Any())
            Say("Adicione um dispositivo compatível com esta prioridade.");
    }

    private void ForceDefaultClick(object sender, RoutedEventArgs args)
    {
        if (ready) ApplySetup(Setup with { ForceDefault = ForceDefaultBox.IsChecked == true });
    }

    private void AddClick(object sender, RoutedEventArgs args)
        => Report(SelectOutputs(OutputSelection.Add(Setup, devices, CandidatesBox.SelectedValue as string), "Adicionar saída"));

    private void DualClick(object sender, RoutedEventArgs args)
        => Report(SelectOutputs(OutputSelection.Pair(Setup, devices), "Selecionar dupla"));

    private CommandResult SelectOutputs((Setup? Next, string Message) selection, string operation)
    {
        if (selection.Next == null) return new(false, selection.Message);
        if (!ChangeOutputs(selection.Next, operation)) return new(false, "A seleção de saídas não pôde ser aplicada.");
        if (selection.Message.Length > 0) Say(selection.Message);
        return new(true);
    }

    private static OutputRow? Row(object sender) => (sender as FrameworkElement)?.DataContext as OutputRow;
    private void StepClick(object sender, RoutedEventArgs args)
    {
        if (Row(sender) is { } row && sender is Button { Tag: string direction })
            Report(LocalCommand(new("adjustDelay", row.Id, direction == "-" ? -row.StepMs : row.StepMs, null)));
    }

    private void ApplyDelayClick(object sender, RoutedEventArgs args)
    {
        if (sender is Button { CommandParameter: TextBox entry }) ApplyDelay(entry);
    }

    private void DelayEntryKeyDown(object sender, KeyEventArgs args)
    {
        if (sender is not TextBox entry || args.Key != Key.Enter) return;
        args.Handled = true;
        ApplyDelay(entry);
    }

    private void ApplyDelay(TextBox entry)
    {
        if (Row(entry) is not { } row) return;
        if (!DelayAdjustment.TryParse(entry.Text, out decimal value))
        {
            Say("Digite de 0 a 2.000 ms com até duas casas decimais. Exemplo 275,25.");
            entry.Focus();
            entry.SelectAll();
            return;
        }
        var result = LocalCommand(new("setDelay", row.Id, value, null));
        if (result.Ok) entry.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        Report(result);
    }

    private void MuteClick(object sender, RoutedEventArgs args)
    {
        if (Row(sender) is { } row) LocalCommand(new("toggleMute", row.Id, null, null), false);
    }

    private void RenameClick(object sender, RoutedEventArgs args)
    {
        if (Row(sender) is not { } row) return;
        string? label = Prompt("Renomear saída", "Nome da saída no Jus Sync", row.Name, 50, true);
        if (label != null)
            ApplySetup(Setup with { Outputs = Setup.Outputs.Select(o => Same(o.Id, row.Id) ? o with { Alias = label } : o).ToArray() }, false);
    }

    private void RemoveClick(object sender, RoutedEventArgs args)
    {
        if (Row(sender) is { } row) Report(RemoveOutput(row.Id));
    }

    private CommandResult RemoveOutput(string? id)
    {
        var remaining = Setup.Outputs.Where(o => !Same(o.Id, id)).ToArray();
        if (remaining.Length == Setup.Outputs.Length) return new(false, "Saída não encontrada.");
        if (!ChangeOutputs(Setup with { Outputs = remaining }, "Remover saída"))
            return new(false, "A saída não pôde ser removida.");
        if (Setup.Outputs.Length == 0) StopAudio();
        else if (calibrating && Setup.Outputs.Length < 2) _ = FinishCalibration();
        return new(true);
    }

    private void StartClick(object sender, RoutedEventArgs args) => Report(StartAudio());
    private void StopClick(object sender, RoutedEventArgs args) => StopAudio();
    private void ClickTestClick(object sender, RoutedEventArgs args) => Report(ToggleClick());
    private void CalibrateClick(object sender, RoutedEventArgs args) => Report(BeginCalibration());
    private void FinishClick(object sender, RoutedEventArgs args) => Report(FinishCalibration());

    private CommandResult StartAudio()
    {
        var source = devices.FirstOrDefault(e => e.Active && Same(e.Id, Setup.SourceId));
        if (source == null) return new(false, "Selecione uma origem de áudio ativa. Para o modo recomendado, instale o VB-CABLE.");
        if (Setup.Outputs.Any(o => Same(o.Id, source.Id)))
            return new(false, "Escolha uma origem diferente das saídas para evitar realimentação.");
        if (Setup.InputMode == InputMode.VirtualAudio && source.Kind != EndpointKind.Virtual)
            return new(false, "Escolha o dispositivo de reprodução do cabo virtual.");
        if (!OutputSelection.CanCapture(Setup, source))
            return new(false, "Escolha um dispositivo ativo de reprodução como origem.");
        if (!HasAvailableOutput())
            return new(false, "Conecte pelo menos uma saída da prioridade escolhida.");
        if (running && !testOnly) return new(true);
        tone = ToneMode.Off;
        calibrating = false;
        CloseVideo();
        running = true;
        testOnly = false;
        generation++;
        SendAudioRequest();
        Say("Iniciando distribuição do áudio do Windows.");
        return new(true);
    }

    private void StopAudio()
    {
        running = false;
        testOnly = false;
        calibrating = false;
        tone = ToneMode.Off;
        generation++;
        SendAudioRequest();
        CloseVideo();
    }

    private bool HasAvailableOutput() => OutputSelection.HasOutput(Setup, devices);

    private CommandResult StartTone(ToneMode mode)
    {
        if (!HasAvailableOutput())
            return new(false, "Conecte uma saída antes de tocar o teste.");
        if (!running)
        {
            running = true;
            testOnly = true;
            generation++;
        }
        tone = mode;
        SendAudioRequest();
        return new(true);
    }

    private CommandResult ToggleClick()
    {
        if (tone == ToneMode.Click)
        {
            if (calibrating) return FinishCalibration();
            EndTone();
            return new(true);
        }
        CloseVideo();
        return StartTone(ToneMode.Click);
    }

    private CommandResult BeginCalibration()
    {
        if (Setup.Outputs.Count(o => devices.Any(d => OutputSelection.IsAvailableOutput(d) && Same(d.Id, o.Id))) < 2)
            return new(false, "Conecte pelo menos duas saídas para calibrar.");
        ApplySetup(Setup with { Mode = ListeningMode.Together });
        CloseVideo();
        var result = StartTone(ToneMode.Click);
        calibrating = result.Ok;
        return result;
    }

    private CommandResult FinishCalibration()
    {
        if (!calibrating) return new(true);
        string title = string.Join(" + ", Setup.Outputs.Select(o => o.DisplayName));
        const string prefix = "Calibração · ";
        string name = prefix + title[..Math.Min(title.Length, 50 - prefix.Length)];
        var result = SaveProfile(name);
        if (!result.Ok) SaveSettings();
        calibrating = false;
        EndTone();
        if (result.Ok) Say("Calibração salva para esta combinação.");
        return result;
    }

    private void EndTone()
    {
        tone = ToneMode.Off;
        if (testOnly) StopAudio();
        else SendAudioRequest();
    }

    private void VideoClick(object sender, RoutedEventArgs args)
    {
        if (video != null) { video.Activate(); return; }
        if (calibrating) _ = FinishCalibration();
        var result = StartTone(ToneMode.Video);
        if (!result.Ok) { Report(result); return; }
        video = new VideoWindow(audio) { Owner = this };
        video.Closed += (_, _) =>
        {
            video = null;
            if (tone == ToneMode.Video) EndTone();
        };
        video.Show();
    }

    private void CloseVideo()
    {
        if (video == null) return;
        VideoWindow current = video;
        video = null;
        current.Close();
    }

    private void ReconnectClick(object sender, RoutedEventArgs args)
    {
        audio.RetryOutputs();
        if (!devices.Any(e => e.Active && e.Kind == EndpointKind.Bluetooth))
        {
            Open("ms-settings:bluetooth");
            Say("Selecione a Alexa no Bluetooth do Windows. A saída será retomada quando ela aparecer.");
        }
        else Say("As saídas selecionadas serão reabertas se o áudio estiver rodando.");
    }

    private async void EmergencyClick(object sender, RoutedEventArgs args)
    {
        bool changedByApp = WindowsRouting.HasLease;
        StopAudio();
        try
        {
            string? source = Setup.SourceId;
            bool virtualMode = Setup.InputMode == InputMode.VirtualAudio;
            Endpoint? fallback = devices.FirstOrDefault(e => e is { Active: true, Kind: EndpointKind.Speakers })
                ?? devices.FirstOrDefault(e => e is { Active: true, Kind: EndpointKind.Hdmi })
                ?? devices.FirstOrDefault(e => e.Active && e.Kind is not (EndpointKind.Virtual or EndpointKind.HandsFree));
            await Task.Run(() =>
            {
                WindowsRouting.Restore();
                if (!changedByApp && source != null && fallback != null && virtualMode)
                    WindowsRouting.SetPhysicalIfUsing(source, fallback.Id);
            });
            audio.Refresh();
            if (WindowsRouting.HasLease || (source != null && fallback == null && WindowsRouting.IsCurrent(source)))
            {
                Open("ms-settings:sound");
                Say("Selecione uma saída física nas configurações de som do Windows.");
            }
            else Say("Rota do Windows restaurada.");
        }
        catch (Exception ex)
        {
            AppFiles.Error("Restauração manual", ex);
            Open("ms-settings:sound");
            Say("Selecione uma saída física nas configurações de som do Windows.");
        }
    }

    private CommandResult SaveProfile(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 50 || name.Any(char.IsControl)) return new(false, "Informe um nome com até 50 caracteres.");
        if (Setup.Outputs.Length == 0) return new(false, "Adicione pelo menos uma saída ao perfil.");
        var previous = preferences.Profiles.Where(item => !Same(item.Name, name)).ToList();
        if (previous.Count >= 48) return new(false, "O limite é de 48 perfis.");
        previous.Add(new Profile(name, Setup));
        preferences = preferences with { Profiles = previous.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() };
        RememberCombination(Setup);
        if (!SaveSettings()) return new(false, "O perfil está na sessão, mas não foi gravado em disco.");
        RefreshProfiles(name);
        Say($"Perfil salvo · {name}");
        return new(true);
    }

    private CommandResult LoadProfile(string? name)
    {
        Profile? profile = preferences.Profiles.FirstOrDefault(item => Same(item.Name, name));
        if (profile == null) return new(false, "Perfil indisponível.");
        if (calibrating) _ = FinishCalibration();
        var outputs = profile.Setup.Outputs.Select(output =>
        {
            if (devices.Any(e => e.Active && Same(e.Id, output.Id))) return output;
            Endpoint? match = OutputSelection.Replacement(output, devices, profile.Setup.SourceId);
            return match == null ? output : output with { Id = match.Id, Name = match.Name, Container = match.Container };
        }).ToArray();
        ApplySetup(profile.Setup with { Outputs = outputs });
        RefreshProfiles(profile.Name);
        Say($"Perfil carregado · {profile.Name}");
        return new(true);
    }

    private void LoadProfileClick(object sender, RoutedEventArgs args) => Report(LoadProfile(ProfilesBox.SelectedItem as string));
    private void SaveProfileClick(object sender, RoutedEventArgs args)
    {
        string? name = Prompt("Salvar perfil", "Nome do perfil", ProfilesBox.SelectedItem as string ?? "", 50);
        if (name != null) Report(SaveProfile(name));
    }

    internal CommandResult LocalCommand(ControlCommand command, bool sendState = true)
    {
        if (closing) return new(false, "O Jus Sync está fechando.");
        try
        {
            CommandResult result = command.Action switch
            {
                "setDelay" or "adjustDelay" or "setVolume" or "toggleMute" or "setMuted" => OutputCommand(command),
                "addOutput" => SelectOutputs(OutputSelection.Add(Setup, devices, command.Id), "Adicionar saída"),
                "selectPair" => SelectOutputs(OutputSelection.Pair(Setup, devices), "Selecionar dupla"),
                "removeOutput" => RemoveOutput(command.Id),
                "setMode" => SetRemoteMode(command.Name),
                "setInputMode" => SetRemoteInput(command.Name),
                "setSource" => SetRemoteSource(command.Id),
                "refreshDevices" => RefreshAudioDevices(),
                "start" => StartAudio(),
                "stop" => StopCommand(),
                "click" => ToggleClick(),
                "calibrate" => BeginCalibration(),
                "finishCalibration" => FinishCalibration(),
                "saveProfile" => SaveProfile(command.Name),
                "loadProfile" => LoadProfile(command.Name),
                _ => new(false, "Comando não reconhecido.")
            };
            if (sendState) Tick(this, EventArgs.Empty);
            return result;
        }
        catch (Exception ex) when (sendState)
        {
            AppFiles.Error("Executar comando do controle remoto", ex);
            return new(false, "O Jus Sync não conseguiu aplicar o comando. Consulte o diagnóstico no notebook.");
        }
    }

    private CommandResult SetRemoteMode(string? name)
    {
        ListeningMode? mode = name switch
        {
            "together" => ListeningMode.Together,
            "tvPicture" => ListeningMode.TvPicture,
            "bluetooth" => ListeningMode.Bluetooth,
            "lowLatency" => ListeningMode.LowLatency,
            _ => null
        };
        if (mode is not { } selected) return new(false, "Prioridade inválida.");
        if (running && !OutputSelection.HasOutput(Setup with { Mode = selected }, devices))
            return new(false, "Conecte uma saída compatível com esta prioridade.");
        SetListeningMode(selected);
        return new(true);
    }

    private CommandResult SetRemoteInput(string? name)
    {
        if (running) return new(false, "Pare o áudio para trocar o modo de captura.");
        if (name == "virtualAudio") SetInputMode(InputMode.VirtualAudio);
        else if (name == "loopback") SetInputMode(InputMode.Loopback);
        else return new(false, "Modo de captura inválido.");
        return new(true);
    }

    private CommandResult SetRemoteSource(string? id)
    {
        if (running) return new(false, "Pare o áudio para trocar a origem.");
        var source = devices.FirstOrDefault(endpoint => Same(endpoint.Id, id));
        if (!OutputSelection.CanCapture(Setup, source))
            return new(false, "Escolha uma origem ativa diferente das saídas em uso.");
        ApplySetup(Setup with { SourceId = source!.Id });
        return new(true);
    }

    private CommandResult RefreshAudioDevices()
    {
        audio.RetryOutputs();
        return new(true);
    }

    private CommandResult StopCommand()
    {
        StopAudio();
        return new(true);
    }

    private CommandResult OutputCommand(ControlCommand command)
    {
        var (next, result) = OutputSelection.ApplyCommand(Setup, command);
        if (result.Ok) ApplySetup(next, false);
        return result;
    }

    private async void RemoteClick(object sender, RoutedEventArgs args)
    {
        if (remoteBusy) return;
        if (remote?.Valid == true) { ShowInvite(); return; }
        remoteBusy = true;
        RemoteButton.IsEnabled = false;
        RemoteHost? pending = null;
        try
        {
            if (remote != null) { await DisposeRemote(remote); remote = null; }
            var address = await Task.Run(() => PrivateWifi.Find());
            if (address == null)
            {
                Say("Conecte o notebook ao Wi-Fi e defina o perfil dessa rede como Privado no Windows.");
                return;
            }
            pending = new RemoteHost(address, () => PrivateWifi.Find(address) != null,
                () => Volatile.Read(ref snapshot), (command, cancellation) => Dispatcher.InvokeAsync(() => LocalCommand(command), DispatcherPriority.Normal, cancellation).Task);
            await pending.StartAsync();
            if (closing) return;
            remote = pending;
            pending = null;
            RemotePanel.Visibility = Visibility.Visible;
            RemoteButton.Content = "Gerar QR de pareamento";
            ShowInvite();
        }
        catch (Exception ex)
        {
            AppFiles.Error("Abrir controle remoto", ex);
            if (!closing) Say("O controle remoto não pôde iniciar. Use Copiar diagnóstico.");
        }
        finally
        {
            if (pending != null) await DisposeRemote(pending);
            remoteBusy = false;
            if (!closing) RemoteButton.IsEnabled = true;
        }
    }

    private void ShowInvite()
    {
        var host = remote;
        if (host?.Valid != true) return;
        try { invitation = host.Invite(); }
        catch (InvalidOperationException) when (!host.Valid)
        {
            Say("O Wi-Fi mudou. Clique em Conectar celular para gerar outro QR.");
            return;
        }
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(invitation.Link, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        using var stream = new MemoryStream(code.GetGraphic(6));
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        QrImage.Source = image;
        QrFrame.Visibility = Visibility.Visible;
        PinText.Text = $"{invitation.Pin[..3]} {invitation.Pin[3..]}";
        AddressText.Text = invitation.Address;
        Say("Leia o QR com o celular e confirme o PIN.");
    }

    private void UpdateRemote(ControlState state)
    {
        if (remote == null) return;
        if (!remote.Valid)
        {
            RemotePanel.Visibility = Visibility.Collapsed;
            RemoteButton.Content = "Conectar celular";
            if (RemotePanel.IsVisible || invitation != null) Say("O Wi-Fi privado mudou. O acesso remoto foi encerrado.");
            invitation = null;
            return;
        }
        var next = remote.Phones.Select(p => new PhoneChoice(p.Id, $"{p.Name} · {p.Ip}", p.Connected)).ToArray();
        if (!phones.SequenceEqual(next))
        {
            bool pairedNew = next.Any(p => phones.All(previous => previous.Id != p.Id));
            string? selected = PhonesBox.SelectedValue as string;
            phones = next;
            PhonesBox.ItemsSource = phones;
            PhonesBox.SelectedValue = selected;
            if (PhonesBox.SelectedIndex < 0 && phones.Length > 0) PhonesBox.SelectedIndex = 0;
            if (pairedNew) DisableInviteDisplayIfUsed();
        }
        PhonesText.Text = $"Celulares pareados {phones.Length} · online {phones.Count(p => p.Connected)}";
        var expires = invitation?.Expires - DateTimeOffset.UtcNow ?? TimeSpan.Zero;
        if (invitation != null && expires <= TimeSpan.Zero)
        {
            QrFrame.Visibility = Visibility.Collapsed;
            PinText.Text = "Convite expirado";
        }
        ExpiryText.Text = invitation == null ? "Gere outro QR para parear." :
            expires <= TimeSpan.Zero ? "QR expirado" : $"QR válido por {Math.Ceiling(expires.TotalSeconds):0} s";
        remote.Publish(state);
    }

    private void DisableInviteDisplayIfUsed()
    {
        if (invitation != null && phones.Length > 0)
        {
            QrImage.Source = null;
            QrFrame.Visibility = Visibility.Collapsed;
            PinText.Text = "Pareamento concluído";
            invitation = null;
        }
    }

    private void NewInviteClick(object sender, RoutedEventArgs args) => ShowInvite();
    private void CopyLinkClick(object sender, RoutedEventArgs args)
    {
        if (invitation != null && invitation.Expires > DateTimeOffset.UtcNow) Copy(invitation.Link, "Link local copiado.");
        else Say("Gere um QR novo para copiar o link.");
    }

    private void RevokeClick(object sender, RoutedEventArgs args)
    {
        if (PhonesBox.SelectedValue is string id)
        {
            remote?.Revoke(id);
            Say("Sessão do celular revogada.");
        }
    }

    private async void DisableRemoteClick(object sender, RoutedEventArgs args)
    {
        var previous = remote;
        remote = null;
        invitation = null;
        phones = [];
        PhonesBox.ItemsSource = null;
        previous?.Invalidate();
        RemotePanel.Visibility = Visibility.Collapsed;
        RemoteButton.Content = "Conectar celular";
        if (previous != null) await DisposeRemote(previous);
        if (!closing) Say("Controle remoto desativado.");
    }

    private static async Task DisposeRemote(RemoteHost host)
    {
        try { await host.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) { AppFiles.Error("Encerrar servidor de controle", ex); }
    }

    private void AutoStartClick(object sender, RoutedEventArgs args)
    {
        if (!ready || refreshing) return;
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            bool enabled = AutoStartBox.IsChecked == true;
            if (enabled) run.SetValue("JusSync", $"\"{Environment.ProcessPath}\" --minimized");
            else run.DeleteValue("JusSync", false);
            preferences = preferences with { StartOnSignIn = enabled };
            ScheduleSave();
        }
        catch (Exception ex)
        {
            AppFiles.Log($"Inicialização automática ({ex.HResult:X8}).");
            AutoStartBox.IsChecked = preferences.StartOnSignIn;
            Say("O Windows não permitiu alterar a inicialização automática.");
        }
    }

    private void ConfirmRestoreClick(object sender, RoutedEventArgs args)
    {
        if (!ready || refreshing) return;
        preferences = preferences with { ConfirmRestore = ConfirmRestoreBox.IsChecked == true };
        ScheduleSave();
    }

    private void BackupClick(object sender, RoutedEventArgs args)
    {
        var dialog = new SaveFileDialog { Filter = "Configurações Jus Sync (*.json)|*.json", FileName = "JusSync-config.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, System.Text.Json.JsonSerializer.Serialize(preferences,
                new System.Text.Json.JsonSerializerOptions(Protocol.Json) { WriteIndented = true }));
            Say("Backup das configurações exportado.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Não foi possível gravar o backup."); }
    }

    private void SoundSettingsClick(object sender, RoutedEventArgs args) => Open("ms-settings:sound");
    private void DriverClick(object sender, RoutedEventArgs args) => Open("https://vb-audio.com/Cable/");
    private void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { AppFiles.Log($"Abrir configurações ({ex.HResult:X8})."); Say("Não foi possível abrir o destino."); }
    }

    private void HowClick(object sender, RoutedEventArgs args)
    {
        ShowText("Como funciona", """
            Conecte a TV ao notebook por HDMI. Pareie também a Alexa ou a caixa Bluetooth diretamente com o notebook.

            O cabo virtual recebe o som dos aplicativos. O Jus Sync envia esse mesmo programa de áudio para as saídas selecionadas, com volume e atraso independentes. Um dispositivo USB ou os alto-falantes internos podem entrar na mesma lista.

            O Bluetooth costuma chegar depois do HDMI. Deixe a saída mais lenta como referência e aumente o atraso da mais rápida ouvindo o teste de cliques. O ajuste depende da TV, do modo de áudio e da posição de quem escuta. A distância física e os reflexos também mudam o eco no ambiente.

            As saídas duplicam o programa de áudio. Para um par estéreo físico com um canal por caixa, use duas caixas compatíveis configuradas como par estéreo.

            • Sincronia entre as saídas mantém o áudio duplicado com os atrasos do perfil.
            • Imagem da TV usa apenas o HDMI com zero atraso adicional do perfil.
            • Priorizar caixa Bluetooth usa só a caixa com zero atraso adicional do perfil.
            • Menor atraso usa uma saída, prioriza HDMI ou cabeada e reduz o buffer quando o driver permite.

            O Windows pode reduzir a qualidade Bluetooth ao usar o microfone da mesma caixa ou headset. Encerre a chamada ou escolha o microfone interno do notebook. Em Windows 11 o endpoint pode ser único, e o próprio sistema troca o perfil.

            O modo WASAPI avançado captura uma origem diferente das saídas selecionadas. Conteúdo protegido pode ficar mudo. O controle do celular funciona apenas no Wi-Fi privado local.
            """);
    }

    private void DiagnosisClick(object sender, RoutedEventArgs args)
    {
        var current = audio.State;
        const int maxTail = 40;
        string log = "";
        try { if (File.Exists(AppFiles.LogPath)) log = string.Join(Environment.NewLine, File.ReadLines(AppFiles.LogPath).TakeLast(maxTail)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string rowsText = string.Join(Environment.NewLine, snapshot.Outputs.Select(o =>
            $"{o.Name} · {o.Type} · {o.Status} · +{DelayAdjustment.Format(o.DelayMs)} ms · {o.Volume}% · faltas {o.Underruns} · clock {o.ClockPpm:F0} ppm"));
        var source = current.Endpoints.FirstOrDefault(endpoint => Same(endpoint.Id, Setup.SourceId));
        Copy($"Jus Sync {AppFiles.Version}{Environment.NewLine}Windows {Environment.OSVersion.Version}{Environment.NewLine}" +
            $"{current.Status}{Environment.NewLine}Formato da entrada {current.InputRate} Hz · descontinuidades {current.CaptureGaps}{Environment.NewLine}" +
            $"Modo {Setup.Mode} · origem {Setup.InputMode} ({source?.Name ?? "sem origem ativa"}) · padrão virtual {current.VirtualDefault}{Environment.NewLine}" +
            $"Registro de recuperação ativo {WindowsRouting.HasLease}{Environment.NewLine}" +
            $"{rowsText}{Environment.NewLine}{log}", "Diagnóstico copiado.");
    }

    private string? Prompt(string title, string label, string initial, int max, bool allowEmpty = false)
    {
        var input = new TextBox { Text = initial, MaxLength = max, Margin = new Thickness(0, 7, 0, 11) };
        var content = new StackPanel { Margin = new Thickness(17) };
        content.Children.Add(new TextBlock { Text = label });
        content.Children.Add(input);
        var confirm = new Button { Content = "Salvar", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        content.Children.Add(confirm);
        var dialog = new Window
        {
            Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 370, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Content = content
        };
        confirm.Click += (_, _) => { if (allowEmpty || !string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void ShowText(string title, string text)
    {
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20), FontSize = 15 };
        new Window
        {
            Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 620, Height = 650, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body }
        }.ShowDialog();
    }

    private static bool Same(string? first, string? second) => StringComparer.OrdinalIgnoreCase.Equals(first, second);
    private void Say(string message) => MessageLine.Text = message;
    private void Report(CommandResult result) { if (!result.Ok) Say(result.Error ?? "A operação falhou."); }

    private void Copy(string text, string done)
    {
        try { Clipboard.SetText(text); Say(done); }
        catch (System.Runtime.InteropServices.COMException) { Say("A área de transferência está ocupada. Tente novamente."); }
    }

    private void OnClosing(object? sender, CancelEventArgs args)
    {
        if (closing) return;
        if (preferences.ConfirmRestore && WindowsRouting.HasLease &&
            MessageBox.Show(this, "Restaurar a saída do Windows e fechar o Jus Sync?", "Jus Sync", MessageBoxButton.OKCancel)
            == MessageBoxResult.Cancel)
        {
            args.Cancel = true;
            return;
        }
        CloseSession();
    }

    internal void CloseSession()
    {
        if (closing) return;
        closing = true;
        timer.Stop();
        var server = remote;
        remote = null;
        try
        {
            StopAudio();
            SaveSettings();
        }
        catch (Exception ex) { AppFiles.Error("Fechar interface", ex); }
        finally
        {
            try { audio.Dispose(); }
            catch (Exception ex) { AppFiles.Error("Parar mecanismo de áudio", ex); }
        }

        if (server == null) return;
        try
        {
            server.Invalidate();
            if (!Task.Run(() => DisposeRemote(server)).Wait(TimeSpan.FromSeconds(3)))
                AppFiles.Log("O servidor de controle excedeu o prazo de encerramento.");
        }
        catch (Exception ex) { AppFiles.Error("Fechar controle remoto", ex); }
    }
}
