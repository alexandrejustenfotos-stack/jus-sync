using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using JusSync.Core;
using JusSync.Remote;
using Microsoft.AspNetCore.WebUtilities;

if (args.Contains("--browser-fixture"))
{
    await BrowserFixture();
    return;
}

if (args is ["--audit-xaml", var directory])
{
    ReleaseChecks.AuditBindings(directory);
    return;
}

ReleaseChecks.Run();
await CheckRemote();
CheckDelay();
CheckSubsampleDelay();
CheckDrift();
CheckStorage();
Console.WriteLine("OK · rede, horário de pareamento, controle, dois delays, drift, perfis e backup.");

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static ControlState State(decimal delay) => new("Notebook de Teste", "Áudio do Windows ativo", true, false, false,
    ToneMode.Off, ListeningMode.Together,
    [
        new("hdmi", "TV da Sala", "HDMI", "Reproduzindo", delay, 80, false, false, .45, 0, 40, true, true),
        new("bta2dp", "Alexa Echo Dot", "Bluetooth", "Reproduzindo", 0, 65, false, true, .32, 0, -35, true, true)
    ], []);

static LocalAddress Loopback() => new(IPAddress.Loopback, 8, Guid.Empty, Guid.Empty);

static async Task CheckRemote()
{
    decimal delay = 250;
    bool allowed = true;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
    using var client = new HttpClient();
    var clock = new Clock();
    await using var server = new RemoteHost(Loopback(), () => allowed, () => State(delay), (command, token) =>
    {
        token.ThrowIfCancellationRequested();
        Assert(command.Id == "hdmi", "Comando encaminhado à saída errada.");
        if (command.Action != "adjustDelay") return Task.FromResult(new CommandResult(false, "Comando inválido"));
        delay = DelayAdjustment.Adjust(delay, command.Value!.Value);
        return Task.FromResult(new CommandResult(true));
    }, clock);
    await server.StartAsync(true);
    InvitationInfo invite = server.Invite();

    using var response = await client.GetAsync(invite.Address, timeout.Token);
    Assert(response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync()).Contains("Parear celular"),
        "Página mobile não foi servida.");
    string policies = response.Headers.GetValues("Content-Security-Policy").Single();
    Assert(policies.Contains("frame-ancestors 'none'") && policies.Contains("ws://"), "Política da página ausente.");
    using var identification = await client.GetFromJsonAsync<JsonDocument>(invite.Address + "/connection", timeout.Token);
    Assert(identification?.RootElement.GetProperty("protocol").GetInt32() == 2, "Android não conseguiu identificar a versão do servidor.");
    using var unauthorized = await client.GetAsync(invite.Address + "/state", timeout.Token);
    Assert(unauthorized.StatusCode == HttpStatusCode.Unauthorized, "Estado remoto disponível sem pareamento.");

    async Task<HttpResponseMessage> HttpCommand(string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, invite.Address + "/command");
        request.Headers.Add("Origin", origin);
        request.Content = JsonContent.Create(new { action = "adjustDelay", id = "hdmi", value = .25m });
        return await client.SendAsync(request, timeout.Token);
    }

    using var unauthorizedCommand = await HttpCommand(invite.Address);
    Assert(unauthorizedCommand.StatusCode == HttpStatusCode.Unauthorized, "Comando HTTP disponível sem pareamento.");

    var query = QueryHelpers.ParseQuery("?" + new Uri(invite.Link).Fragment[1..]);
    async Task<HttpResponseMessage> Pair(string code, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, invite.Address + "/pair");
        request.Headers.Add("Origin", origin);
        request.Content = JsonContent.Create(new { session = query["sid"].ToString(), token = query["token"].ToString(), pin = code, name = "Galaxy de Teste" });
        return await client.SendAsync(request, timeout.Token);
    }
    using var wrongOrigin = await Pair(invite.Pin, "http://localhost");
    Assert(wrongOrigin.StatusCode == HttpStatusCode.Forbidden, "Pareamento deve validar a origem.");
    string wrongPin = invite.Pin == "000000" ? "111111" : "000000";
    using var denied = await Pair(wrongPin, invite.Address);
    Assert(denied.StatusCode == HttpStatusCode.Forbidden, "Pareamento deve validar PIN.");

    Uri ws = new(invite.Address.Replace("http://", "ws://") + "/ws");
    using var unauthenticated = new ClientWebSocket();
    unauthenticated.Options.SetRequestHeader("Origin", invite.Address);
    await DeniedSocket(unauthenticated, ws, timeout.Token);

    using var paired = await Pair(invite.Pin, invite.Address);
    Assert(paired.IsSuccessStatusCode, "PIN e convite válidos não foram aceitos.");
    string cookie = paired.Headers.GetValues("Set-Cookie").Single();
    Assert(cookie.Contains("httponly") && cookie.Contains("samesite=strict"), "Cookie sem proteção esperada.");
    using var reused = await Pair(invite.Pin, invite.Address);
    Assert(reused.StatusCode == HttpStatusCode.Forbidden, "Convite consumido pôde ser repetido.");
    using var socket = new ClientWebSocket();
    socket.Options.SetRequestHeader("Origin", invite.Address);
    socket.Options.SetRequestHeader("Cookie", cookie[..cookie.IndexOf(';')]);
    await socket.ConnectAsync(ws, timeout.Token);
    using var initial = await Message(socket, timeout.Token);
    Assert(initial.RootElement.GetProperty("state").GetProperty("outputs")[0].GetProperty("delayMs").GetDecimal() == 250,
        "Estado inicial inconsistente.");
    var command = Encoding.UTF8.GetBytes("""{"action":"adjustDelay","id":"hdmi","value":25.25}""");
    await socket.SendAsync(command, WebSocketMessageType.Text, true, timeout.Token);
    using var ack = await Message(socket, timeout.Token);
    Assert(ack.RootElement.GetProperty("result").GetProperty("ok").GetBoolean(), "Comando não confirmado pelo servidor.");
    using var output = await Message(socket, timeout.Token);
    Assert(output.RootElement.GetProperty("state").GetProperty("outputs")[0].GetProperty("delayMs").GetDecimal() == 275.25m,
        "Estado atualizado não chegou ao celular por WebSocket.");
    Assert(server.Phones is [{ Connected: true, Name: "Galaxy de Teste" }], "Lista de celulares não reflete conexão.");
    using var invalidOrigin = await HttpCommand("http://localhost");
    Assert(invalidOrigin.StatusCode == HttpStatusCode.Forbidden, "Comando HTTP aceito de outra origem.");
    using var alternative = await HttpCommand(invite.Address);
    using var alternativeState = await alternative.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token);
    Assert(alternative.IsSuccessStatusCode && alternativeState?.RootElement.GetProperty("state")
        .GetProperty("outputs")[0].GetProperty("delayMs").GetDecimal() == 275.50m, "Comando HTTP sem efeito.");
    server.Revoke(server.Phones[0].Id);
    Assert(server.Phones.Length == 0, "A sessão revogada continuou pareada.");
    using var revoked = new ClientWebSocket();
    revoked.Options.SetRequestHeader("Origin", invite.Address);
    revoked.Options.SetRequestHeader("Cookie", cookie[..cookie.IndexOf(';')]);
    await DeniedSocket(revoked, ws, timeout.Token);
    using var revokedCommand = await HttpCommand(invite.Address);
    Assert(revokedCommand.StatusCode == HttpStatusCode.Unauthorized, "Sessão revogada executou comando HTTP.");

    invite = server.Invite();
    query = QueryHelpers.ParseQuery("?" + new Uri(invite.Link).Fragment[1..]);
    clock.Advance(TimeSpan.FromMinutes(6));
    using var expired = await Pair(invite.Pin, invite.Address);
    Assert(expired.StatusCode == HttpStatusCode.Forbidden, "O PIN expirado continuou válido.");
    allowed = false;
    for (int i = 0; i < 30 && server.Valid; i++) await Task.Delay(100, timeout.Token);
    Assert(!server.Valid, "O servidor permaneceu ativo depois da mudança de rede.");
    Assert(LocalAddress.IsPrivate(IPAddress.Parse("192.168.20.5")) &&
           !LocalAddress.IsPrivate(IPAddress.Parse("8.8.8.8")) &&
           !new LocalAddress(IPAddress.Parse("192.168.20.5"), 24, Guid.Empty, Guid.Empty)
               .InSubnet(IPAddress.Parse("192.168.21.10")), "Filtro de sub-rede incorreto.");
    Console.WriteLine("OK · Kestrel real, PIN/token, autenticação, revogação, expiração, WebSocket e rota HTTP alternativa.");
}

