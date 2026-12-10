using System.Text.Json;
using System.Text.Json.Serialization;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

public enum CliProvider { Codex, Antigravity }

public sealed record AgentPreferences(CliProvider Active, CliProfile Codex, CliProfile Antigravity)
{
    public CliProfile Profile(CliProvider provider) => provider == CliProvider.Codex ? Codex : Antigravity;
}

public sealed class AgentPreferencesStore(string contentRoot, string userDirectory)
{
    private readonly string path = Path.Combine(userDirectory, "agenti.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public AgentPreferences Load()
    {
        try
        {
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<AgentPreferences>(File.ReadAllText(path), Json);
                var codexProfile = saved?.Codex?.WithLegacyCurator();
                var antigravityProfile = saved?.Antigravity?.WithLegacyCurator();
                if (saved == null || codexProfile?.IsValid != true || antigravityProfile?.IsValid != true)
                    throw new JsonException();
                return saved with { Codex = codexProfile, Antigravity = antigravityProfile };
            }

            var local = Path.Combine(contentRoot, "codex.settings.local.json");
            var codex = CliProfile.LoadLegacy(File.Exists(local) ? local : Path.Combine(contentRoot, "codex.settings.json"));
            return new(CliProvider.Codex, codex, new("agy.exe", 300,
                Enum.GetValues<AgentRole>().ToDictionary(role => role, role => new RoleOptions())));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidDataException($"Impossibile leggere le impostazioni IA in {path}.", e);
        }
    }

    public void Save(AgentPreferences preferences)
    {
        Directory.CreateDirectory(userDirectory);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, Json));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

public sealed class ConfiguredAgentRunner(AgentPreferencesStore store) : IAgentRunner
{
    public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        var settings = store.Load();
        return settings.Active == CliProvider.Codex
            ? CodexAgentRunner.RunAsync(settings.Codex, request, ct)
            : AntigravityAgentRunner.RunAsync(settings.Antigravity, request, ct);
    }
}
