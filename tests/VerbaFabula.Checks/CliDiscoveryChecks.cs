using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class CliDiscoveryChecks
{
    internal static void Run(string scratch, string repo)
    {
        var root = Directory.CreateDirectory(Path.Combine(scratch, "cli")).FullName;
        var user = Path.Combine(root, "utente");
        var store = new AgentPreferencesStore(root, user);
        File.Copy(Path.Combine(repo, AgentPreferencesStore.DefaultsFile), Path.Combine(root, AgentPreferencesStore.DefaultsFile));
        var initialDefaults = Path.Combine(root, AgentPreferencesStore.DefaultsFile);
        var initialJson = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(initialDefaults))!;
        initialJson["active"] = "Antigravity";
        File.WriteAllText(initialDefaults, initialJson.ToJsonString());
        var personal = Path.Combine(user, "agenti.json");
        var bin = Path.Combine(root, "con spazi");
        var local = Path.Combine(root, "Local");
        var agy = Path.Combine(user, @".gemini\bin\agy.exe");
        var codex = Path.Combine(local, @"Programs\OpenAI\Codex\bin\codex.exe");
        int searches = 0;
        string Folder(Environment.SpecialFolder folder)
        {
            searches++;
            return folder switch
            {
                Environment.SpecialFolder.LocalApplicationData => local,
                Environment.SpecialFolder.UserProfile => user,
                _ => throw new InvalidOperationException()
            };
        }
        var paths = new Dictionary<EnvironmentVariableTarget, string>();
        CliSelection Discover() => store.Discover(target =>
        {
            searches++;
            return paths.GetValueOrDefault(target);
        }, Folder);
        var empty = Discover();
        Check(empty.Available.Count == 0 && !File.Exists(personal), "nessuna CLI");

        var claude = Path.Combine(user, @".local\bin\claude.exe");
        Touch(claude);
        var onlyClaude = Discover();
        Check(onlyClaude.Available.Single().Id == CliProvider.ClaudeCode &&
            onlyClaude.Notice == new AppMessage("agents.providerFallback", ("preferred", "Google Antigravity"),
                ("selected", "Claude Code")) && store.ResolveActive().Profile.Executable == claude &&
            !File.Exists(personal), "solo Claude Code nella cartella utente");
        File.Delete(claude);

        Touch(codex);
        var only = Discover();
        var fallback = new AppMessage("agents.providerFallback", ("preferred", "Google Antigravity"), ("selected", "OpenAI Codex"));
        Check(only.Available.Single().Id == CliProvider.Codex && only.Notice == fallback && only.Preferences.Active == CliProvider.Codex &&
            store.Load().Active == CliProvider.Antigravity && !File.Exists(personal) &&
            store.ResolveActive().Profile.Executable == codex, "solo Codex senza creare preferenze personali");
        var defaults = Path.Combine(root, AgentPreferencesStore.DefaultsFile);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(defaults))!;
        json["codex"]!["roles"]!["GameMaster"]!["model"] = "aggiornato";
        json["codex"]!["executable"] = "codex";
        File.WriteAllText(defaults, json.ToJsonString());
        Check(Discover().Preferences.Active == CliProvider.Codex &&
            store.ResolveActive().Profile.Roles[VerbaFabula.Core.AgentRole.GameMaster].Model == "aggiornato",
            "modelli aggiornati e nome senza estensione");
        Touch(agy);
        Check(Discover().Preferences.Active == CliProvider.Antigravity && !File.Exists(personal),
            "ritorno alla preferita su nuova installazione");
        store.Save(only.Preferences);
        var original = File.ReadAllBytes(personal);
        Touch(Path.Combine(bin, "codex.exe"));
        foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            paths.Clear();
            paths[target] = $";\"{bin}\";;";
            var found = Discover();
            Check(found.Preferences.Active == CliProvider.Codex && found.Notice == null &&
                store.ResolveActive().Profile.Executable == Path.Combine(bin, "codex.exe"), $"PATH {target} aggiornato");
        }
        paths[EnvironmentVariableTarget.Process] = Path.GetDirectoryName(codex)!;
        var both = Discover();
        Check(both.Available.Select(cli => cli.Id).SequenceEqual([CliProvider.Antigravity, CliProvider.Codex]) &&
            store.ResolveActive().Profile.Executable == codex, "priorità del PATH del processo");

        File.Delete(codex);
        File.Delete(Path.Combine(bin, "codex.exe"));
        int before = searches;
        for (int i = 0; i < 100; i++)
            Check(store.ResolveActive().Profile.Executable == codex, "percorso in memoria fino al prossimo rilevamento");
        Check(before == searches, "nessuna scansione durante le richieste");
        var one = Discover();
        Check(one.Available.Single().Id == CliProvider.Antigravity && store.ResolveActive().Profile.Executable == agy &&
            Discover().Notice == one.Notice && one.Notice != null && File.ReadAllBytes(personal).SequenceEqual(original),
            "ripiego temporaneo senza alterare la preferenza salvata");
        Touch(codex);
        Check(Discover().Preferences.Active == CliProvider.Codex && store.ResolveActive().Profile.Executable == codex,
            "ritorno alla preferenza esplicita");
        var explicitPath = Path.Combine(root, "speciale.exe");
        var configured = one.Preferences.WithProfile(CliProvider.Antigravity,
            one.Preferences.Profile(CliProvider.Antigravity) with { Executable = Path.ChangeExtension(explicitPath, null) });
        Check(one.Preferences.Profile(CliProvider.Antigravity).Executable == "agy.exe", "copia indipendente del profilo");
        store.Save(configured);
        Check(Discover().Available.Single().Id == CliProvider.Codex, "percorso esplicito assente");
        Touch(explicitPath);
        Check(Discover().Preferences.Active == CliProvider.Antigravity && store.ResolveActive().Profile.Executable == explicitPath,
            "percorso esplicito senza estensione");
        Touch(claude);
        var list = Discover().Available.ToArray();
        Check(list.Select(c => c.Id).SequenceEqual([CliProvider.Antigravity, CliProvider.Codex, CliProvider.ClaudeCode]),
            "ordine con tutte le CLI disponibili");
        var third = list[2];
        Check(CliRegistry.Select(list, third.Id) == third && CliRegistry.Select(list[1..], list[0].Id) == list[1],
            "scelta da un registro con tre provider");
    }

    private static void Touch(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidDataException("Rilevamento CLI: " + scenario);
    }
}
