using System.Text.Json;
using System.Text.Json.Serialization;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

// Older profiles may include an executable override on a role.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record RoleOptions(string? Model = null, string? ReasoningEffort = null);

public sealed record CliProfile(string Executable, int TimeoutSeconds, Dictionary<AgentRole, RoleOptions> Roles)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Executable) && TimeoutSeconds is >= 1 and <= 86400 &&
        Roles != null && Enum.GetValues<AgentRole>().All(role => Roles.GetValueOrDefault(role) != null);

    internal CliProfile WithLegacyCurator()
    {
        if (Roles == null || Roles.ContainsKey(AgentRole.WikiCurator) ||
            Roles.GetValueOrDefault(AgentRole.Author) is not { } author)
            return this;

        var roles = new Dictionary<AgentRole, RoleOptions>(Roles)
        {
            [AgentRole.WikiCurator] = author with { }
        };
        return this with { Roles = roles };
    }

    internal static CliProfile LoadLegacy(string path)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter<AgentRole>() }
        };
        try
        {
            var options = JsonSerializer.Deserialize<CliProfile>(File.ReadAllText(path), json)?.WithLegacyCurator();
            if (options?.IsValid != true)
                throw new JsonException();
            string Resolve(string executable) => executable.IndexOfAny(['/', '\\']) >= 0
                ? Path.GetFullPath(executable, Path.GetDirectoryName(Path.GetFullPath(path))!) : executable;
            return options with { Executable = Resolve(options.Executable) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidOperationException($"Impossibile leggere la configurazione Codex in {path}. Controlla il percorso, le impostazioni dei ruoli e il tempo massimo in secondi.", e);
        }
    }
}
