using System.Text.Json;

namespace JusSync.Core;

public sealed class SettingsStore(string path)
{
    public Preferences Load()
    {
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(candidate), Protocol.Json);
                if (saved?.Setup?.Outputs == null || saved.Profiles == null || saved.Combinations == null) continue;
                return saved with
                {
                    Setup = Normalize(saved.Setup),
                    Profiles = saved.Profiles.Where(profile => profile?.Setup?.Outputs != null
                        && !string.IsNullOrWhiteSpace(profile.Name)).Take(48)
                        .Select(profile => profile with { Setup = Normalize(profile.Setup) }).ToArray(),
                    Combinations = new Dictionary<string, OutputSetting[]>(saved.Combinations
                        .Where(entry => entry.Value != null)
                        .GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Take(96)
                        .Select(group => KeyValuePair.Create(group.Key, NormalizeOutputs(group.Last().Value))), StringComparer.OrdinalIgnoreCase)
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return Preferences.Empty;
    }

    public void Save(Preferences preferences)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, Protocol.Json));
        if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
        else File.Move(temporary, path);
    }

    public static Setup Normalize(Setup setup) => setup with
    {
        InputMode = Enum.IsDefined(setup.InputMode) ? setup.InputMode : InputMode.VirtualAudio,
        Mode = Enum.IsDefined(setup.Mode) ? setup.Mode : ListeningMode.Together,
        Outputs = NormalizeOutputs(setup.Outputs)
    };

    private static OutputSetting[] NormalizeOutputs(OutputSetting[] outputs) =>
        outputs.Where(output => output is not null
                && !string.IsNullOrWhiteSpace(output.Id)
                && output.Kind is not (EndpointKind.HandsFree or EndpointKind.Virtual))
            .DistinctBy(output => output.Id, StringComparer.OrdinalIgnoreCase)
            .Take(OutputSelection.Limit).Select(output => output.Clamped()).ToArray();
}
