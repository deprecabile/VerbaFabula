using System.Text.Json;
using System.Text.Json.Nodes;
using static VerbaFabula.Core.CampaignTranslator;

namespace VerbaFabula.Core;

// Snapshot the installed sources, never a campaign that a player or an agent may have edited.
internal sealed class CampaignMaterials
{
    private static Dictionary<string, string> ScenarioFiles(string manifest, string character,
        IReadOnlyDictionary<string, string> pages)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SettingPackage.Manifest] = manifest, [SettingPackage.CharacterFile] = character
        };
        foreach (var (key, text) in pages) files.Add("wiki/" + key, text);
        return files;
    }

    internal static IReadOnlySet<string> Preview(IReadOnlyList<SettingInfo> settings, CampaignLanguage language,
        TranslationCache? cache, NarrativeInstructions prompts)
    {
        var required = new HashSet<string>(StringComparer.Ordinal);
        if (settings.Count == 0) return required;
        if (prompts.HasTemplates(language.Code, refresh: cache is not null))
        {
            // Check the installed edition on refresh, outside the session lock.
            if (cache is not null) prompts.ReadTemplates(language.Code);
        }
        else if (cache?.Read(null, prompts.ReadTemplates(NarrativeInstructions.SourceLanguage),
                (source, translated) => ValidateTemplates(source, translated, language)) is null)
        {
            required.UnionWith(settings.Select(entry => entry.Id));
            return required;
        }

        foreach (var setting in settings)
        {
            var variant = SettingCatalog.For(setting).Select(language);
            if (!language.Matches(variant.Language) &&
                cache?.Read(setting.Id, () =>
                {
                    var (_, manifest, character, pages) = SettingPackage.Snapshot(variant.Path, null, variant.Language);
                    return ScenarioFiles(manifest, character, pages);
                }, (source, translated) => ValidateScenario(source, translated, language)) is null)
                required.Add(setting.Id);
        }
        return required;
    }

    private readonly SemaphoreSlim preparation = new(1);
    private readonly Dictionary<(CampaignLanguage Language, string? SettingId), PendingTranslation> pending = [];

    private sealed record PendingTranslation(string SourceHash, IReadOnlyDictionary<string, string> Files);

    internal async Task<PreparedCharacterMaterials> PrepareAsync(SettingInfo variant,
        CampaignLanguage language, TranslationCache cache, NarrativeInstructions prompts,
        IAgentRunner? runner, Action<AppMessage> progress, bool requirePublished, CancellationToken ct)
    {
        if (!requirePublished)
            return await ResolveAsync(variant, language, cache, prompts, runner, progress, false, ct).ConfigureAwait(false);
        await preparation.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ResolveAsync(variant, language, cache, prompts, runner, progress, true, ct).ConfigureAwait(false);
        }
        finally { preparation.Release(); }
    }

    private async Task<PreparedCharacterMaterials> ResolveAsync(SettingInfo variant,
        CampaignLanguage language, TranslationCache cache, NarrativeInstructions prompts,
        IAgentRunner? runner, Action<AppMessage> progress, bool requirePublished, CancellationToken ct)
    {
        var (pack, manifest, character, pages) = SettingPackage.Snapshot(variant.Path, null, variant.Language);
        var originalScenario = ScenarioFiles(manifest, character, pages);
        IReadOnlyDictionary<string, string>? scenario = language.Matches(pack.Language)
            ? originalScenario : cache.Read(variant.Id, originalScenario, CheckScenario);

        Dictionary<string, string>? originalTemplates = null;
        IReadOnlyDictionary<string, string>? templates;
        if (prompts.HasTemplates(language.Code))
            templates = prompts.ReadTemplates(language.Code);
        else
        {
            originalTemplates = prompts.ReadTemplates(NarrativeInstructions.SourceLanguage);
            templates = cache.Read(null, originalTemplates, CheckTemplates);
        }

        bool needScenario = scenario is null;
        bool needTemplates = templates is null;
        scenario ??= Recover(variant.Id, originalScenario);
        if (templates is null) templates = Recover(null, originalTemplates!);
        bool translateScenario = scenario is null;
        bool translateTemplates = templates is null;
        if (runner is ICampaignModelPlanner planner &&
            (!requirePublished || translateScenario || translateTemplates))
        {
            IEnumerable<AgentRole> roles = requirePublished ? [] : GameplayRoles;
            if (translateScenario || translateTemplates) roles = roles.Append(AgentRole.Translator);
            await CheckModelsAsync(planner, roles.ToArray(), progress, ct).ConfigureAwait(false);
        }
        if (translateScenario || translateTemplates)
        {
            if (runner is null) throw AppMessage.Invalid("engine.language");
            var workspace = new Dictionary<string, string>(StringComparer.Ordinal);
            var targets = new List<string>();
            var names = ProperNames(pack);
            Add(SystemPrompts, templates ?? originalTemplates!, translateTemplates);
            Add(Scenario, scenario ?? originalScenario, translateScenario);
            await TranslateAsync(runner, prompts.Read(AgentRole.Translator), workspace, targets,
                translateScenario ? pack.Language : language.Code, translateTemplates ? NarrativeInstructions.SourceLanguage : language.Code,
                language, names, ValidateFile, progress, ct).ConfigureAwait(false);
            scenario ??= Select(Scenario, originalScenario);
            templates ??= Select(SystemPrompts, originalTemplates!);

            void Add(string group, IReadOnlyDictionary<string, string> originals, bool translate)
            {
                foreach (var name in originals.Keys.OrderBy(key => key != Terms).ThenBy(key => key, StringComparer.Ordinal))
                {
                    var path = group + "/" + name;
                    workspace.Add(path, originals[name]);
                    if (translate) targets.Add(path);
                }
            }

            Dictionary<string, string> Select(string group, Dictionary<string, string> originals) =>
                originals.Keys.ToDictionary(name => name, name => workspace[group + "/" + name]);

            void ValidateFile(string path, string value)
            {
                var name = path[(path.IndexOf('/') + 1)..];
                if (path.StartsWith(SystemPrompts + "/", StringComparison.Ordinal))
                {
                    if (name == Terms) ReadTranslatedTerms(originalTemplates![Terms], value, language);
                    else ValidateMarkdown(originalTemplates![name], value, [], language.SamePrimary(NarrativeInstructions.SourceLanguage));
                }
                else if (name == SettingPackage.Manifest) ValidateManifest(manifest, value, language, names);
                else ValidateMarkdown(originalScenario[name], value, names, language.SamePrimary(pack.Language));
            }
        }

        var resolvedScenario = scenario!;
        var resolvedTemplates = templates!;
        // Validate both groups before publishing either cache entry.
        if (needScenario)
        {
            CheckScenario(originalScenario, resolvedScenario);
            var localized = JsonNode.Parse(resolvedScenario[SettingPackage.Manifest])!.AsObject();
            localized["language"] = language.Code;
            resolvedScenario = new Dictionary<string, string>(resolvedScenario, StringComparer.Ordinal)
            {
                [SettingPackage.Manifest] = localized.ToJsonString(Json)
            };
        }
        if (needTemplates) CheckTemplates(originalTemplates!, resolvedTemplates);
        ct.ThrowIfCancellationRequested();

        if (requirePublished)
        {
            if (needScenario) Retain(variant.Id, originalScenario, resolvedScenario);
            else pending.Remove((language, variant.Id));
            if (needTemplates) Retain(null, originalTemplates!, resolvedTemplates);
            else pending.Remove((language, null));
        }

        var errors = new List<Exception>();
        if (needScenario) resolvedScenario = SaveCache(variant.Id, originalScenario, resolvedScenario, CheckScenario);
        if (needTemplates) resolvedTemplates = SaveCache(null, originalTemplates!, resolvedTemplates, CheckTemplates);
        if (errors.Count != 0) throw new AppException(new("pg.cacheFailed"), new AggregateException(errors));

        if (pack.Language != language.Code)
        {
            manifest = resolvedScenario[SettingPackage.Manifest];
            pack = JsonSerializer.Deserialize<SettingPackage>(manifest, Json)! with { Language = language.Code };
            var localized = JsonNode.Parse(manifest)!.AsObject();
            localized["language"] = language.Code;
            manifest = localized.ToJsonString(Json);
            character = resolvedScenario[SettingPackage.CharacterFile];
            pages = ScenarioPages(resolvedScenario);
        }

        ct.ThrowIfCancellationRequested();
        return new(variant.Id, language, pack, manifest, character, pages, resolvedTemplates,
            NarrativeTerms.Parse(resolvedTemplates[Terms]));

        void CheckScenario(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> translated) =>
            ValidateScenario(source, translated, language);

        void CheckTemplates(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> translated) =>
            ValidateTemplates(source, translated, language);

        IReadOnlyDictionary<string, string>? Recover(string? settingId, IReadOnlyDictionary<string, string> originals)
        {
            if (!requirePublished || !pending.TryGetValue((language, settingId), out var entry)) return null;
            if (entry.SourceHash == TranslationCache.SourceHash(originals)) return entry.Files;
            pending.Remove((language, settingId));
            return null;
        }

        void Retain(string? settingId, IReadOnlyDictionary<string, string> originals,
            IReadOnlyDictionary<string, string> translated) =>
            pending[(language, settingId)] = new(TranslationCache.SourceHash(originals), translated);

        IReadOnlyDictionary<string, string> SaveCache(string? settingId, IReadOnlyDictionary<string, string> originals,
            IReadOnlyDictionary<string, string> translated,
            Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>> validate)
        {
            try
            {
                cache.Publish(settingId, originals, translated, ct, validate);
                if (requirePublished)
                {
                    var verified = cache.Read(settingId, originals, validate) ?? throw new IOException();
                    pending.Remove((language, settingId));
                    return verified;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (requirePublished) errors.Add(ex);
            }
            return translated;
        }
    }

    private static AgentRole[] GameplayRoles =>
        [AgentRole.GameMaster, AgentRole.Advisor, AgentRole.Author, AgentRole.WikiCurator];

    internal static Task CheckGameplayModelsAsync(IAgentRunner runner, Action<AppMessage> progress,
        CancellationToken ct) => runner is ICampaignModelPlanner planner
            ? CheckModelsAsync(planner, GameplayRoles, progress, ct) : Task.CompletedTask;

    // At this point both installed editions and caches have been checked. No translation or save has started.
    private static async Task CheckModelsAsync(ICampaignModelPlanner planner, AgentRole[] roles,
        Action<AppMessage> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var checks = await planner.PlanModelChecksAsync(roles, ct).ConfigureAwait(false);
        for (int i = 0; i < checks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var check = checks[i];
            progress(new("engine.checkingModels", ("current", i + 1), ("total", checks.Count)));
            var request = new AgentRequest(check.Roles[0],
                "Rispondi solo con sì, senza usare strumenti.", "sei operativo e funzionante?");
            await check.Runner.RunAsync(request, ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
    }

    private static void ValidateScenario(IReadOnlyDictionary<string, string> source,
        IReadOnlyDictionary<string, string> translated, CampaignLanguage language)
    {
        var manifest = source[SettingPackage.Manifest];
        var pack = JsonSerializer.Deserialize<SettingPackage>(manifest, Json)!;
        var names = ProperNames(pack);
        ValidateManifest(manifest, translated[SettingPackage.Manifest], language, names);
        foreach (var (name, original) in source)
            if (name != SettingPackage.Manifest)
                ValidateMarkdown(original, translated[name], names, language.SamePrimary(pack.Language));
        CampaignWiki.ValidatePages(ScenarioPages(translated), publicOnly: false);
    }

    private static Dictionary<string, string> ScenarioPages(IReadOnlyDictionary<string, string> scenario) =>
        scenario.Where(pair => pair.Key.StartsWith("wiki/", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key["wiki/".Length..], pair => pair.Value, StringComparer.Ordinal);

    private static List<string> ProperNames(SettingPackage pack)
    {
        var names = new List<string>(pack.ProperNames ?? []);
        if (pack.DefaultCharacter is not null) names.Add(pack.DefaultCharacter);
        return names;
    }

    private static void ValidateTemplates(IReadOnlyDictionary<string, string> source,
        IReadOnlyDictionary<string, string> translated, CampaignLanguage language)
    {
        foreach (var name in NarrativeInstructions.Files)
            ValidateMarkdown(source[name], translated[name], [], language.SamePrimary(NarrativeInstructions.SourceLanguage));
        ReadTranslatedTerms(source[Terms], translated[Terms], language);
    }

    private static NarrativeTerms ReadTranslatedTerms(string original, string translated, CampaignLanguage language)
    {
        var source = NarrativeTerms.Parse(original);
        var result = NarrativeTerms.Parse(translated);
        if (!language.SamePrimary(NarrativeInstructions.SourceLanguage) && result.Values.All(pair => pair.Value == source[pair.Key]))
            throw Invalid("terms");
        return result;
    }

    private static SettingPackage ValidateManifest(string source, string translated, CampaignLanguage language,
        IReadOnlyList<string> names)
    {
        var original = JsonNode.Parse(source) as JsonObject ?? throw Invalid("manifest");
        var result = JsonNode.Parse(translated) as JsonObject ?? throw Invalid("manifest");
        var pack = JsonSerializer.Deserialize<SettingPackage>(translated, Json) ?? throw Invalid("manifest");
        if (pack.Language != original["language"]?.GetValue<string>() && pack.Language != language.Code && !language.Matches(pack.Language))
            throw Invalid("language");
        foreach (string key in new[] { "title", "description" })
        {
            string before = original[key]!.GetValue<string>();
            string? after = key == "title" ? pack.Title : pack.Description;
            if (string.IsNullOrWhiteSpace(after)) throw Invalid("manifest");
            ValidateMarkdown(before, after, names, language.SamePrimary(original["language"]!.GetValue<string>()));
            result.Remove(key);
            original.Remove(key);
        }
        result.Remove("language");
        original.Remove("language");
        if (!JsonNode.DeepEquals(original, result)) throw Invalid("manifest");
        return pack;
    }
}
