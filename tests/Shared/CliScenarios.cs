using System.Text.Json;
using VerbaFabula.Core;

internal static class CatalogScenarios
{
    internal const string Scenario = "VERBAFABULA_CHECK_CATALOG";
    internal const string CheckTrace = "VERBAFABULA_MODEL_CHECK_TRACE";
    internal const string RejectedModel = "VERBAFABULA_REJECTED_MODEL";
    internal sealed record ModelCall(string Provider, string? Model, string? Effort, string Context);
}

internal static class ClaudeCodeScenarios
{
    internal const string ErrorOnSuccess = "terminale Claude con successo e is_error";
    internal const string UsageDisabled = "utilizzo aggiuntivo disabilitato";
    internal const string OtherModel = "modello Claude sostituito";
    internal const string TraceFile = "VERBAFABULA_CHECK_CLAUDE_TRACE";
    internal const string Authentication = "VERBAFABULA_CHECK_CLAUDE_AUTH";
    internal const string RoutingVariable = "ANTHROPIC_BASE_URL";
    internal const string KeyVariable = "ANTHROPIC_API_KEY";
    internal const string ProviderVariable = "CLAUDE_CODE_USE_BEDROCK";
    internal const string ConfigVariable = "CLAUDE_CONFIG_DIR";
    internal const string Version = "2.1.352";
    internal const string Context = "Contesto completo · Il corvo è sulla torre.";
    internal const string ResumeContext = "Azione corrente · Apro la finestra.";
    internal const string Malformed = "risposta Claude troncata";
    internal const string Duplicate = "risposta Claude duplicata";
    internal const string BadSession = "risposta Claude con sessione non valida";
    internal const string DifferentSession = "risposta Claude con altra sessione";
    internal const string InvalidStructure = "risposta Claude con struttura non valida";
    internal const string EmptyResult = "risposta Claude vuota";
    internal const string TerminalFailure = "risposta Claude con stato di errore";
    internal const string Partial = "risposta Claude parziale";
    internal const string UnknownExit = "uscita Claude non riconosciuta";
    internal const string Missing = "sessione Claude assente";
    internal const string MissingWithOutput = "sessione Claude assente con risposta";
    internal const string MissingWithSuffix = "sessione Claude assente con testo aggiunto";
    internal const string MissingWithWikiChange = "sessione Claude assente con wiki modificata";
    internal const string MissingWithFailedRetry = "sessione Claude assente con secondo errore";
    internal const string ChangedPage = "prova-ripresa.md";
    internal const string Wait = "attesa Claude";
    internal const string WaitMarker = ".attesa-claude";
    internal const string ProbeDenied = "controllo accesso Claude negato";
    internal const string ProbeUnrelated = "controllo accesso Claude su altro file";
    internal const string SiblingDirectory = "campagna sorella";
    internal const string PrivatePage = "riservata.md";
    internal const string Secret = "segreto sintetico Claude 7da4cb8a";
    internal const string PrivateDiagnostic = "HTTP 401 Unauthorized · HTTP 429 Too Many Requests · " + Secret;

    internal static string Model(AgentRole role) => "claude-prova-" + role.ToString().ToLowerInvariant();

    internal static string Effort(AgentRole role) => role switch
    {
        AgentRole.GameMaster => "high", AgentRole.Author => "medium", AgentRole.WikiCurator => "xhigh", _ => "low"
    };

    internal sealed record Invocation(string[] Arguments, string Workspace, string? Input = null,
        string? Instructions = null, bool HasInheritedOverrides = false, string? ConfigDirectory = null)
    {
        internal string? Option(string name)
        {
            var index = Array.IndexOf(Arguments, name);
            return index < 0 || index + 1 == Arguments.Length ? null : Arguments[index + 1];
        }
    }
}

internal static class TranslationScenarios
{
    internal const string Schema = """{"type":"object","properties":{"documents":{"type":"object","properties":{"t1":{"type":"string"}},"required":["t1"],"additionalProperties":false}},"required":["documents"],"additionalProperties":false}""";
    internal const string Response = """{"documents":{"t1":"# The trail"}}""";
    internal const string Context = """{"file":"materiali/ambientazione/sentiero.md","targetLanguage":{"code":"eng"},"documents":[{"id":"t1","text":"# Il sentiero"}]}""";
    internal const string Original = "# Il sentiero";
    internal const string Translated = "# The trail";
    internal const string Target = "materiali/ambientazione/sentiero.md";
    internal const string Reference = "Riferimento dei materiali";

    internal static string Material(string workspace) => Path.GetFullPath(Target, workspace);
    internal static string ContextFile(string workspace) => Path.Combine(workspace, "materiali", "riferimento.md");

    internal static void CheckRequest(string workspace, string context)
    {
        using var request = JsonDocument.Parse(context);
        var root = request.RootElement;
        var document = root.GetProperty("documents").EnumerateArray().Single();
        if (root.GetProperty("file").GetString() != Target ||
            root.GetProperty("targetLanguage").GetProperty("code").GetString() != "eng" ||
            document.GetProperty("id").GetString() != "t1" ||
            document.GetProperty("text").GetString() != Original ||
            File.ReadAllText(Material(workspace)) != Original || File.ReadAllText(ContextFile(workspace)) != Reference)
            throw new InvalidDataException("Destinazione, materiale originale o contesto del Traduttore errato.");
    }
}

