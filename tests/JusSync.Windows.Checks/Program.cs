using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using JusSync.Core;
using JusSync.Windows;
using JusSync.Windows.Audio;
using JusSync.Windows.Platform;
using NAudio.CoreAudioApi;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        string temp = Path.Combine(Path.GetTempPath(), $"JusSync-Wpf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            var store = new SettingsStore(Path.Combine(temp, "config.json"));
            CheckWindow(store);
            Console.WriteLine("OK · WPF: cartões reais, seleção individual e dupla, medidor vivo, sliders, calibrar e saídas em execução simulada.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            app.Shutdown();
            Directory.Delete(temp, recursive: true);
        }
    }

    private static void CheckWindow(SettingsStore store)
    {
        Require(DeviceCatalog.Classify("TV HDMI", 9, DataFlow.Render) == EndpointKind.Hdmi, "Classificação HDMI.");
        Require(DeviceCatalog.Classify("Alexa Echo Dot BTHENUM", 1, DataFlow.Render) == EndpointKind.Bluetooth, "Classificação A2DP.");
        Require(DeviceCatalog.Classify("Echo Dot Hands-Free AG audio", 5, DataFlow.Render) == EndpointKind.HandsFree, "Classificação de chamadas.");
        Require(DeviceCatalog.Classify("CABLE Input (VB-Audio Virtual Cable)", 1, DataFlow.Render) == EndpointKind.Virtual, "Classificação do VB-CABLE.");

        var audio = new AudioStub();
        var window = new MainWindow(store, audio) { ShowActivated = false };
        try
        {
            window.Show();
            var picker = (ComboBox)window.FindName("CandidatesBox");
            var list = (ItemsControl)window.FindName("OutputList");
            WaitFor(() => audio.Request.Setup.SourceId == "vb");

            Add("hdmi");
            WaitFor(() => list.Items.Count == 1);
            Require(Row(0).Id == "hdmi", "Seleção individual da TV.");
            Require(Meter(0).GetBindingExpression(ProgressBar.ValueProperty)?.ParentBinding.Mode == BindingMode.OneWay,
                "O medidor do cartão deve usar OneWay.");
            Click(Card(0), "Remover");
            WaitFor(() => list.Items.Count == 0);

            Add("echo");
            WaitFor(() => list.Items.Count == 1);
            Require(Row(0).Id == "echo", "Seleção individual da Alexa.");
            Click(window, "Selecionar dupla");
            WaitFor(() => list.Items.Count == 2);
            Require(Row(0).Id == "hdmi" && Row(1).Id == "echo", "Seleção simultânea.");

            Click(window, "Iniciar áudio");
            WaitFor(() => audio.Request.Running && Meter(0).Value == .5 && Meter(1).Value == .25);
            Require(window.LocalCommand(new("setMuted", "hdmi", 1, null)).Ok &&
                audio.Request.Setup.Outputs is [{ Muted: true }, { Muted: false }], "Mudo remoto deve afetar só a TV.");
            Require(window.LocalCommand(new("setMuted", "hdmi", 0, null)).Ok, "Retomar som da TV pelo celular.");
            Require(window.LocalCommand(new("setMode", null, null, "bluetooth")).Ok &&
                audio.Request.Setup.AudibleOutputs().Single().Id == "echo", "Priorizar Alexa pelo celular.");
            Require(window.LocalCommand(new("setMode", null, null, "together")).Ok &&
                audio.Request.Setup.AudibleOutputs().Count() == 2, "Retomar as duas saídas pelo celular.");
            var first = Row(0);
            int levelChanges = 0;
            first.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(OutputRow.Level)) levelChanges++; };
            audio.TvLevel = .75f;
            WaitFor(() => Meter(0).Value == .75);
            Require(levelChanges > 0 && Meter(1).Value == .25, "A alteração de Level deve atualizar apenas o cartão correspondente.");

            var delay = Descendants<Slider>(Card(0)).Single(item => AutomationProperties.GetName(item) == "Atraso em milissegundos");
            delay.SetCurrentValue(RangeBase.ValueProperty, 361d);
            WaitFor(() => audio.Request.Setup.Outputs is [{ DelayMs: 361 }, { DelayMs: 0 }]);
            var step = Descendants<ComboBox>(Card(0)).Single(item => AutomationProperties.GetName(item) == "Passo do ajuste");
            step.SetCurrentValue(Selector.SelectedValueProperty, .25m);
            Click(Card(0), "+");
            WaitFor(() => audio.Request.Setup.Outputs is [{ DelayMs: 361.25m }, { DelayMs: 0 }]);
            var entry = Descendants<TextBox>(Card(0)).Single(item => AutomationProperties.GetName(item) == "Valor exato em milissegundos");
            entry.SetCurrentValue(TextBox.TextProperty, "360,75");
            Click(Card(0), "Aplicar");
            WaitFor(() => audio.Request.Setup.Outputs is [{ DelayMs: 360.75m }, { DelayMs: 0 }]);
            audio.BluetoothActive = false;
            WaitFor(() => Row(1).Status.Contains("Desconectada") && audio.Request.Running);
            audio.BluetoothActive = true;
            WaitFor(() => Row(1).Status.Contains("Reproduzindo"));
            Require(audio.Request.Setup.Outputs[0].DelayMs == 360.75m, "A reconexão alterou o atraso da TV.");

            Require(window.LocalCommand(new("removeOutput", "echo", null, null)).Ok, "Remover a Alexa pelo celular.");
            WaitFor(() => list.Items.Count == 1 && audio.Request.Running);
            Require(window.LocalCommand(new("addOutput", "echo", null, null)).Ok, "Recolocar a Alexa pelo celular.");
            WaitFor(() => list.Items.Count == 2 && audio.Request.Running);
            Require(audio.Request.Setup.Outputs[0].DelayMs == 360.75m, "Recolocar a saída não recuperou a combinação.");

            Click(window, "Calibrar sincronia");
            WaitFor(() => audio.Request.Tone == ToneMode.Click);
            Click(window, "Encerrar e salvar");
            WaitFor(() => audio.Request.Tone == ToneMode.Off);
            Require(store.Load().Profiles.Any(profile => profile.Name.StartsWith("Calibração", StringComparison.Ordinal)),
                "A calibração não salvou um perfil.");
            Click(window, "Parar");
            Require(!audio.Request.Running, "A sessão deve parar.");

            void Add(string id)
            {
                picker.SetCurrentValue(Selector.SelectedValueProperty, id);
                Click(window, "+ Adicionar");
            }
            OutputRow Row(int index) => (OutputRow)list.Items[index];
            DependencyObject Card(int index)
            {
                window.UpdateLayout();
                return (DependencyObject)(list.ItemContainerGenerator.ContainerFromIndex(index)
                    ?? throw new InvalidOperationException($"O cartão {index} não foi criado."));
            }
            ProgressBar Meter(int index) => Descendants<ProgressBar>(Card(index)).Single();
        }
        finally { window.Close(); }
    }

    private static void Click(DependencyObject root, string name)
    {
        var button = Descendants<Button>(root).Single(item => Equals(item.Content, name));
        Require(button.IsEnabled, $"Botão desativado: {name}.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void WaitFor(Func<bool> condition)
    {
        if (condition()) return;
        var frame = new DispatcherFrame();
        var deadline = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        timer.Tick += (_, _) =>
        {
            if (condition() || deadline.ElapsedMilliseconds >= 3500) frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Require(condition(), "A interface não chegou ao estado esperado.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private sealed class AudioStub : IAudioEngine
    {
        public EngineRequest Request { get; private set; } = new(Setup.Empty, false, false, ToneMode.Off, 0);
        public bool BluetoothActive { get; set; } = true;
        public float TvLevel { get; set; } = .5f;
        public VideoMarker? Marker => null;
        public bool Responsive => false;
        public EngineState State
        {
            get
            {
                Endpoint[] inventory =
                [
                    new("hdmi", "TV", EndpointKind.Hdmi, true),
                    new("echo", "Alexa Echo Dot", EndpointKind.Bluetooth, BluetoothActive),
                    new("vb", "CABLE Input (VB-Audio Virtual Cable)", EndpointKind.Virtual, true)
                ];
                var outputs = Request.Setup.AudibleOutputs().Where(output => Request.Running
                    && inventory.Any(device => device.Id == output.Id && device.Active));
                var branches = outputs.ToDictionary(output => output.Id, output =>
                    new BranchState(new(true, output.Id == "hdmi" ? TvLevel : .25f, 0, 0, 48000), "Reproduzindo"));
                return new(inventory, branches, "Motor simulado", Request.Running, Request.Running, 48000, 0, false);
            }
        }

        public void Set(EngineRequest value) => Request = value;
        public void RetryOutputs() { }
        public void Refresh() { }
        public void Dispose() { }
    }
}
