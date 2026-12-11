using System.Text.Json;
using System.Text.Json.Serialization;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed class AgentPreferencesStore(string contentRoot, string userDirectory)
{
    public const string DefaultsFile = "agenti.settings.json";
    private readonly string path = Path.GetFullPath(Path.Combine(userDirectory, "agenti.json"));
    private readonly string root = Path.GetFullPath(contentRoot);
    private static readonly Lock FileAccessLock = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new NameConverter<CliProvider>(), new NameConverter<AgentRole>() }
    };

    // Enum.TryParse alone also accepts numbers and combinations such as "Codex, Antigravity".
    private sealed class NameConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        private static T Parse(string? name) =>
            Enum.TryParse<T>(name, true, out var value) && string.Equals(Enum.GetName(value), name, StringComparison.OrdinalIgnoreCase)
                ? value : throw new JsonException();

        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? Parse(reader.GetString()) : throw new JsonException();
        public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            Parse(reader.GetString());
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
        public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString());
    }

    // Handlers run synchronously before the caller can send a request to the restored provider.
    public event Action<CliProvider, string>? Restored;

    public Task<IReadOnlyList<CliModel>> ReadModelsAsync(CliProvider provider, CancellationToken ct)
    {
        var executable = Load().Profile(provider).Executable;
        return provider switch
        {
            CliProvider.Codex => CodexAgentRunner.ReadModelsAsync(executable, ct),
            CliProvider.Antigravity => AntigravityAgentRunner.ReadModelsAsync(executable, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
    }

    public AgentPreferences Load()
    {
        AgentPreferences result;
        string? backup;
        lock (FileAccessLock) result = LoadPersonal(out backup);
        if (backup != null) Restored?.Invoke(result.Active, backup);
        return result;
    }

    private AgentPreferences LoadPersonal(out string? backup)
    {
        backup = null;
        string contents;
        try
        {
            contents = File.ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return LoadDefaults();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Impossibile leggere le impostazioni IA in {path}.", e);
        }
        try { return Parse(path, contents); }
        catch (JsonException)
        {
            var defaults = LoadDefaults();
            backup = Path.ChangeExtension(path, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bak");
            try { Write(defaults, backup, contents); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"Impossibile ripristinare le impostazioni IA in {path}. Controlla i permessi e lo spazio disponibile.", e);
            }
            return defaults;
        }
    }

    private AgentPreferences LoadDefaults()
    {
        string source = Path.Combine(root, "agenti.settings.local.json");
        try
        {
            try { return Parse(source, File.ReadAllText(source)); }
            catch (FileNotFoundException)
            {
                source = Path.Combine(root, DefaultsFile);
                return Parse(source, File.ReadAllText(source));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidDataException($"Configurazione IA non disponibile o non valida in {source}. Controlla entrambi i profili e i quattro ruoli.", e);
        }
    }

    private static AgentPreferences Parse(string source, string contents)
    {
        var preferences = JsonSerializer.Deserialize<AgentPreferences>(contents, Json);
        if (preferences?.IsValid != true) throw new JsonException();
        var directory = Path.GetDirectoryName(source)!;
        try
        {
            return preferences with
            {
                Codex = preferences.Codex.Resolve(directory),
                Antigravity = preferences.Antigravity.Resolve(directory)
            };
        }
        catch (ArgumentException e) { throw new JsonException("Percorso della CLI non valido.", e); }
    }

    public void Save(AgentPreferences preferences)
    {
        if (!preferences.IsValid) throw new InvalidDataException("Impostazioni IA non valide.");
        lock (FileAccessLock) Write(preferences);
    }

    private void Write(AgentPreferences preferences, string? backup = null, string? invalidContents = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, Json));
            if (backup == null) File.Move(temporary, path, overwrite: true);
            else
            {
                if (File.ReadAllText(path) != invalidContents)
                    throw new IOException("Le preferenze sono cambiate durante il ripristino. Riprova.");
                File.Replace(temporary, path, backup);
            }
        }
        finally { File.Delete(temporary); }
    }
}
