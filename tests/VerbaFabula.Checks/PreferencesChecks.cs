using System.Text.Json.Nodes;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class PreferencesChecks
{
    internal static void Run(string scratch, string repo)
    {
        var root = Directory.CreateDirectory(Path.Combine(scratch, "profili")).FullName;
        var user = Directory.CreateDirectory(Path.Combine(root, "utente")).FullName;
        var defaults = Path.Combine(root, AgentPreferencesStore.DefaultsFile);
        var local = Path.Combine(root, "agenti.settings.local.json");
        var personal = Path.Combine(user, "agenti.json");
        var store = new AgentPreferencesStore(root, user);
        File.Copy(Path.Combine(repo, AgentPreferencesStore.DefaultsFile), defaults);
        var shipped = store.Load();
        Require(shipped.Active == CliProvider.Antigravity,
            $"Provider predefinito errato. Atteso Antigravity, trovato {shipped.Active}.");
        Require(shipped.Profile(CliProvider.Codex).Executable == "codex.exe" &&
            shipped.Profile(CliProvider.Antigravity).Executable == "agy.exe" &&
            shipped.Profile(CliProvider.ClaudeCode) is { Executable: "claude.exe", TimeoutSeconds: 300 } &&
            shipped.Profile(CliProvider.Codex).TimeoutSeconds == 300 && shipped.Profile(CliProvider.Antigravity).TimeoutSeconds == 300 &&
            !File.Exists(personal), "Profili distribuiti incompleti.");
        var expected = new (CliProvider Provider, AgentRole Role, string Model, string Effort)[]
        {
            (CliProvider.Codex, AgentRole.GameMaster, "gpt-6.3-astra", "high"),
            (CliProvider.Codex, AgentRole.Advisor, "gpt-6-luna", "medium"),
            (CliProvider.Codex, AgentRole.Author, "gpt-6.1-terra", "high"),
            (CliProvider.Codex, AgentRole.WikiCurator, "gpt-6.2-sol", "high"),
            (CliProvider.Codex, AgentRole.Translator, "gpt-6.1-terra", "high"),
            (CliProvider.Antigravity, AgentRole.GameMaster, "gemini-4-neon", "high"),
            (CliProvider.Antigravity, AgentRole.Advisor, "gemini-4-hydrogen", "medium"),
            (CliProvider.Antigravity, AgentRole.Author, "gemini-4-neon", "high"),
            (CliProvider.Antigravity, AgentRole.WikiCurator, "gemini-4-hydrogen", "high"),
            (CliProvider.Antigravity, AgentRole.Translator, "gemini-4-hydrogen", "medium"),
            (CliProvider.ClaudeCode, AgentRole.GameMaster, "opus", "high"),
            (CliProvider.ClaudeCode, AgentRole.Advisor, "sonnet", "medium"),
            (CliProvider.ClaudeCode, AgentRole.Author, "opus", "high"),
            (CliProvider.ClaudeCode, AgentRole.WikiCurator, "sonnet", "high"),
            (CliProvider.ClaudeCode, AgentRole.Translator, "sonnet", "high")
        };
        foreach (var (provider, role, model, effort) in expected)
            Require(shipped.Profile(provider).Roles[role] == new RoleOptions(model, effort),
                $"Profilo predefinito errato: {provider}, {role}.");
        var source = JsonNode.Parse(File.ReadAllText(defaults))!;
        source["active"] = "Antigravity";
        source["codex"]!["executable"] = "bin/codex.exe";
        source["antigravity"]!["executable"] = @"bin\agy.exe";
        File.WriteAllText(local, source.ToJsonString());
        var configured = store.Load();
        Require(configured.Active == CliProvider.Antigravity &&
            configured.Profile(CliProvider.Codex).Executable == Path.Combine(root, "bin", "codex.exe") &&
            configured.Profile(CliProvider.Antigravity).Executable == Path.Combine(root, "bin", "agy.exe"),
            "Precedenza o percorsi del profilo locale errati.");
        store.Save(shipped with { Active = CliProvider.Codex });
        var original = File.ReadAllBytes(personal);
        Require(store.Load().Active == CliProvider.Codex && File.ReadAllBytes(personal).SequenceEqual(original),
            "Preferenze personali valide alterate.");
        File.WriteAllText(personal, source.ToJsonString());
        Require(store.Load().Profile(CliProvider.Codex).Executable == Path.Combine(user, "bin", "codex.exe"),
            "Percorso relativo delle preferenze personali errato.");

        var partial = source.DeepClone().AsObject();
        partial.Remove("claudeCode");
        partial["codex"]!["roles"]!.AsObject().Remove("PgCreator");
        partial["active"] = "Codex";
        partial["codex"]!["roles"]!["Advisor"]!["model"] = "personale";
        File.WriteAllText(personal, partial.ToJsonString());
        var legacy = store.Load();
        Require(legacy.Active == CliProvider.Codex && legacy.Profile(CliProvider.Codex).Roles[AgentRole.Advisor].Model == "personale" &&
            legacy.Profile(CliProvider.ClaudeCode).Roles[AgentRole.Author] == new RoleOptions("opus", "high") &&
            legacy.Profile(CliProvider.Codex).Roles[AgentRole.PgCreator] == new RoleOptions() &&
            File.ReadAllText(personal) == partial.ToJsonString(), "Eredità del profilo Claude Code.");
        partial.Remove("antigravity");
        partial["codex"]!["timeoutSeconds"] = 123;
        File.WriteAllText(personal, partial.ToJsonString());
        var inherited = store.Load();
        Require(inherited.Profile(CliProvider.Antigravity).Executable == Path.Combine(root, "bin", "agy.exe") &&
            inherited.Profile(CliProvider.Codex).TimeoutSeconds == 123 &&
            inherited.Profile(CliProvider.Codex).Executable == Path.Combine(user, "bin", "codex.exe") &&
            File.ReadAllText(personal) == partial.ToJsonString() && Directory.GetFiles(user, "*.bak").Length == 0,
            "Profilo aggiunto dai predefiniti senza riscrivere il file personale.");
        var limited = source.DeepClone().AsObject();
        limited.Remove("antigravity");
        File.WriteAllText(local, limited.ToJsonString());
        Require(store.Load().Profile(CliProvider.Antigravity).Executable == "agy.exe",
            "Profilo assente anche dalla configurazione locale.");
        File.WriteAllText(local, source.ToJsonString());

        var backups = new List<string>();
        store.Restored += (active, backup) =>
        {
            Require(active == CliProvider.Antigravity && File.Exists(backup) && File.Exists(personal),
                "Notifica di ripristino anticipata o incompleta.");
            backups.Add(backup);
        };
        void Restore(string invalid)
        {
            File.WriteAllText(personal, invalid);
            var before = backups.Count;
            var settings = store.Load();
            Require(backups.Count == before + 1 && File.ReadAllText(backups[^1]) == invalid &&
                settings.Active == CliProvider.Antigravity && store.Load().Active == settings.Active &&
                backups.Count == before + 1, "Ripristino o conservazione del file originale falliti.");
        }
        partial["sconosciuto"] = new JsonObject();
        Restore(partial.ToJsonString());
        Restore("{");
        Restore("null");
        Restore("""{"active":"Codex"}""");
        var composite = source.DeepClone();
        composite["active"] = "Codex, Antigravity";
        Restore(composite.ToJsonString());
        var duplicateRole = source.DeepClone();
        duplicateRole["codex"]!["roles"]!.AsObject().Remove("Author");
        duplicateRole["codex"]!["roles"]!["GameMaster, Author"] = new JsonObject();
        Restore(duplicateRole.ToJsonString());
        foreach (var provider in new[] { "codex", "antigravity", "claudeCode" })
        {
            var invalid = source.DeepClone();
            invalid[provider]!["roles"]!.AsObject().Remove("WikiCurator");
            Restore(invalid.ToJsonString());
            invalid = source.DeepClone();
            invalid[provider]!["roles"]!["Author"]!["executable"] = "obsoleto.exe";
            Restore(invalid.ToJsonString());
            invalid = source.DeepClone();
            invalid[provider]!["timeoutSeconds"] = 0;
            Restore(invalid.ToJsonString());
        }
        Require(backups.Distinct().Count() == backups.Count && backups.All(File.Exists), "Backup sovrascritto.");
        File.WriteAllText(personal, "da recuperare");
        var previousBackups = Directory.GetFiles(user, "*.bak").Length;
        Parallel.For(0, 8, _ =>
        {
            var concurrent = new AgentPreferencesStore(root, user);
            Require(concurrent.Load().Active == CliProvider.Antigravity, "Ripristino concorrente errato.");
        });
        Require(Directory.GetFiles(user, "*.bak").Length == previousBackups + 1, "Ripristino duplicato.");

        var count = backups.Count;
        File.WriteAllText(personal, "incompleto");
        using (File.Open(personal, FileMode.Open, FileAccess.Read, FileShare.None))
            ExpectFailure(store, new("agents.preferencesReadFailed"));
        using (File.Open(personal, FileMode.Open, FileAccess.Read, FileShare.Read))
            ExpectFailure(store, new("agents.preferencesRestoreFailed"));
        File.WriteAllText(local, "{");
        ExpectFailure(store, new("agents.configurationInvalid", ("file", Path.GetFileName(local))));
        File.Delete(local);
        File.WriteAllText(defaults, "{}");
        ExpectFailure(store, new("agents.configurationInvalid", ("file", Path.GetFileName(defaults))));
        Require(File.ReadAllText(personal) == "incompleto" && count == backups.Count &&
            !Directory.EnumerateFiles(user, "*.tmp").Any(), "Il recupero fallito ha alterato le preferenze.");
    }

    private static void ExpectFailure(AgentPreferencesStore store, AppMessage expected)
    {
        try { store.Load(); }
        catch (AppException ex) when (ex.Error == expected) { return; }
        throw new InvalidDataException("Diagnostica mancante per " + expected.Code);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
