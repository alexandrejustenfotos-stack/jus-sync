using JusSync.Core;
using JusSync.Windows.Platform;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace JusSync.Windows.Audio;

internal sealed record EngineRequest(Setup Setup, bool Running, bool TestOnly, ToneMode Tone, int Generation);
internal sealed record BranchState(RenderTelemetry Telemetry, string Status);
internal sealed record EngineState(Endpoint[] Endpoints, Dictionary<string, BranchState> Branches,
    string Status, bool Capturing, bool VirtualDefault, int InputRate, int CaptureGaps, bool BluetoothMic)
{
    public static EngineState Initial => new([], new(StringComparer.OrdinalIgnoreCase), "Áudio parado", false, false, 0, 0, false);
}

internal interface IAudioEngine : IDisposable
{
    EngineState State { get; }
    VideoMarker? Marker { get; }
    bool Responsive { get; }
    void Set(EngineRequest value);
    void RetryOutputs();
    void Refresh();
}

internal sealed class AudioEngine : IAudioEngine
{
    private EngineRequest request = new(Setup.Empty, false, false, ToneMode.Off, 0);
    private EngineState state = EngineState.Initial;
    private readonly AutoResetEvent wake = new(false);
    private readonly ManualResetEvent stop = new(false);
    private readonly Thread supervisor;
    private StreamRun? run;
    private int refresh = 1;
    private int retryOutputs;
    private int disposed;
    private long heartbeat = Environment.TickCount64;
    public EngineState State => Volatile.Read(ref state);
    public VideoMarker? Marker => Volatile.Read(ref run)?.Signal.Marker;
    public bool Responsive => Environment.TickCount64 - Volatile.Read(ref heartbeat) < 5000;

    public AudioEngine()
    {
        TestSignal.WarmUp();
        supervisor = new Thread(Supervise) { IsBackground = true, Name = "Jus Sync supervisor" };
        supervisor.SetApartmentState(ApartmentState.MTA);
        supervisor.Start();
    }

    public void Set(EngineRequest value)
    {
        Volatile.Write(ref request, value);
        Signal();
    }

    public void RetryOutputs()
    {
        Interlocked.Exchange(ref retryOutputs, 1);
        Refresh();
    }

    public void Refresh()
    {
        Interlocked.Exchange(ref refresh, 1);
        Signal();
    }

    private void Signal()
    {
        if (Volatile.Read(ref disposed) != 0) return;
        try { wake.Set(); }
        catch (ObjectDisposedException) when (Volatile.Read(ref disposed) != 0) { }
    }

