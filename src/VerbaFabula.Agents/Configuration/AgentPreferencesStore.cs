using System.Collections.Immutable;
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

    private sealed record Discovery(ImmutableDictionary<CliProvider, string> Paths, CliProvider? First,
        CliProvider? UnsavedInitial);
    private Discovery? discovery;
    private sealed record Catalog(CliProvider Provider, string Executable, IReadOnlyList<CliModel> Models, long LoadedAt);
    private readonly SemaphoreSlim catalogLock = new(1, 1);
    private Catalog? catalog;

    public CliSelection Discover() => Discover(
        target => Environment.GetEnvironmentVariable("PATH", target), Environment.GetFolderPath);

    internal CliSelection Discover(Func<EnvironmentVariableTarget, string?> readPath,
        Func<Environment.SpecialFolder, string> folder)
    {
        // Only a missing personal file requests the shipped profile order.
        var order = new List<CliProvider>();
        var settings = Load(null, order);
        var directories = CliRegistry.SearchDirectories(readPath);
        return Discover(settings, order, directories, folder);
    }

    private CliSelection Discover(AgentPreferences settings, List<CliProvider> order,
        string[] directories, Func<Environment.SpecialFolder, string> folder)
    {
        var found = ImmutableDictionary.CreateBuilder<CliProvider, string>();
        foreach (var cli in CliRegistry.All)
        {
            var executable = CliRegistry.Find(cli, settings.Profile(cli.Id).Executable, directories, folder);
            if (executable != null) found.Add(cli.Id, executable);
        }
        var available = CliRegistry.All.Where(cli => found.ContainsKey(cli.Id)).ToArray();
        AppMessage? notice = null;
        var first = available.FirstOrDefault()?.Id;
        var unsavedInitial = order.Count == 0 ? null : Volatile.Read(ref discovery)?.UnsavedInitial;
        if (order.Count > 0)
        {
            first = order.Where(found.ContainsKey).Select(id => (CliProvider?)id).FirstOrDefault();
            var selected = unsavedInitial is { } initial && found.ContainsKey(initial) ? initial : first;
            if (selected is { } id)
            {
                settings = settings with { Active = id };
                if (unsavedInitial == null)
                {
                    try
                    {
                        lock (FileAccessLock) Write(settings, overwrite: false);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // Another process may have saved different executable paths during discovery.
                        order.Clear();
                        var current = Load(null, order);
                        if (order.Count == 0) return Discover(current, order, directories, folder);
                        unsavedInitial = id;
                    }
                }
                if (unsavedInitial != null)
                    notice = new("agents.initialSaveFailed", ("provider", CliRegistry.Get(id).Name));
            }
        }
        else if (CliRegistry.Select(available, settings.Active) is { } selected && settings.Active != selected.Id)
        {
            notice = new("agents.providerFallback", ("preferred", CliRegistry.Get(settings.Active).Name),
                ("selected", selected.Name));
            settings = settings with { Active = selected.Id };
        }
        Volatile.Write(ref discovery, new Discovery(found.ToImmutable(), first, unsavedInitial));
        return new(settings, available, notice);
    }

    internal (CliDefinition Cli, CliProfile Profile) ResolveActive()
    {
        var snapshot = Volatile.Read(ref discovery);
        var settings = Load(snapshot);
        return (CliRegistry.Get(settings.Active), Resolve(settings, settings.Active, snapshot));
    }

    internal CliProfile ResolvedProfile(AgentPreferences settings, CliProvider provider) =>
        Resolve(settings, provider, Volatile.Read(ref discovery));

    private static CliProfile Resolve(AgentPreferences settings, CliProvider provider, Discovery? snapshot)
    {
        var profile = settings.Profile(provider);
        // Standalone runners and offline fixtures can supply an absolute executable directly.
        if (snapshot == null && Path.IsPathFullyQualified(profile.Executable)) return profile;
        if (snapshot?.Paths.TryGetValue(provider, out var executable) == true)
            return profile with { Executable = executable };
        throw new AppException(new("agents.providerUnavailable", ("provider", CliRegistry.Get(provider).Name)));
    }

    public Task<IReadOnlyList<CliModel>> ReadModelsAsync(CliProvider provider, CancellationToken ct) =>
        ReadModelsAsync(CliRegistry.Get(provider), ResolvedProfile(Load(), provider).Executable, true, ct);

    // Share one successful lookup across roles and translations. A manual refresh always reaches the CLI.
    internal async Task<IReadOnlyList<CliModel>> ReadModelsAsync(CliDefinition cli, string executable,
        bool refresh, CancellationToken ct)
    {
        await catalogLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!refresh && catalog is { } last && last.Provider == cli.Id && last.Executable == executable &&
                Environment.TickCount64 - last.LoadedAt < TimeSpan.FromMinutes(5).TotalMilliseconds)
                return last.Models;
            catalog = null;
            var models = await cli.ReadModelsAsync(executable, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            catalog = new(cli.Id, executable, models, Environment.TickCount64);
            return models;
        }
        finally { catalogLock.Release(); }
    }

    public AgentPreferences Load() => Load(null);

    private AgentPreferences Load(Discovery? snapshot, List<CliProvider>? order = null)
    {
        AgentPreferences result;
        string? backup;
        bool missing;
        lock (FileAccessLock) result = LoadPersonal(out backup, out missing, order);
        if (missing && order == null && (snapshot ?? Volatile.Read(ref discovery))?.UnsavedInitial is { } initial)
            result = result with { Active = initial };
        if (snapshot?.First is { } first && !snapshot.Paths.ContainsKey(result.Active))
            result = result with { Active = first };
        if (backup != null) Restored?.Invoke(result.Active, backup);
        return result;
    }

    private AgentPreferences LoadPersonal(out string? backup, out bool missing, List<CliProvider>? order)
    {
        backup = null;
        missing = false;
        string contents;
        try
        {
            contents = File.ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            missing = true;
            return LoadDefaults(order);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AppException(new("agents.preferencesReadFailed"), e);
        }
        try { return Parse(path, contents, () => LoadDefaults()); }
        catch (JsonException)
        {
            var defaults = LoadDefaults();
            backup = Path.ChangeExtension(path, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bak");
            try { Write(defaults, backup, contents); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new AppException(new("agents.preferencesRestoreFailed"), e);
            }
            return defaults;
        }
    }

    private AgentPreferences LoadDefaults(List<CliProvider>? order = null)
    {
        string source = Path.Combine(root, "agenti.settings.local.json");
        try
        {
            string local;
            try { local = File.ReadAllText(source); }
            catch (FileNotFoundException) { return Shipped(); }
            if (order != null)
            {
                var localSource = source;
                var shipped = Shipped();
                source = localSource;
                return Parse(source, local, () => shipped);
            }
            return Parse(source, local, Shipped);

            AgentPreferences Shipped()
            {
                source = Path.Combine(root, DefaultsFile);
                return Parse(source, File.ReadAllText(source), order: order);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new AppException(new("agents.configurationInvalid", ("file", Path.GetFileName(source))), e);
        }
    }

    private static AgentPreferences Parse(string source, string contents, Func<AgentPreferences>? defaults = null,
        List<CliProvider>? order = null)
    {
        // Preserve the flat v0.1.1 wire format with a named property for each registered profile.
        using var document = JsonDocument.Parse(contents, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("active", out var active))
            throw new JsonException();
        var directory = Path.GetDirectoryName(source)!;
        var profiles = ImmutableDictionary.CreateBuilder<CliProvider, CliProfile>();
        foreach (var field in root.EnumerateObject())
        {
            if (field.NameEquals("active")) continue;
            var cli = CliRegistry.All.FirstOrDefault(c => field.NameEquals(ProfileKey(c.Id)));
            if (cli == null || field.Value.Deserialize<CliProfile>(Json) is not { } profile)
                throw new JsonException();
            if (profile.Roles is { } roles && !roles.ContainsKey(AgentRole.PgCreator))
                profile = profile with { Roles = roles.Add(AgentRole.PgCreator, new()) };
            if (!profile.IsValid) throw new JsonException();
            try { profiles.Add(cli.Id, profile.Resolve(directory)); }
            catch (ArgumentException e) { throw new JsonException(null, e); }
            order?.Add(cli.Id);
        }
        if (profiles.Count == 0) throw new JsonException();
        if (profiles.Count < CliRegistry.All.Count && defaults != null)
        {
            // Inherited executables have already been resolved against their own source file.
            foreach (var (provider, profile) in defaults().Profiles)
                profiles.TryAdd(provider, profile);
        }
        var result = new AgentPreferences(active.Deserialize<CliProvider>(Json), profiles.ToImmutable());
        return result.IsValid ? result : throw new JsonException();
    }

    private static string ProfileKey(CliProvider id) => JsonNamingPolicy.CamelCase.ConvertName(id.ToString());

    public void Save(AgentPreferences preferences)
    {
        if (!preferences.IsValid) throw new AppException(new("agents.preferencesInvalid"));
        try
        {
            lock (FileAccessLock) Write(preferences);
            if (Volatile.Read(ref discovery) is { UnsavedInitial: not null } previous)
                Interlocked.CompareExchange(ref discovery, previous with { UnsavedInitial = null }, previous);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AppException(new("agents.preferencesSaveFailed"), e);
        }
    }

    private void Write(AgentPreferences preferences, string? backup = null, string? invalidContents = null,
        bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var fields = new Dictionary<string, object> { ["active"] = preferences.Active };
            foreach (var cli in CliRegistry.All) fields.Add(ProfileKey(cli.Id), preferences.Profile(cli.Id));
            File.WriteAllText(temporary, JsonSerializer.Serialize(fields, Json));
            if (backup == null) File.Move(temporary, path, overwrite);
            else
            {
                if (File.ReadAllText(path) != invalidContents)
                    throw new AppException(new("agents.preferencesChanged"));
                File.Replace(temporary, path, backup);
            }
        }
        finally { File.Delete(temporary); }
    }
}
