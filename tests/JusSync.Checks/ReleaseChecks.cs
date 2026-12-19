using System.Xml.Linq;
using JusSync.Core;
using JusSync.Windows;

internal static class ReleaseChecks
{
    public static void Run()
    {
        AuditBindings(Path.Combine(AppContext.BaseDirectory, "Bindings"));
        CheckLevelNotifications();
        CheckOutputSelection();
        CheckRouteRestoration();
    }

    public static void AuditBindings(string directory)
    {
        var window = XDocument.Load(Path.Combine(directory, "MainWindow.xaml"));
        var app = XDocument.Load(Path.Combine(directory, "App.xaml"));
        var writable = new HashSet<string>(StringComparer.Ordinal) { "Delay", "Volume", "StepMs", "IsDropDownOpen" };
        var display = new HashSet<string>(StringComparer.Ordinal)
        {
            "Type", "Name", "Status", "StatusBrush", "DelayText", "DelayEntryText", "DelayEditable",
            "StepChoices", "ElementName=DelayEntry", "VolumeText", "Level", "MuteTitle", "ActualWidth"
        };
        int audited = 0;
        foreach (var attribute in window.Descendants().Concat(app.Descendants()).Attributes()
            .Where(attribute => attribute.Value.StartsWith("{Binding ", StringComparison.Ordinal)))
        {
            string path = attribute.Value[9..].Split(',', '}')[0].Trim();
            if (writable.Contains(path)) Require(attribute.Value.Contains("Mode=TwoWay"), $"O controle de {path} perdeu TwoWay.");
            else
            {
                Require(display.Contains(path), $"Binding novo sem classificação na auditoria: {path}.");
                Require(attribute.Value.Contains("Mode=OneWay") && !attribute.Value.Contains("Mode=OneWayToSource"),
                    $"A leitura de {path} deve usar OneWay explícito.");
            }
            audited++;
        }

        var meter = window.Descendants().Single(element => element.Name.LocalName == "ProgressBar");
        Require(meter.Attribute("Value")?.Value == "{Binding Level, Mode=OneWay}", "Regressão no binding do medidor.");
        Require(audited >= 14, "O arquivo XAML não contém a interface esperada.");
        Console.WriteLine($"OK · {audited} bindings explícitos auditados, medidor OneWay, sliders e abertura do combo TwoWay.");
    }

