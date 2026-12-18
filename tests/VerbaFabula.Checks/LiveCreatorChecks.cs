using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LiveCreatorChecks
{
    internal static async Task RunAsync(string scratch, string repo)
    {
        const string schema = """
            {"type":"object","properties":{"message":{"type":"string"},"description":{"type":"string"}},"required":["message","description"],"additionalProperties":false}
            """;
        var profileStore = new AgentPreferencesStore(repo, Path.Combine(scratch, "creator-live-profile"));
        var preferences = profileStore.Load() with { Active = CliProvider.Codex };
        var codex = preferences.Profile(CliProvider.Codex) with
        {
            Roles = Enum.GetValues<AgentRole>().ToImmutableDictionary(role => role, _ => new RoleOptions("gpt-6-luna", "high"))
        };
        profileStore.Save(preferences.WithProfile(CliProvider.Codex, codex));
        Assert.IsTrue(profileStore.Discover().Available.Any(cli => cli.Id == CliProvider.Codex));

        var view = Path.Combine(scratch, "creator-live-view");
        var wiki = Directory.CreateDirectory(Path.Combine(view, "wiki", "pubblica")).FullName;
        File.WriteAllText(Path.Combine(wiki, "indice.md"), "# Larkport\n\nThe Larkport clocktower is built of green glass.");
        var sources = Directory.CreateDirectory(Path.Combine(view, "fonti")).FullName;
        File.WriteAllText(Path.Combine(sources, "elenco-file.md"), "wiki/pubblica/indice.md");
        var instructions = new NarrativeInstructions(Path.Combine(repo, "prompts"))
            .ReadTemplates("eng")[NarrativeInstructions.CreatorFile];
        var runner = new ConfiguredAgentRunner(profileStore);
        var request = new AgentRequest(AgentRole.PgCreator, instructions, Context("Vela studies clocks.",
            "Di che materiale è la torre di Larkport? Rispondi senza cambiare la descrizione."), schema, new(), view);
        var first = await runner.RunAsync(request, default);
        Assert.IsNotNull(first.Session);
        using var firstReply = JsonDocument.Parse(first.Output);
        StringAssert.Contains(firstReply.RootElement.GetProperty("message").GetString()!.ToLowerInvariant(), "green glass");
        Assert.AreEqual("", firstReply.RootElement.GetProperty("description").GetString());

        var updated = Context("Mira studies clocks.", "Espandi la descrizione in una frase usando il nome aggiornato.");
        var second = await runner.RunAsync(request with
        {
            Context = updated, Conversation = new(first.Session, updated)
        }, default);
        Assert.AreEqual(first.Session, second.Session);
        using var secondReply = JsonDocument.Parse(second.Output);
        StringAssert.Contains(secondReply.RootElement.GetProperty("description").GetString()!, "Mira");

        static string Context(string description, string message) => JsonSerializer.Serialize(new
        {
            targetLanguage = new { code = "eng", name = "English" },
            setting = "Larkport", settingDescription = "A port with distinctive architecture.",
            description, history = Array.Empty<string>(), message
        });
    }
}