    private void Supervise()
    {
        MMDeviceEnumerator? enumerator = null;
        EndpointNotifications? watcher = null;
        Endpoint[] endpoints = [], microphones = [];
        long nextScan = 0, nextMic = 0, nextCapture = 0, missingRouteSince = 0;
        int generation = -1;
        long nextRestore = 0, nextErrorLog = 0;
        bool ownsDefault = false, releasePending = false, autoFailed = false, mic = false, virtualDefault = false;
        string? routeError = null, captureError = null;
        var wait = new WaitHandle[] { stop, wake };
        try
        {
            while (WaitHandle.WaitAny(wait, 150) != 0)
            {
                var wanted = Volatile.Read(ref request);
                long now = Environment.TickCount64;
                try
                {
                    if (wanted.Generation != generation)
                    {
                        StopRun();
                        releasePending = WindowsRouting.HasLease;
                        nextRestore = now;
                        autoFailed = false;
                        routeError = null;
                        captureError = null;
                        missingRouteSince = 0;
                        nextCapture = 0;
                        generation = wanted.Generation;
                    }
                    if (!wanted.Running)
                    {
                        StopRun();
                        releasePending = WindowsRouting.HasLease;
                    }

                    // Release any tracked route even if reading the audio inventory fails.
                    if (releasePending && now >= nextRestore)
                    {
                        releasePending = !TryRestore();
                        ownsDefault = releasePending;
                        nextRestore = now + 1500;
                    }
                    else if (!WindowsRouting.HasLease) ownsDefault = false;

                    if (enumerator == null)
                    {
                        enumerator = new MMDeviceEnumerator();
                        watcher = new EndpointNotifications(Refresh);
                        int registered = enumerator.RegisterEndpointNotificationCallback(watcher);
                        if (registered != 0)
                        {
                            AppFiles.Log($"Notificações de áudio indisponíveis (0x{registered:X8}). Inventário periódico ativo.");
                            watcher = null;
                        }
                    }
                    if (Interlocked.Exchange(ref refresh, 0) != 0 || now >= nextScan)
                    {
                        var scanned = DeviceCatalog.Read(enumerator, DataFlow.Render, DeviceState.All);
                        if (!endpoints.SequenceEqual(scanned)) LogDeviceChanges(endpoints, scanned);
                        endpoints = scanned;
                        nextScan = now + 2800;
                        try { microphones = DeviceCatalog.Read(enumerator, DataFlow.Capture, DeviceState.Active); }
                        catch (System.Runtime.InteropServices.COMException ex) { AppFiles.Error("Ler microfones", ex); }
                        virtualDefault = wanted.Setup.SourceId != null && WindowsRouting.IsCurrent(wanted.Setup.SourceId);
                    }

                    if (!wanted.Running)
                    {
                        Volatile.Write(ref state, new(endpoints, new(StringComparer.OrdinalIgnoreCase),
                            releasePending ? "Áudio parado · restauração pendente" : "Áudio parado", false, virtualDefault, 0, 0, false));
                        Volatile.Write(ref heartbeat, Environment.TickCount64);
                        continue;
                    }

                    Endpoint? source = endpoints.FirstOrDefault(e => Same(e.Id, wanted.Setup.SourceId) && e.Active);
                    OutputSetting[] targets = wanted.Setup.AudibleOutputs().ToArray();
                    bool routeSafe = wanted.TestOnly || OutputSelection.CanCapture(wanted.Setup, source);
                    if (!routeSafe) StopRun();

                    if (routeSafe && run == null && now >= nextCapture)
                        Volatile.Write(ref run, new(wanted.TestOnly ? null : source!.Id, wanted.Tone));

                    Dictionary<string, BranchState> branchState = new(StringComparer.OrdinalIgnoreCase);
                    bool capturing = false;
                    if (run is { } live)
                    {
                        string? sourceFailure = live.Capture.Error;
                        long lastPacket = live.Capture.LastPacket;
                        bool stale = lastPacket > 0 ? now - lastPacket > 1700 : now - live.Capture.StartedAt > 2300;
                        if (sourceFailure != null || stale)
                        {
                            captureError = sourceFailure ?? "Sem pacotes de áudio da origem. Tentando recuperar…";
                            AppFiles.Log(captureError);
                            StopRun();
                            nextCapture = now + 1250;
                        }
                        else
                        {
                            live.SetTone(wanted.Tone);
                            bool retry = Interlocked.Exchange(ref retryOutputs, 0) != 0;
                            branchState = live.Update(targets, endpoints, wanted.Setup.Mode, retry);
                            capturing = lastPacket > 0;
                            if (capturing) captureError = null;
                        }
                    }

                    bool atLeastOneOutput = branchState.Values.Any(b => b.Telemetry.Playing);
                    bool routeHealthy = routeSafe && capturing && atLeastOneOutput;
                    if (!routeHealthy && missingRouteSince == 0) missingRouteSince = now;
                    if (routeHealthy) missingRouteSince = 0;
                    if (ownsDefault && !releasePending && missingRouteSince != 0 && now - missingRouteSince > 2800)
                    {
                        releasePending = true;
                        nextRestore = now;
                        Refresh();
                    }

                    if (routeHealthy && !wanted.TestOnly && wanted.Setup.InputMode == InputMode.VirtualAudio &&
                        wanted.Setup.ForceDefault && !ownsDefault && !releasePending && !autoFailed)
                    {
                        try
                        {
                            WindowsRouting.Acquire(source!.Id);
                            ownsDefault = WindowsRouting.HasLease;
                            virtualDefault = WindowsRouting.IsCurrent(source.Id);
                            // A manual default selection needs no repeated lease acquisition.
                            autoFailed = !ownsDefault;
                        }
                        catch (Exception ex)
                        {
                            AppFiles.Error("Troca automática da saída padrão", ex);
                            releasePending = WindowsRouting.HasLease;
                            autoFailed = true;
                            routeError = "Selecione a entrada virtual como saída padrão nas configurações de som.";
                        }
                    }

                    if (now >= nextMic)
                    {
                        mic = MicrophoneActive(enumerator, wanted.Setup.Outputs, microphones);
                        nextMic = now + 1300;
                    }

                    string headline = !routeSafe ? "Origem indisponível. Aguardando conexão."
                        : captureError ?? (!atLeastOneOutput ? "Aguardando saída de áudio…"
                            : routeError ?? (wanted.TestOnly ? "Teste local de áudio"
                                : wanted.Setup.InputMode == InputMode.VirtualAudio && !virtualDefault
                                    ? "Entrada aberta. Selecione o dispositivo virtual no Windows."
                                    : capturing ? "Áudio do Windows ativo" : "Iniciando captura…"));
                    if (mic) headline += " · Microfone Bluetooth em uso";
                    Volatile.Write(ref state, new(endpoints, branchState, headline, capturing, virtualDefault,
                        run?.Capture.Rate ?? 0, run?.Capture.Gaps ?? 0, mic));
                    Volatile.Write(ref heartbeat, Environment.TickCount64);
                }
                catch (Exception ex)
                {
                    if (now >= nextErrorLog)
                    {
                        AppFiles.Error("Monitor de áudio", ex);
                        nextErrorLog = now + 3000;
                    }
                    Volatile.Write(ref state, State with { Endpoints = endpoints, Status = $"Áudio indisponível ({ex.HResult:X8}). Tentando recuperar…" });
                    nextScan = now + 600;
                }
            }
        }
        finally
        {
            if (ownsDefault || WindowsRouting.HasLease) _ = TryRestore();
            StopRun();
            try
            {
                if (watcher != null) enumerator?.UnregisterEndpointNotificationCallback(watcher);
            }
            catch (Exception ex) { AppFiles.Error("Cancelar notificações de dispositivos", ex); }
            finally
            {
                try { enumerator?.Dispose(); }
                catch (Exception ex) { AppFiles.Error("Fechar inventário de áudio", ex); }
            }
        }
    }