static async Task DeniedSocket(ClientWebSocket socket, Uri url, CancellationToken token)
{
    try { await socket.ConnectAsync(url, token); }
    catch (WebSocketException) { return; }
    throw new InvalidOperationException("Conexão sem sessão válida foi aceita.");
}

static async Task<JsonDocument> Message(ClientWebSocket socket, CancellationToken token)
{
    var buffer = new byte[8192];
    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
    if (part.MessageType != WebSocketMessageType.Text || !part.EndOfMessage)
        throw new InvalidOperationException("Mensagem do servidor inválida.");
    return JsonDocument.Parse(buffer.AsMemory(0, part.Count));
}

static void CheckDelay()
{
    const int rate = 48_000, block = 480;
    var immediate = new AdaptiveRenderer(rate, rate);
    var delayed = new AdaptiveRenderer(rate, rate);
    var maximum = new AdaptiveRenderer(rate, rate);
    var primaryRing = new FrameRing(rate * 4);
    var secondaryRing = new FrameRing(rate * 4);
    var maxRing = new FrameRing(rate * 4);
    var input = new float[block * 2];
    var primary = new float[block * 2];
    var secondary = new float[block * 2];
    var largest = new float[block * 2];
    var peaks = new int[3];
    var maxima = new float[3];
    for (int i = 0; i < 300; i++)
    {
        int start = i * block;
        long qpc = 10_000_000L + (i + 1) * 100_000L;
        Array.Clear(input);
        if (i == 25) input[0] = input[1] = .8f;
        primaryRing.Write(input, start, qpc);
        secondaryRing.Write(input, start, qpc);
        maxRing.Write(input, start, qpc);
        immediate.Render(primaryRing, primary, qpc, 0, 82, 0, 1, 0);
        delayed.Render(secondaryRing, secondary, qpc, 0, 82, 251.25, .5f, 0);
        maximum.Render(maxRing, largest, qpc, 0, 82, 2000, .25f, 0);
        float[][] samples = [primary, secondary, largest];
        for (int branch = 0; branch < samples.Length; branch++)
        {
            for (int j = 0; j < block; j++)
            {
                float sample = Math.Abs(samples[branch][j * 2]);
                if (sample <= maxima[branch]) continue;
                maxima[branch] = sample;
                peaks[branch] = start + j;
            }
        }
    }
    Assert(peaks[1] - peaks[0] == 12060 && peaks[2] - peaks[0] == rate * 2,
        $"Atrasos medidos incorretos {string.Join(", ", peaks)}.");
    Assert(maxima[0] > .7f && Math.Abs(maxima[0] / 2 - maxima[1]) < .0001 &&
           Math.Abs(maxima[0] / 4 - maxima[2]) < .0001, "Volume não é independente.");

    float previous = 0, maxJump = 0;
    for (int i = 300; i < 410; i++)
    {
        int start = i * block;
        long qpc = 10_000_000L + (i + 1) * 100_000L;
        for (int j = 0; j < block; j++)
            input[j * 2] = input[j * 2 + 1] = (float)(.5 * Math.Sin((start + j) * 333 * Math.Tau / rate));
        secondaryRing.Write(input, start, qpc);
        delayed.Render(secondaryRing, secondary, qpc, 0, 82, i < 350 ? 251.25 : i < 355 ? 119.10 : 120.01, 1, 0);
        for (int j = 0; j < block; j++)
        {
            maxJump = Math.Max(maxJump, Math.Abs(secondary[j * 2] - previous));
            previous = secondary[j * 2];
        }
    }
    Assert(maxJump < .08 && delayed.Underruns == 0, "Mudança de delay gerou salto ou falta de áudio na simulação.");
    Console.WriteLine("OK · 0, 251,25 e 2.000 ms medidos em amostras, ganhos independentes e troca ao vivo.");
}

