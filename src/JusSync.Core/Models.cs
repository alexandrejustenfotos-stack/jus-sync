using System.Text.Json;
using System.Text.Json.Serialization;

namespace JusSync.Core;

public enum InputMode { VirtualAudio, Loopback }
public enum ListeningMode { Together, TvPicture, Bluetooth, LowLatency }
public enum EndpointKind { Hdmi, Bluetooth, HandsFree, Virtual, Speakers, Other }
public enum ToneMode { Off, Click, Video }

public sealed record Endpoint(string Id, string Name, EndpointKind Kind, bool Active, string Container = "")
{
    public string TypeLabel => Kind switch
    {
        EndpointKind.Hdmi => "HDMI",
        EndpointKind.Bluetooth => "Bluetooth",
        EndpointKind.HandsFree => "Bluetooth · chamadas",
        EndpointKind.Virtual => "Áudio virtual",
        EndpointKind.Speakers => "Alto-falantes / fones",
        _ => "Áudio Windows"
    };
}

public sealed record OutputSetting(string Id, string Name, EndpointKind Kind, string Container,
    string Alias = "", decimal DelayMs = 0, int Volume = 80, bool Muted = false)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Name : Alias;
    public OutputSetting Clamped() => this with { DelayMs = DelayAdjustment.Normalize(DelayMs), Volume = Math.Clamp(Volume, 0, 100) };
    public static OutputSetting From(Endpoint endpoint) => new(endpoint.Id, endpoint.Name, endpoint.Kind, endpoint.Container);
}

public sealed record Setup(InputMode InputMode, string? SourceId, ListeningMode Mode, OutputSetting[] Outputs, bool ForceDefault)
{
    public static Setup Empty => new(InputMode.VirtualAudio, null, ListeningMode.Together, [], true);
    public string Combination => string.Join("|", Outputs.Select(output => output.Id).Order(StringComparer.OrdinalIgnoreCase));
    public IEnumerable<OutputSetting> AudibleOutputs()
    {
        if (Mode == ListeningMode.Together) return Outputs;
        OutputSetting? preferred = Mode switch
        {
            ListeningMode.TvPicture => Outputs.FirstOrDefault(o => o.Kind == EndpointKind.Hdmi),
            ListeningMode.Bluetooth => Outputs.FirstOrDefault(o => o.Kind == EndpointKind.Bluetooth),
            ListeningMode.LowLatency => Outputs.FirstOrDefault(o => o.Kind == EndpointKind.Hdmi)
                ?? Outputs.FirstOrDefault(o => o.Kind != EndpointKind.Bluetooth)
                ?? Outputs.FirstOrDefault(),
            _ => null
        };
        return preferred is null ? [] : new[] { preferred with { DelayMs = 0 } };
    }
}

public sealed record Profile(string Name, Setup Setup);
public sealed record Preferences(Setup Setup, Profile[] Profiles,
    Dictionary<string, OutputSetting[]> Combinations, bool StartOnSignIn = false, bool ConfirmRestore = false)
{
    public static Preferences Empty => new(Setup.Empty, [], new(StringComparer.OrdinalIgnoreCase));
}

public sealed record OutputState(string Id, string Name, string Type, string Status, decimal DelayMs, int Volume, bool Muted,
    bool Reference, double Level, int Underruns, double ClockPpm, bool Included, bool Active);
public sealed record DeviceChoice(string Id, string Name, string Type);
public sealed record ControlPanel(string Version, InputMode InputMode, string? SourceId, DeviceChoice[] Sources,
    DeviceChoice[] Candidates, bool CanStart, bool CanSelectPair);
public sealed record ControlState(string Host, string Status, bool Running, bool TestOnly, bool Calibrating, ToneMode Tone,
    ListeningMode Mode, OutputState[] Outputs, string[] Profiles, ControlPanel? Panel = null);
public sealed record ControlCommand(string? Action, string? Id, decimal? Value, string? Name);
public sealed record CommandResult(bool Ok, string? Error = null);
public static class Protocol
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