    private static void CheckLevelNotifications()
    {
        var controls = new List<ControlCommand>();
        var row = new OutputRow("hdmi", controls.Add);
        var state = new OutputState("hdmi", "TV", "HDMI", "Reproduzindo", 250, 80, false, false, .25, 0, 0, true, true);
        var levels = new List<double>();
        row.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(OutputRow.Level)) levels.Add(row.Level);
        };

        row.Apply(state, true);
        row.Apply(state, true);
        row.Apply(state with { Level = .75 }, true);
        row.Apply(state with { Level = double.NaN }, true);
        row.Apply(state with { Level = 1.2 }, true);
        Require(levels.SequenceEqual(new[] { .25, .75, 0, 1 }), "As notificações de Level não correspondem às mudanças.");
        Require(controls.Count == 0, "Exibir o estado de áudio emitiu um comando de edição.");
        row.Apply(state with { DelayMs = 250.25m }, true);
        Require(row.DelayEntryText == "250,25" && row.DelayText == "+250,25 ms" && controls.Count == 0,
            "A exibição do atraso fracionário deve usar vírgula e preservar o modo de leitura.");
        row.Delay = 251.25;
        row.Volume = 72;
        Require(controls is [{ Action: "setDelay", Value: 251.25m }, { Action: "setVolume", Value: 72 }],
            "Os controles editáveis perderam os comandos de atraso ou volume.");
        Console.WriteLine("OK · OutputRow real em teste de modelo. Nível atualiza por PropertyChanged, sem realimentar os sliders.");
    }

    private static void CheckOutputSelection()
    {
        Endpoint tv = new("hdmi", "TV da Sala", EndpointKind.Hdmi, true, "tv-container");
        Endpoint alexa = new("echo", "Echo Dot", EndpointKind.Bluetooth, true, "echo-container");
        Endpoint voice = new("hfp", "Echo Dot Hands-Free", EndpointKind.HandsFree, true, "echo-container");
        Endpoint cable = new("vb", "CABLE Input", EndpointKind.Virtual, true);
        Endpoint[] endpoints = [tv, alexa, voice, cable];
        var setup = Setup.Empty with { SourceId = cable.Id };

        Require(OutputSelection.CanCapture(setup, cable), "VB-CABLE ativo deve funcionar como origem.");
        Require(!OutputSelection.CanCapture(setup, cable with { Active = false }), "Origem desconectada foi aceita.");
        Require(!OutputSelection.CanCapture(setup, tv), "Origem física foi aceita no modo virtual.");
        Require(OutputSelection.Add(setup, endpoints, cable.Id).Next is null &&
            OutputSelection.Add(setup, endpoints, voice.Id).Next is null, "Saída virtual ou de chamadas foi aceita.");
        Require(OutputSelection.Pair(setup, [tv, alexa with { Active = false }, voice, cable]).Next is null,
            "A dupla aceitou um endpoint Bluetooth desconectado.");
        Require(OutputSelection.Pair(setup with { SourceId = tv.Id, InputMode = InputMode.Loopback }, endpoints).Next is null,
            "A dupla aceitou a própria origem como saída.");

        Setup television = OutputSelection.Add(setup, endpoints, tv.Id).Next!;
        Setup speaker = OutputSelection.Add(setup, endpoints, alexa.Id).Next!;
        Require(television.Outputs is [{ Kind: EndpointKind.Hdmi }] && speaker.Outputs is [{ Kind: EndpointKind.Bluetooth }],
            "Falha na seleção individual.");
        Require(OutputSelection.Add(television, endpoints, tv.Id).Next is null, "A TV pôde ser adicionada duas vezes.");

        Setup pair = OutputSelection.Pair(setup, endpoints).Next!;
        Require(pair.Outputs is [{ Id: "hdmi", DelayMs: 250 }, { Id: "echo", DelayMs: 0 }], "Par e delays iniciais divergentes.");
        var (adjusted, result) = OutputSelection.ApplyCommand(pair, new("adjustDelay", tv.Id, 1, null));
        Require(result.Ok && adjusted.Outputs is [{ DelayMs: 251 }, { DelayMs: 0 }], "O ajuste de 1 ms atingiu a saída errada.");
        Require(DelayAdjustment.TryParse("275,25", out var exact) && exact == 275.25m &&
            DelayAdjustment.TryParse("275.25", out var dotted) && exact == dotted &&
            !DelayAdjustment.TryParse("275,251", out _) && !DelayAdjustment.TryParse("2.100,25", out _) &&
            !DelayAdjustment.TryParse("2000,01", out _), "O campo de atraso aceitou formato ou faixa inválidos.");
        var coarse = OutputSelection.ApplyCommand(pair, new("adjustDelay", tv.Id, 25m, null)).Next;
        var fine = OutputSelection.ApplyCommand(coarse, new("adjustDelay", tv.Id, .25m, null)).Next;
        Require(fine.Outputs is [{ DelayMs: 275.25m }, { DelayMs: 0 }], "Os passos de 25 e 0,25 ms divergiram.");
        Require(DelayAdjustment.Adjust(0, -.25m) == 0 && DelayAdjustment.Adjust(1999.99m, decimal.MaxValue) == 2000,
            "Os passos precisam respeitar os limites sem estouro.");
        var (fixedSpeaker, setSpeaker) = OutputSelection.ApplyCommand(adjusted, new("setDelay", alexa.Id, 85, null));
        Require(setSpeaker.Ok && fixedSpeaker.Outputs is [{ DelayMs: 251 }, { DelayMs: 85 }],
            "O atraso da Alexa alterou a TV.");
        Require(!OutputSelection.ApplyCommand(fixedSpeaker, new("setDelay", "desconhecido", 55, null)).Result.Ok,
            "Comando destinado a uma saída desconhecida foi aceito.");
        var moved = tv with { Id = "hdmi-novo" };
        var replacement = OutputSelection.Add(fixedSpeaker, [moved, alexa, cable], moved.Id).Next!;
        Require(replacement.Outputs is [{ Id: "hdmi-novo", DelayMs: 251 }, { Id: "echo", DelayMs: 85 }],
            "A troca de ID perdeu o atraso configurado.");
        Require(OutputSelection.Replacement(television.Outputs[0], [moved, moved with { Id = "hdmi-ambíguo" }], null) is null,
            "A reatribuição ambígua foi aceita.");
        Console.WriteLine("OK · HDMI, Alexa e dupla, origem VB-CABLE, filtros de seleção, atrasos independentes e reconexão com troca de ID.");
    }

    private static void CheckRouteRestoration()
    {
        Endpoint tv = new("hdmi", "TV", EndpointKind.Hdmi, true);
        Endpoint speaker = new("speaker", "Alto-falantes", EndpointKind.Speakers, true);
        Endpoint cable = new("vb", "CABLE Input", EndpointKind.Virtual, true);
        Require(RouteRestoration.ShouldRestore(cable.Id, tv.Id, "VB"), "O padrão virtual do Jus Sync deve ser restaurado.");
        Require(!RouteRestoration.ShouldRestore(cable.Id, tv.Id, speaker.Id), "A seleção manual foi sobrescrita.");
        Require(!RouteRestoration.ShouldRestore(cable.Id, cable.Id, cable.Id), "Rota virtual configurada à mão entrou na restauração.");
        Require(RouteRestoration.Target(cable.Id, tv.Id, [tv, speaker, cable]) == tv.Id,
            "A saída ativa original deve ter prioridade.");
        Require(RouteRestoration.Target(cable.Id, tv.Id, [tv with { Active = false }, speaker, cable]) == speaker.Id,
            "Sem a TV, os alto-falantes ativos devem ser usados.");
        Require(RouteRestoration.Target(cable.Id, tv.Id, [cable]) is null,
            "Sem destino físico, o registro deve permanecer pendente.");
        Console.WriteLine("OK · Política de restauração, saída original, alternativa física e proteção da seleção manual.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