static void CheckSubsampleDelay()
{
    const int rate = 48_000;
    const long stamp = 10_000_000;
    var ring = new FrameRing(rate);
    var reference = new AdaptiveRenderer(rate, rate);
    var fine = new AdaptiveRenderer(rate, rate);
    var source = new float[rate];
    for (int frame = 0; frame < source.Length / 2; frame++)
        source[frame * 2] = source[frame * 2 + 1] = (float)(.7 * Math.Sin(frame * 3000 * Math.Tau / rate));
    ring.Write(source, 0, stamp);
    var plain = new float[960];
    var shifted = new float[960];
    reference.Render(ring, plain, stamp, 0, 82, 250, 1, 0);
    fine.Render(ring, shifted, stamp, 0, 82, 250.01, 1, 0);
    Assert(Math.Abs(reference.ReadPosition - fine.ReadPosition - .48) < 1e-7 &&
           plain.Zip(shifted).Any(samples => Math.Abs(samples.First - samples.Second) > .1),
        "O centésimo de milissegundo precisa deslocar o cursor e alterar as amostras interpoladas.");
    Console.WriteLine("OK · 0,01 ms resulta em 0,48 amostra a 48 kHz e altera o áudio renderizado.");
}

static void CheckDrift()
{
    const int inputRate = 8000, outputRate = 11025, block = 110, padding = 210;
    const double sourcePpm = -240, outputPpm = 340;
    double actualInput = inputRate * (1 + sourcePpm * 1e-6), actualOutput = outputRate * (1 + outputPpm * 1e-6);
    var ring = new FrameRing(inputRate * 4);
    var output = new float[block * 2];
    var voice = new float[160];
    var algorithm = new AdaptiveRenderer(inputRate, outputRate);
    var clock = new DeviceClock();
    long head = 0;
    double maxError = 0;
    for (int turn = 0; turn < 18200; turn++)
    {
        double seconds = (double)turn * block / actualOutput;
        long now = 10_000_000 + (long)Math.Round(seconds * 10_000_000);
        while (head + 80 <= seconds * actualInput)
        {
            for (int j = 0; j < 80; j++)
                voice[j * 2] = voice[j * 2 + 1] = (float)(.22 * Math.Sin((head + j) * Math.Tau * 231 / inputRate));
            long stamp = 10_000_000 + (long)Math.Round((head + 80) / actualInput * 10_000_000);
            ring.Write(voice, head, stamp);
            head += 80;
        }
        clock.Observe((ulong)(turn * block), (ulong)now, outputRate);
        algorithm.Render(ring, output, now, padding, 82, 250, 1, clock.Ppm);
        if (seconds > 35)
        {
            double desired = seconds * actualInput - (82 + 250) * inputRate / 1000.0
                + (padding + block) * actualInput / actualOutput;
            maxError = Math.Max(maxError, Math.Abs(desired - algorithm.ReadPosition));
        }
    }
    Assert(Math.Abs(clock.Ppm - outputPpm) < 8, $"Leitura de clock divergente: {clock.Ppm:F2} ppm.");
    Assert(maxError < inputRate * .008 && algorithm.Underruns == 0, $"Deriva acumulada divergente: {maxError:F2} amostras.");
    Console.WriteLine($"OK · ~3 min simulados, 8 → 11,025 kHz, relógios –240/+340 ppm, erro máx. após estabilizar {maxError / inputRate * 1000:F2} ms.");
}

