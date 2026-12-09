using System.Text.Json;
using System.Text.Json.Serialization;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

internal sealed record RoleOptions(string? Executable = null, string? Model = null, string? ReasoningEffort = null);

internal sealed record CodexOptions(string Executable, int TimeoutSeconds, Dictionary<AgentRole, RoleOptions> Roles)
{
    public static CodexOptions Load(string path)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter<AgentRole>() }
        };
        try
        {
            var options = JsonSerializer.Deserialize<CodexOptions>(File.ReadAllText(path), json);
            if (options is null || string.IsNullOrWhiteSpace(options.Executable) ||
                options.TimeoutSeconds is < 1 or > 86400 || options.Roles is null ||
                Enum.GetValues<AgentRole>().Any(role => options.Roles.GetValueOrDefault(role) is null))
                throw new JsonException();
            return options;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidOperationException($"Impossibile leggere la configurazione Codex in {path}. Controlla il percorso, i tre ruoli e il tempo massimo in secondi.", e);
        }
    }
}
