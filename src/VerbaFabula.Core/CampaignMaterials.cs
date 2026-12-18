using System.Text.Json;
using System.Text.Json.Nodes;
using static VerbaFabula.Core.CampaignTranslator;

namespace VerbaFabula.Core;

// Snapshot the installed sources, never a campaign that a player or an agent may have edited.
internal static class CampaignMaterials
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

    internal static async Task<(SettingPackage Package, NarrativeTerms Terms)> PrepareAsync(SettingInfo variant,
        string stage, string? input, CampaignLanguage language, TranslationCache cache, NarrativeInstructions prompts,
        IAgentRunner? runner, Action<AppMessage> progress, CancellationToken ct)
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
        if (runner is ICampaignModelPlanner planner)
            await CheckModelsAsync(planner, needScenario || needTemplates, progress, ct).ConfigureAwait(false);
        if (needScenario || needTemplates)
        {
            if (runner is null) throw AppMessage.Invalid("engine.language");
            var workspace = new Dictionary<string, string>(StringComparer.Ordinal);
            var targets = new List<string>();
            var names = ProperNames(pack);
            Add(SystemPrompts, templates ?? originalTemplates!, needTemplates);
            Add(Scenario, scenario ?? originalScenario, needScenario);
            await TranslateAsync(runner, prompts.Read(AgentRole.Translator), workspace, targets,
                needScenario ? pack.Language : language.Code, needTemplates ? NarrativeInstructions.SourceLanguage : language.Code,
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
        // Both groups must be usable before staging the campaign or publishing either cache entry.
        if (needScenario) CheckScenario(originalScenario, resolvedScenario);
        if (needTemplates) CheckTemplates(originalTemplates!, resolvedTemplates);
        var terms = NarrativeTerms.Parse(resolvedTemplates[Terms]);
        if (pack.Language != language.Code)
        {
            pack = JsonSerializer.Deserialize<SettingPackage>(resolvedScenario[SettingPackage.Manifest], Json)!;
            var localized = JsonNode.Parse(resolvedScenario[SettingPackage.Manifest])!.AsObject();
            localized["language"] = language.Code;
            manifest = localized.ToJsonString(Json);
            pack = pack with { Language = language.Code };
            character = resolvedScenario[SettingPackage.CharacterFile];
            pages = ScenarioPages(resolvedScenario);
        }

        ct.ThrowIfCancellationRequested();
        var reusableManifest = manifest;
        // Install the player's character only after the reusable preset is completely isolated.
        if (input is not null)
        {
            pack = pack with { DefaultCharacter = null };
            var personal = JsonNode.Parse(manifest)!.AsObject();
            personal.Remove("defaultCharacter");
            manifest = personal.ToJsonString(Json);
        }
        SettingPackage.Write(Path.Combine(stage, "ambientazione"), manifest, input ?? character, pages);
        foreach (var name in NarrativeInstructions.Files)
            FileContent.Text(resolvedTemplates[name]).WriteNew(Path.Combine(stage, "prompts", name));

        if (needScenario)
        {
            var reusable = new Dictionary<string, string>(resolvedScenario, StringComparer.Ordinal);
            reusable[SettingPackage.Manifest] = reusableManifest;
            SaveCache(variant.Id, originalScenario, reusable, CheckScenario);
        }
        if (needTemplates) SaveCache(null, originalTemplates!, resolvedTemplates, CheckTemplates);
        return (pack, terms);

        void CheckScenario(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> translated) =>
            ValidateScenario(source, translated, language);

        void CheckTemplates(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> translated) =>
            ValidateTemplates(source, translated, language);

        void SaveCache(string? settingId, IReadOnlyDictionary<string, string> originals,
            IReadOnlyDictionary<string, string> translated,
            Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>> validate)
        {
            try { cache.Publish(settingId, originals, translated, ct, validate); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // The staged campaign is already complete and independent of this optional copy.
            }
        }
    }

    // At this point both installed editions and caches have been checked. No translation or save has started.
    private static async Task CheckModelsAsync(ICampaignModelPlanner planner, bool translate,
        Action<AppMessage> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var roles = Enum.GetValues<AgentRole>().Where(role => translate || role != AgentRole.Translator).ToArray();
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