static void CheckStorage()
{
    string temp = Path.Combine(Path.GetTempPath(), "jussync-" + Guid.NewGuid().ToString("N"));
    string path = Path.Combine(temp, "prefs.json");
    try
    {
        var store = new SettingsStore(path);
        var settings = new[]
        {
            new OutputSetting("tv", "TV", EndpointKind.Hdmi, "hdmi", DelayMs: 251),
            new OutputSetting("bt", "Echo", EndpointKind.Bluetooth, "bt", Volume: 65)
        };
        var config = Setup.Empty with { Outputs = settings };
        var profiles = new[] { new Profile("Filmes", config) };
        store.Save(Preferences.Empty with { Setup = config, Profiles = profiles });
        var existing = store.Load();
        Assert(existing.Profiles.Single().Setup.Outputs[0].DelayMs == 251, "Atraso inteiro de versão anterior não carregou.");
        settings = [settings[0] with { DelayMs = 251.25m }, settings[1]];
        config = config with { Outputs = settings };
        profiles = [new Profile("Filmes", config)];
        store.Save(Preferences.Empty with { Setup = config, Profiles = profiles });
        store.Save(Preferences.Empty with { Setup = config with { Mode = ListeningMode.Bluetooth }, Profiles = profiles });
        Assert(store.Load().Setup.AudibleOutputs().Single().Id == "bt", "O modo Bluetooth não foi persistido.");
        File.WriteAllText(path, "{");
        var recovered = store.Load();
        Assert(recovered.Profiles.Single().Setup.Outputs[0].DelayMs == 251.25m, "O backup perdeu a fração do atraso.");
        Assert(recovered.Setup.Combination == "bt|tv", "Chave de combinação instável.");
    }
    finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
}