    private void StopRun()
    {
        var previous = Interlocked.Exchange(ref run, null);
        try { previous?.Dispose(); }
        catch (Exception ex) { AppFiles.Error("Fechar sessão WASAPI", ex); }
    }

    private static void LogDeviceChanges(Endpoint[] previous, Endpoint[] current)
    {
        foreach (var endpoint in current)
        {
            var before = previous.FirstOrDefault(device => Same(device.Id, endpoint.Id));
            if (before != endpoint)
                AppFiles.Log($"Saída {endpoint.Kind} · {endpoint.Name} · {(endpoint.Active ? "ativa" : "indisponível")}.");
        }
        foreach (var endpoint in previous.Where(device => !current.Any(item => Same(item.Id, device.Id))))
            AppFiles.Log($"Saída removida · {endpoint.Kind} {endpoint.Name}.");
    }

    private static bool MicrophoneActive(MMDeviceEnumerator enumerator, OutputSetting[] outputs, Endpoint[] microphones)
    {
        var bluetooth = outputs.Where(o => o.Kind == EndpointKind.Bluetooth).ToArray();
        if (bluetooth.Length == 0) return false;
        foreach (var candidate in microphones.Where(m => m.Kind is EndpointKind.Bluetooth or EndpointKind.HandsFree ||
            bluetooth.Any(o => !string.IsNullOrEmpty(m.Container) && Same(m.Container, o.Container))))
        {
            try
            {
                using var device = enumerator.GetDevice(candidate.Id);
                var sessions = device.AudioSessionManager.Sessions;
                for (int index = 0; index < sessions.Count; index++)
                {
                    using var session = sessions[index];
                    if (session.State == AudioSessionState.AudioSessionStateActive) return true;
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
        }
        return false;
    }

    private static bool Same(string? left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);

    private static bool TryRestore()
    {
        try { return WindowsRouting.Restore(); }
        catch (Exception ex) { AppFiles.Error("Restauração pendente da rota de áudio", ex); return false; }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        if (supervisor.Join(3600))
        {
            wake.Dispose();
            stop.Dispose();
        }
        else AppFiles.Log("O mecanismo de áudio excedeu o prazo de encerramento.");
    }

    private sealed class StreamRun : IDisposable
    {
        private readonly Dictionary<string, Branch> branches = new(StringComparer.OrdinalIgnoreCase);
        private Branch[] destinations = [];
        private long nextFrame;
        private int tone;
        public CaptureStream Capture { get; }
        public TestSignal Signal { get; } = new();

        public StreamRun(string? source, ToneMode mode)
        {
            tone = (int)mode;
            Capture = new CaptureStream(source, Publish);
        }

        public void SetTone(ToneMode mode) => Volatile.Write(ref tone, (int)mode);

        private void Publish(float[] audio, int frames, int rate, long stamp)
        {
            var block = audio.AsSpan(0, frames * 2);
            Signal.Mix(block, rate, (ToneMode)Volatile.Read(ref tone), stamp);
            long start = nextFrame;
            nextFrame += frames;
            foreach (Branch output in Volatile.Read(ref destinations))
                output.Ring.Write(block, start, stamp);
        }

        public Dictionary<string, BranchState> Update(OutputSetting[] outputs, Endpoint[] endpoints,
            ListeningMode mode, bool retry)
        {
            int rate = Capture.Rate;
            var state = new Dictionary<string, BranchState>(StringComparer.OrdinalIgnoreCase);
            if (rate == 0) return state;

            bool changed = false;
            foreach (string id in branches.Keys.Where(id => !outputs.Any(o => Same(o.Id, id))).ToArray())
            {
                branches.Remove(id, out var old);
                old?.Player?.Dispose();
                changed = true;
            }

            foreach (var output in outputs)
            {
                if (branches.ContainsKey(output.Id)) continue;
                branches.Add(output.Id, new Branch(new FrameRing(rate * 4)));
                changed = true;
            }
            if (changed) Volatile.Write(ref destinations, branches.Values.ToArray());

            foreach (var output in outputs)
            {
                bool available = endpoints.Any(e => Same(e.Id, output.Id) && OutputSelection.IsAvailableOutput(e));
                var branch = branches[output.Id];
                if (retry || available && !branch.WasAvailable) branch.RetryAt = 0;
                branch.WasAvailable = available;

                long now = Environment.TickCount64;
                if (branch.Retiring?.IsAlive == false) branch.Retiring = null;
                if (branch.Player is { } player)
                {
                    string? error = player.Telemetry.Error;
                    if (error == null && now - player.LastProgress > 3000)
                        error = "O fluxo de reprodução deixou de avançar.";
                    if (!available || retry || error != null)
                    {
                        if (error != null && error != branch.LastError)
                            AppFiles.Log($"Saída {output.Name} · {error}.");
                        player.Dispose();
                        branch.Retiring = player.IsAlive ? player : null;
                        branch.Player = null;
                        branch.RetryAt = retry ? 0 : now + (available ? 1000 : 300);
                        branch.LastError = available ? error : null;
                    }
                }

                var settings = new RenderParams((double)output.DelayMs, output.Muted ? 0 : output.Volume / 100f,
                    mode == ListeningMode.LowLatency ? 42 : mode == ListeningMode.TvPicture ? 56 : 82);
                if (branch.Player == null && branch.Retiring == null && available && now >= branch.RetryAt)
                {
                    try { branch.Player = new RenderStream(output.Id, branch.Ring, rate, settings); }
                    catch (Exception ex)
                    {
                        branch.LastError = $"Inicialização WASAPI (0x{ex.HResult:X8})";
                        branch.RetryAt = now + 1500;
                        AppFiles.Error($"Abrir saída {output.Name}", ex);
                    }
                }
                else if (branch.Previous != settings)
                    branch.Player?.Configure(settings);
                branch.Previous = settings;

                var ready = branch.Player?.Telemetry ?? new RenderTelemetry(false, 0, 0, 0, 0, branch.LastError);
                if (ready.Playing) branch.LastError = null;
                if (ready.Underruns > branch.LastUnderruns) branch.UnstableUntil = now + 2500;
                branch.LastUnderruns = ready.Underruns;
                string label = !available ? "Desconectada" :
                    ready.Error != null || branch.Retiring != null ? "Tentando reconectar" :
                    !ready.Playing ? "Conectando" :
                    ready.Rate <= 32000 && output.Kind == EndpointKind.Bluetooth ? "Bluetooth · taxa reduzida" :
                    now < branch.UnstableUntil ? "Instabilidade no áudio" : "Reproduzindo";
                state[output.Id] = new(ready, label);
            }

            return state;
        }

        public void Dispose()
        {
            Capture.Dispose();
            foreach (var branch in branches.Values) branch.Player?.Dispose();
            branches.Clear();
            Volatile.Write(ref destinations, []);
        }

        private sealed class Branch(FrameRing ring)
        {
            public FrameRing Ring { get; } = ring;
            public RenderStream? Player { get; set; }
            public RenderStream? Retiring { get; set; }
            public RenderParams? Previous { get; set; }
            public long RetryAt { get; set; }
            public bool WasAvailable { get; set; }
            public string? LastError { get; set; }
            public int LastUnderruns { get; set; }
            public long UnstableUntil { get; set; }
        }
    }
}
