using System.Text.Json.Nodes;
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
        CheckFirstRun(root);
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
            onlyClaude.Notice == null && store.ResolveActive().Profile.Executable == claude &&
            store.Load().Active == CliProvider.ClaudeCode, "solo Claude Code nella cartella utente");
        File.Delete(claude);
        File.Delete(personal);

        Touch(codex);
        var only = Discover();
        Check(only.Available.Single().Id == CliProvider.Codex && only.Notice == null && only.Preferences.Active == CliProvider.Codex &&
            store.Load().Active == CliProvider.Codex && File.Exists(personal) &&
            store.ResolveActive().Profile.Executable == codex, "solo Codex al primo avvio");
        var defaults = Path.Combine(root, AgentPreferencesStore.DefaultsFile);
        var json = JsonNode.Parse(File.ReadAllText(defaults))!;
        json["codex"]!["roles"]!["GameMaster"]!["model"] = "aggiornato";
        json["codex"]!["executable"] = "codex";
        File.WriteAllText(defaults, json.ToJsonString());
        Check(Discover().Preferences.Active == CliProvider.Codex &&
            store.ResolveActive().Profile.Roles[AgentRole.GameMaster] == only.Preferences.Profile(CliProvider.Codex).Roles[AgentRole.GameMaster],
            "modelli salvati conservati dopo un aggiornamento");
        Touch(agy);
        store = new AgentPreferencesStore(root, user);
        Check(Discover().Preferences.Active == CliProvider.Codex, "scelta iniziale conservata dopo nuova installazione");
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

    private static void CheckFirstRun(string root)
    {
        var bin = Path.Combine(root, "first-run");
        var providers = new[] { CliProvider.Antigravity, CliProvider.Codex, CliProvider.ClaudeCode };
        for (int mask = 0; mask < 8; mask++)
        {
            var user = Path.Combine(bin, mask.ToString());
            var personal = Path.Combine(user, "agenti.json");
            var store = new AgentPreferencesStore(root, user);
            var expected = providers.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
            foreach (var id in expected) Touch(Path.Combine(user, CliRegistry.Get(id).Executable));
            var selection = store.Discover(_ => user, _ => "");
            Check(selection.Notice == null && selection.Available.Select(cli => cli.Id).SequenceEqual(expected) &&
                File.Exists(personal) == (mask != 0), $"prima apertura, combinazione {mask}");
            if (mask == 0) continue;
            var saved = new AgentPreferencesStore(root, user).Load();
            Check(selection.Preferences.Active == expected[0] && store.ResolveActive().Cli.Id == expected[0] &&
                saved.Active == expected[0] && saved.Profile(expected[0]).Executable == CliRegistry.Get(expected[0]).Executable,
                $"preferenza iniziale, combinazione {mask}");
        }

        var all = Path.Combine(bin, "7");
        var defaults = Path.Combine(bin, AgentPreferencesStore.DefaultsFile);
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(root, AgentPreferencesStore.DefaultsFile)))!.AsObject();
        var local = json.DeepClone();
        local["claudeCode"]!["timeoutSeconds"] = 123;
        local["claudeCode"]!["executable"] = "claude";
        File.WriteAllText(Path.Combine(bin, "agenti.settings.local.json"), local.ToJsonString());
        json.Remove("claudeCode", out var claude);
        json.Insert(0, "claudeCode", claude);
        File.WriteAllText(defaults, json.ToJsonString());
        var reordered = new AgentPreferencesStore(bin, Path.Combine(bin, "riordinato"));
        Check(reordered.Discover(_ => all, _ => "").Preferences.Active == CliProvider.ClaudeCode &&
            reordered.ResolveActive().Cli.Id == CliProvider.ClaudeCode &&
            reordered.Load().Profile(CliProvider.ClaudeCode) is { TimeoutSeconds: 123, Executable: "claude" },
            "ordine distribuito con profili locali completi e nome senza estensione");

        var blocked = Path.Combine(bin, "bloccato");
        var temporary = new AgentPreferencesStore(bin, blocked);
        // Make the destination unavailable after the initial read, without changing any ACLs.
        var failed = temporary.Discover(_ => { Touch(blocked); return all; }, _ => "");
        File.Delete(blocked);
        Check(failed.Notice == new AppMessage("agents.initialSaveFailed", ("provider", "Claude Code")) &&
            temporary.ResolveActive().Cli.Id == CliProvider.ClaudeCode, "scelta temporanea se il salvataggio fallisce");
        temporary.Discover(_ => null, _ => "");
        Check(temporary.Discover(_ => all, _ => "").Notice == failed.Notice &&
            !File.Exists(Path.Combine(blocked, "agenti.json")), "nessun nuovo tentativo nella stessa sessione");
        var retry = new AgentPreferencesStore(bin, blocked);
        Check(retry.Discover(_ => all, _ => "").Notice == null && retry.Load().Active == CliProvider.ClaudeCode,
            "nuovo tentativo al riavvio");
        temporary.Save(failed.Preferences with { Active = CliProvider.Codex });
        Check(temporary.ResolveActive().Cli.Id == CliProvider.Codex, "salvataggio manuale dopo errore");
        File.Delete(Path.Combine(blocked, "agenti.json"));
        Check(temporary.Discover(_ => all, _ => "").Notice == null && File.Exists(Path.Combine(blocked, "agenti.json")),
            "nuova inizializzazione dopo il salvataggio manuale");

        var concurrent = new AgentPreferencesStore(bin, Path.Combine(bin, "concorrente"));
        var choice = concurrent.Load() with { Active = CliProvider.Codex };
        var result = concurrent.Discover(target =>
        {
            if (target == EnvironmentVariableTarget.Process) concurrent.Save(choice);
            return all;
        }, _ => "");
        Check(result.Preferences.Active == CliProvider.Codex && concurrent.Load().Active == CliProvider.Codex &&
            concurrent.ResolveActive().Cli.Id == CliProvider.Codex, "scelta concorrente rispettata");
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