static async Task BrowserFixture()
{
    Endpoint[] devices =
    [
        new("hdmi", "TV da Sala", EndpointKind.Hdmi, true),
        new("bta2dp", "Alexa Echo Dot", EndpointKind.Bluetooth, true),
        new("usb", "Caixa USB", EndpointKind.Speakers, true),
        new("vb", "CABLE Input", EndpointKind.Virtual, true)
    ];
    var setup = OutputSelection.Pair(Setup.Empty with { SourceId = "vb" }, devices).Next!;
    bool calibration = false, running = false;
    string[] profiles = [];
    ControlState Read()
    {
        var included = setup.AudibleOutputs().Select(output => output.Id).ToHashSet();
        var outputs = setup.Outputs.Select(output =>
        {
            var endpoint = devices.Single(device => device.Id == output.Id);
            bool audible = included.Contains(output.Id);
            string status = !endpoint.Active ? "Desconectada" : !audible ? "Em espera" : running ? "Reproduzindo" : "Conectada";
            return new OutputState(output.Id, output.DisplayName, endpoint.TypeLabel, status, output.DelayMs,
                output.Volume, output.Muted, false, 0, 0, 0, audible, endpoint.Active);
        }).ToArray();
        return new("Notebook de Teste", running ? "Áudio do Windows ativo" : "Áudio parado",
            running, false, calibration, calibration ? ToneMode.Click : ToneMode.Off, setup.Mode, outputs,
            profiles, OutputSelection.Panel(setup, devices, "1.2.0"));
    }

    await using var server = new RemoteHost(Loopback(), () => true, Read, (command, _) =>
    {
        if (command.Action is "adjustDelay" or "setDelay" or "setVolume" or "setMuted")
        {
            (setup, var result) = OutputSelection.ApplyCommand(setup, command);
            return Task.FromResult(result);
        }
        switch (command.Action)
        {
            case "start": running = true; break;
            case "setMode": setup = setup with
                { Mode = command.Name == "bluetooth" ? ListeningMode.Bluetooth : ListeningMode.Together }; break;
            case "addOutput": setup = OutputSelection.Add(setup, devices, command.Id).Next!; break;
            case "selectPair": setup = OutputSelection.Pair(setup, devices).Next!; break;
            case "removeOutput": setup = setup with { Outputs = setup.Outputs.Where(o => o.Id != command.Id).ToArray() }; break;
            case "calibrate": calibration = true; break;
            case "finishCalibration": calibration = false; break;
            case "saveProfile": profiles = [command.Name!]; break;
            case "stop": running = false; break;
            default: return Task.FromResult(new CommandResult(false, "Comando de teste desconhecido."));
        }
        return Task.FromResult(new CommandResult(true));
    });
    await server.StartAsync(true);
    var invitation = server.Invite();
    Console.WriteLine(JsonSerializer.Serialize(invitation, Protocol.Json));
    _ = Console.ReadLine();
}

sealed class Clock : TimeProvider
{
    private DateTimeOffset time = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => time;
    public void Advance(TimeSpan span) => time += span;
}