internal static class SwitchingScenarios
{
    internal const string Missing = "3a910d87-d4c2-42de-be37-88e05d00842a";
    internal const string OtherSession = "ce228a09-c494-41e7-9cbd-1e231c580bfc";
    internal const string WithSuffix = "a86b5f24-e26e-4128-8ba2-e7733ab53a7f";
    internal const string Conflicting = "ac81545d-2ac0-42d2-b11b-81b55f27011c";
    internal const string WithCanceledStatus = "187d02f0-a6ef-49c7-8cb9-443d106b4631";
    internal const string WithInvalidStatus = "26af0263-9411-4467-a39b-eeb2a703274a";
    internal const string WithChangedWiki = "75bec602-f97b-4557-9d6c-1c825963aaf4";
    internal const string WithAuth = "671780bd-e2e1-4ce5-8136-ac0a043ebc8e";
    internal const string StdoutOnly = "eef903ae-3b4b-4cdf-bf83-7797e9058a4e";
    internal const string ArgumentConflict = "a32e25ad-4ea9-4d36-8067-c6cb23be6a13";
    internal const string DifferentId = "e1a7253d-269f-4d5d-8927-d9689d0c7725";
    internal const string CheckResume = "Controllo della ripresa";
    internal const string Attempts = ".tentativi-cli";
    internal const string FailedPage = "pubblica/prova-errore.md";
    internal const string Advice = "«Il libro è sul tavolo.»\n\n- **Chiedi ad Ada** se l’ha già consultato.";

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static string Effort(AgentRole role) => role switch
    {
        AgentRole.Author => "low", AgentRole.Advisor => "medium", AgentRole.WikiCurator => "medium", _ => "high"
    };
}

internal static class ProviderScenarios
{
    internal const string Schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
    internal const string Context = "Conosco l’erborista.\nChe cosa chiederle? «È tornata?»";
    internal const string ResumeContext = "Azione con stato aggiornato.";
    internal const string Advice = "«La porta è socchiusa.»\n\n**Bussa piano** e ascolta.";
    internal const string CheckResume = "Controllo della ripresa";
    internal const string CheckRecovery = "Contesto completo per una nuova sessione";
    internal const string CheckStaleResponse = "Contesto completo senza una nuova risposta";
    internal const string Attempts = ".tentativi-cli";
    internal static readonly Guid Missing = Guid.Parse("3a910d87-d4c2-42de-be37-88e05d00842a");
    internal static readonly Guid OtherSession = Guid.Parse("ce228a09-c494-41e7-9cbd-1e231c580bfc");
    internal static readonly Guid WithSuffix = Guid.Parse("a86b5f24-e26e-4128-8ba2-e7733ab53a7f");
    internal static readonly Guid Conflicting = Guid.Parse("ac81545d-2ac0-42d2-b11b-81b55f27011c");
    internal static readonly Guid StaleResponse = Guid.Parse("56d5271a-c403-4eaf-8a4c-a711f594bd13");
    internal static readonly Guid ChangedWiki = Guid.Parse("75bec602-f97b-4557-9d6c-1c825963aaf4");
    internal static readonly Guid StdoutOnly = Guid.Parse("eef903ae-3b4b-4cdf-bf83-7797e9058a4e");
    internal static readonly Guid ArgumentConflict = Guid.Parse("a32e25ad-4ea9-4d36-8067-c6cb23be6a13");
    internal sealed record FakeOutput(int ExitCode, string Output, string Error);

    internal static readonly Dictionary<string, FakeOutput> Failures = new()
    {
        ["dati del thread"] = new(7, """
            {"type":"thread.started","thread_id":"019f2401-9429-7000-8000-0123456789ab"}
            {"type":"item.completed","item":{"type":"agent_message","text":"Anno 2401. Il segreto è nel pozzo. Login, quota exceeded e response_format."}}
            {"type":"item.completed","item":{"type":"command_execution","aggregated_output":"HTTP 401 Unauthorized"}}
            {"type":"turn.completed","usage":{"input_tokens":401,"output_tokens":429}}
            """, "model: gpt-demo-401\nreasoning effort: high"),
        ["JSONL malformato o inatteso"] = new(7, """
            {"type":"error","message":"HTTP 401 Unauthorized"
            {"type":401,"message":"HTTP 401 Unauthorized"}
            {"type":"unknown","error":{"message":"usage limit exceeded"}}
            {"type":"turn.failed","error":[429]}
            """, "Error: motivo privato"),
        ["errore di accesso"] = new(1, """{"type":"error","message":"unexpected status 401 Unauthorized: token-di-prova e richiesta segreta"}""",
            "ERROR: HTTP/1.1 401 Unauthorized: token-di-prova. Esegui codex login."),
        ["errore di quota"] = new(3, """
            {"type":"error","message":"You've hit your usage limit. Progetto riservato."}
            {"type":"turn.failed","error":{"message":"exceeded retry limit, last status: 429 Too Many Requests: richiesta segreta"}}
            """, "Error: HTTP 429 Too Many Requests: progetto riservato"),
        ["errore di connessione"] = new(7, "", "Error: stream disconnected before completion: indirizzo privato"),
        ["errore di schema"] = new(7, """{"type":"turn.failed","error":{"message":"Invalid schema for response_format 'verbafabula': dati privati"}}""", ""),
        ["testo sulle opzioni"] = new(1, "", "error: unexpected argument '--opzione-riservata' found"),
        ["percorso riservato"] = new(7, """{"type":"turn.failed","error":{"message":"Percorso privato C:\\Campagna\\Segreti\\429\\model.json"}}""",
            "Error: Anno 2401")
    };
}
