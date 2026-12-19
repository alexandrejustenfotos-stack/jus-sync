namespace JusSync.Core;

public static class OutputSelection
{
    public const int Limit = 12;

    public static bool IsAvailableOutput(Endpoint endpoint) =>
        endpoint.Active && endpoint.Kind is not (EndpointKind.Virtual or EndpointKind.HandsFree);

    public static bool IsCandidate(Setup setup, Endpoint endpoint) =>
        IsAvailableOutput(endpoint) && !Same(setup.SourceId, endpoint.Id)
        && setup.Outputs.All(output => !Same(output.Id, endpoint.Id));

    public static bool CanCapture(Setup setup, Endpoint? source) =>
        source is { Active: true } && source.Kind != EndpointKind.HandsFree
        && (setup.InputMode == InputMode.Loopback || source.Kind == EndpointKind.Virtual)
        && setup.Outputs.All(output => !Same(output.Id, source.Id));

    public static bool HasOutput(Setup setup, Endpoint[] inventory) =>
        setup.AudibleOutputs().Any(output =>
            inventory.Any(endpoint => IsAvailableOutput(endpoint) && Same(endpoint.Id, output.Id)));

    public static ControlPanel Panel(Setup setup, Endpoint[] inventory, string version)
    {
        DeviceChoice Choice(Endpoint endpoint) => new(endpoint.Id, endpoint.Name, endpoint.TypeLabel);
        DeviceChoice[] sources = inventory.Where(endpoint => CanCapture(setup, endpoint)).Select(Choice).ToArray();
        var candidates = inventory.Where(endpoint => IsCandidate(setup, endpoint)).Select(Choice).ToArray();
        return new(version, setup.InputMode, setup.SourceId, sources, candidates,
            sources.Any(source => Same(setup.SourceId, source.Id)) && HasOutput(setup, inventory),
            Pair(setup, inventory).Next != null);
    }

    public static (Setup? Next, string Message) Add(Setup setup, Endpoint[] inventory, string? id)
    {
        var device = inventory.FirstOrDefault(endpoint => Same(endpoint.Id, id) && IsCandidate(setup, endpoint));
        if (device == null) return (null, "Conecte um dispositivo e selecione-o na lista.");

        var replaced = setup.Outputs.FirstOrDefault(output =>
            !inventory.Any(endpoint => endpoint.Active && Same(endpoint.Id, output.Id))
            && Same(Replacement(output, inventory, setup.SourceId)?.Id, device.Id));
        if (replaced != null)
        {
            var outputs = setup.Outputs.Select(output => output == replaced
                ? output with { Id = device.Id, Name = device.Name, Container = device.Container }
                : output).ToArray();
            return (setup with { Outputs = outputs }, "O ajuste foi recuperado para o novo ID da saída.");
        }

        if (setup.Outputs.Length >= Limit) return (null, $"O Jus Sync aceita até {Limit} saídas.");
        return (setup with { Outputs = [.. setup.Outputs, OutputSetting.From(device)] }, "");
    }

    public static (Setup? Next, string Message) Pair(Setup setup, Endpoint[] inventory)
    {
        Endpoint? Find(EndpointKind kind) => inventory.Where(endpoint => IsAvailableOutput(endpoint)
                && endpoint.Kind == kind && !Same(endpoint.Id, setup.SourceId))
            .OrderByDescending(endpoint => setup.Outputs.Any(output => Same(output.Id, endpoint.Id)))
            .FirstOrDefault();

        var tv = Find(EndpointKind.Hdmi);
        var bluetooth = Find(EndpointKind.Bluetooth);
        if (tv == null || bluetooth == null)
        {
            if (inventory.Any(endpoint => endpoint.Active && Same(endpoint.Id, setup.SourceId)
                && (tv == null && endpoint.Kind == EndpointKind.Hdmi
                    || bluetooth == null && endpoint.Kind == EndpointKind.Bluetooth)))
                return (null, "Selecione o cabo virtual ou uma terceira saída como origem antes de ativar a dupla.");

            return (null, "Conecte a TV por HDMI e a Alexa por Bluetooth ao notebook. Também é possível adicionar cada uma manualmente.");
        }

        var first = setup.Outputs.FirstOrDefault(output => Same(output.Id, tv.Id))
            ?? OutputSetting.From(tv) with { DelayMs = 250 };
        var second = setup.Outputs.FirstOrDefault(output => Same(output.Id, bluetooth.Id))
            ?? OutputSetting.From(bluetooth);
        return (setup with { Mode = ListeningMode.Together, Outputs = [first, second] },
            "Dupla selecionada. Use o teste de clique para conferir o atraso.");
    }

    public static Endpoint? Replacement(OutputSetting old, Endpoint[] inventory, string? sourceId)
    {
        if (string.IsNullOrEmpty(old.Container)) return null;
        var candidates = inventory.Where(endpoint => IsAvailableOutput(endpoint)
            && Same(endpoint.Container, old.Container) && endpoint.Kind == old.Kind
            && !Same(endpoint.Id, old.Id) && !Same(endpoint.Id, sourceId)).ToArray();
        if (candidates.Length == 1) return candidates[0];
        var named = candidates.Where(endpoint => Same(endpoint.Name, old.Name)).Take(2).ToArray();
        return named.Length == 1 ? named[0] : null;
    }

    public static (Setup Next, CommandResult Result) ApplyCommand(Setup setup, ControlCommand command)
    {
        var output = setup.Outputs.FirstOrDefault(item => Same(item.Id, command.Id));
        if (output == null) return (setup, new(false, "Saída não encontrada."));
        if ((command.Action is "setDelay" or "adjustDelay") && setup.Mode != ListeningMode.Together)
            return (setup, new(false, "Use a prioridade de sincronia entre saídas para ajustar o atraso."));
        if (command.Action != "toggleMute" && command.Value == null)
            return (setup, new(false, "Informe um valor."));

        OutputSetting? updated = command.Action switch
        {
            "setDelay" => output with { DelayMs = DelayAdjustment.Normalize(command.Value!.Value) },
            "adjustDelay" => output with { DelayMs = DelayAdjustment.Adjust(output.DelayMs, command.Value!.Value) },
            "setVolume" => output with { Volume = (int)Math.Round(Math.Clamp(command.Value!.Value, 0, 100)) },
            "setMuted" when command.Value is 0 or 1 => output with { Muted = command.Value == 1 },
            "setMuted" => null,
            "toggleMute" => output with { Muted = !output.Muted },
            _ => null
        };
        if (updated == null) return (setup, new(false, "Comando não reconhecido."));
        return (setup with { Outputs = setup.Outputs.Select(item => item == output ? updated : item).ToArray() }, new(true));
    }

    private static bool Same(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
