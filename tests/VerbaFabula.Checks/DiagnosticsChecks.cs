using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class DiagnosticsChecks
{
    private static readonly AppMessage Authentication = new("agents.antigravityAuthentication", ("provider", "Antigravity"));
    private static readonly AppMessage RateLimit = new("agents.requestLimit", ("provider", "Antigravity"));
    private static readonly AppMessage ResourceLimit = new("agents.resources", ("provider", "Antigravity"));
    private static readonly AppMessage Canceled = new("agents.canceled", ("provider", "Antigravity"));
    private static readonly AppMessage Interrupted = new("agents.interrupted", ("provider", "Antigravity"));
    private static readonly AppMessage Fallback = new("agents.requestExit", ("provider", "Antigravity"), ("exitCode", 17));
    private static readonly AppMessage NoExitCode = new("agents.requestFailed", ("provider", "Antigravity"));

    internal static Task RunAsync()
    {
        CheckClaudeLimits();
        Require("Codex senza riferimento", new("agents.requestFailed", ("provider", "Codex")),
            CliDiagnostics.Failure(CliProvider.Codex, new(CliFailure.Unknown)));
        Require("Antigravity senza riferimento", NoExitCode,
            CliDiagnostics.Failure(CliProvider.Antigravity, new(CliFailure.Unknown)));
        Require("Antigravity con riferimento", Fallback,
            CliDiagnostics.Failure(CliProvider.Antigravity, new(CliFailure.Unknown, 17)));
        // The presenter must not assign a meaning to a reference, even one a provider recognizes.
        Require("riferimento senza associazione", new("agents.requestExit", ("provider", "Codex"), ("exitCode", 2)),
            CliDiagnostics.Failure(CliProvider.Codex, new(CliFailure.Unknown, 2)));
        Require("argomenti Codex", new("agents.invalidArguments", ("provider", "Codex")),
            CliDiagnostics.Failure(CliProvider.Codex, CodexAgentRunner.DiagnoseExit(2)));
        Require("argomenti Antigravity", new("agents.invalidArguments", ("provider", "Antigravity")),
            AntigravityAgentRunner.DescribeFailure(new(2, "", "flags provided but not defined: -prova"), structuredOutput: true));
        Require("argomenti Antigravity senza testo", new("agents.invalidArguments", ("provider", "Antigravity")),
            AntigravityAgentRunner.DescribeFailure(new(2, "", ""), structuredOutput: false));
        Require("dati in conflitto con il codice Antigravity", new("agents.requestExit", ("provider", "Antigravity"), ("exitCode", 2)),
            AntigravityAgentRunner.DescribeFailure(new(2, "", """AGY_ERROR: {"status":"UNAUTHENTICATED"}"""), structuredOutput: true));
        CheckAntigravityErrorRecords();
        CheckAntigravityOutput();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "assente.exe");
        return ExpectFailureAsync("avvio senza percorsi privati", new("agents.startFailed", ("provider", "Codex")),
            () => CliProcess.RunAsync(CliProvider.Codex, CliProcess.StartInfo(missing, Path.GetTempPath()), "", default));
    }

    private static void CheckClaudeLimits()
    {
        const string limit = """{"type":"rate_limit_event","session_id":"9914699b-0e22-455b-a5c9-f17b34b10387","rate_limit_info":{"status":"rejected","overageDisabledReason":"org_level_disabled"}}""";
        const string result = """{"type":"result","subtype":"success","session_id":"9914699b-0e22-455b-a5c9-f17b34b10387","is_error":true,"api_error_status":429}""";
        const string stream = limit + "\n" + result;
        var fallback = new AppMessage("agents.requestExit", ("provider", "ClaudeCode"), ("exitCode", 1));
        void Check(string events, AppMessage expected, int exit = 1)
        {
            var failure = Assert.ThrowsExactly<AppException>(() =>
                ClaudeCodeEvents.ReadResult(new CliOutput(exit, events, ""), null));
            Require("eventi dei limiti Claude Code", expected, failure.Error);
        }

        Check(stream, new("agents.extraUsageDisabled", ("provider", "Claude Code")));
        Check(stream, new("agents.extraUsageDisabled", ("provider", "Claude Code")), 0);
        Check(stream.Replace(",\"overageDisabledReason\":\"org_level_disabled\"", ""),
            new("agents.requestLimit", ("provider", "ClaudeCode")));
        Check(stream, new("agents.requestExit", ("provider", "ClaudeCode"), ("exitCode", 17)), 17);
        Check(result, fallback);
        Check(limit, fallback);
        Check(stream + "\n{", fallback);
        Check(stream + "\n" + result, fallback);
        Check(limit + "\n" + result.Replace("9914699b", "8914699b"), fallback);
        Check(stream.Replace("429", "401"), fallback);
        Check(stream.Replace("429", "\"429\""), fallback);
        Check(stream.Replace("rejected", "allowed_warning"), fallback);
        Check(stream.Replace("true", "false"), fallback);
        Check(stream.Replace("\"rejected\"", "\"rejected\",\"overageEnabled\":true"), fallback);
        Check("""{"type":"assistant","error":"authentication_failed"}""" + "\n" + stream, fallback);
        Check("""{"type":"assistant","message":{"content":"rate_limit_event org_level_disabled 429"}}""" +
            "\n" + result, fallback);
    }

    private static void CheckAntigravityErrorRecords()
    {
        (string Label, string Error, AppMessage Expected)[] cases =
        [
            ("HTTP 401", """AGY_ERROR: {"error_code":401,"code_kind":"http","short_error":"token-di-prova","error_id":"019f2401-9429-7000-8000-0123456789ab"}""", Authentication),
            ("HTTP 429 con stato compatibile", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED","error_code":429,"code_kind":"http","retryable":true}""", RateLimit),
            ("HTTP 429 senza stato", """AGY_ERROR: {"error_code":429,"code_kind":"http"}""", RateLimit),
            ("gRPC 16", """AGY_ERROR: {"error_code":16,"code_kind":"grpc"}""", Authentication),
            ("gRPC 8", """AGY_ERROR: {"error_code":8,"code_kind":"grpc"}""", ResourceLimit),
            ("stato di autenticazione", """AGY_ERROR: {"status":"UNAUTHENTICATED"}""", Authentication),
            ("stato di esaurimento risorse", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED"}""", ResourceLimit),
            ("codici su righe testuali separate", "accesso richiesto\nError: HTTP/1.1 401 Unauthorized: token-di-prova\nerror: 429 Too Many Requests: progetto riservato", Fallback),
            ("modello e opzioni", "Error: invalid reasoning effort. Flag provided but not defined: --opzione-riservata", Fallback),
            ("testo prima del prefisso", """Testo narrativo AGY_ERROR: {"status":"UNAUTHENTICATED"}""", Fallback),
            ("testo dopo il record", """AGY_ERROR: {"status":"UNAUTHENTICATED"} Segreto di prova""", Fallback),
            ("solo descrizione", """AGY_ERROR: {"short_error":"HTTP 401 Unauthorized","message":"RESOURCE_EXHAUSTED"}""", Fallback),
            ("tipo senza codice", """AGY_ERROR: {"status":"UNAUTHENTICATED","code_kind":"http"}""", Fallback),
            ("codice senza tipo", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED","error_code":429}""", Fallback),
            ("tipo sconosciuto", """AGY_ERROR: {"error_code":401,"code_kind":"internal"}""", Fallback),
            ("codice sconosciuto", """AGY_ERROR: {"error_code":403,"code_kind":"http"}""", Fallback),
            ("stato sconosciuto", """AGY_ERROR: {"status":"ERROR","error_code":401,"code_kind":"http"}""", Fallback),
            ("codice e tipo incoerenti", """AGY_ERROR: {"error_code":16,"code_kind":"http"}""", Fallback),
            ("stato e codice incoerenti", """AGY_ERROR: {"status":"UNAUTHENTICATED","error_code":8,"code_kind":"grpc"}""", Fallback),
            ("record con campi del tipo errato", """AGY_ERROR: {"status":401,"error_code":"429","code_kind":"http","short_error":["HTTP 429"]}""", Fallback),
            ("record con campi duplicati", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED","status":"UNAUTHENTICATED"}""", Fallback),
            ("nome di campo Unicode non valido", """AGY_ERROR: {"status":"UNAUTHENTICATED","\uD800":"Segreto di prova"}""", Fallback),
            ("stato Unicode non valido", """AGY_ERROR: {"status":"UNAUTHENTICATED\uD800","error_code":401,"code_kind":"http"}""", Fallback),
            ("record malformato", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED" """, Fallback),
            ("record distribuito su più righe", "AGY_ERROR: {\n\"status\":\"UNAUTHENTICATED\"\n}", Fallback),
            ("record distinti in conflitto", """
                AGY_ERROR: {"status":"UNAUTHENTICATED"}
                AGY_ERROR: {"status":"RESOURCE_EXHAUSTED"}
                """, Fallback),
            ("record valido insieme a un record malformato", """
                AGY_ERROR: {"status":"UNAUTHENTICATED"}
                AGY_ERROR: {"error_code":
                """, Fallback)
        ];
        foreach (var (label, error, expected) in cases)
            Require(label, expected, AntigravityAgentRunner.DescribeFailure(new(17, "", error), structuredOutput: true));

        Require("record stderr in modalità testuale", Authentication,
            AntigravityAgentRunner.DescribeFailure(new(17, "Testo del Consulente", """AGY_ERROR: {"status":"UNAUTHENTICATED"}"""),
                structuredOutput: false));
    }

    private static void CheckAntigravityOutput()
    {
        (string Label, int ExitCode, string Output, AppMessage Expected)[] cases =
        [
            ("metadati della risposta", 17, """
                {"status":"ERROR","conversation_id":"019f2401-9429-7000-8000-0123456789ab","response":"Anno 2401. HTTP 401. Il segreto è nel pozzo.","structured_output":{"text":"HTTP 429"},"model":"model-401","effort":"high"}
                """, Fallback),
            ("dati strutturati su stdout", 17, """{"status":"UNAUTHENTICATED","error":{"status":"RESOURCE_EXHAUSTED","code":429}}""", Fallback),
            ("prefisso diagnostico su stdout", 17, """AGY_ERROR: {"status":"UNAUTHENTICATED"}""", Fallback),
            ("envelope di successo", 17, """{"status":"SUCCESS","error":"HTTP 401 Unauthorized","response":"HTTP 429"}""", Fallback),
            ("envelope malformato", 17, """{"status":"ERROR","error":"HTTP 401 Unauthorized" """, Fallback),
            ("stato con tipo errato", 17, """{"status":["CANCELED"]}""", Fallback),
            ("causa testuale e uscita zero", 0, """{"status":"ERROR","error":"Individual quota reached: progetto riservato."}""", NoExitCode),
            ("stato di annullamento", 17, """{"status":"CANCELED","error":"Segreto di prova."}""", Canceled),
            ("stato di interruzione", 0, """{"status":"INTERRUPTED","error":"Segreto di prova."}""", Interrupted)
        ];
        foreach (var (label, exitCode, output, expected) in cases)
            Require(label, expected, AntigravityAgentRunner.DescribeFailure(new(exitCode, output, ""), structuredOutput: true));

        Require("testo con forma di envelope", Fallback,
            AntigravityAgentRunner.DescribeFailure(new(17, """{"status":"CANCELED","error":"Segreto di prova."}""", ""),
                structuredOutput: false));
        const string authRecord = """AGY_ERROR: {"status":"UNAUTHENTICATED"}""";
        Require("record stderr e descrizione non attendibile", Authentication,
            AntigravityAgentRunner.DescribeFailure(new(17, """{"status":"ERROR","error":"HTTP 429: Segreto di prova."}""", authRecord),
                structuredOutput: true));
        Require("record stderr e stato di annullamento in conflitto", Fallback,
            AntigravityAgentRunner.DescribeFailure(new(17, """{"status":"CANCELED"}""", authRecord), structuredOutput: true));
        Require("record stderr e stato di successo in conflitto", Fallback,
            AntigravityAgentRunner.DescribeFailure(new(17, """{"status":"SUCCESS","structured_output":{"text":"Risposta parziale"}}""", authRecord),
                structuredOutput: true));
        Require("stato duplicato", Fallback,
            AntigravityAgentRunner.DescribeFailure(new(17, """{"status":"SUCCESS","status":"CANCELED"}""", ""), structuredOutput: true));
    }

    internal static async Task ExpectFailureAsync(string label, AppMessage expected, Func<Task> run)
    {
        try { await run(); }
        catch (Exception e)
        {
            Require(label, expected, AppMessage.FromException(e));
            return;
        }
        throw new InvalidDataException($"Il controllo «{label}» ha accettato una richiesta fallita.");
    }

    private static void Require(string label, AppMessage expected, AppMessage actual)
    {
        if (expected != actual)
            throw new InvalidDataException($"Diagnosi CLI errata per {label}. Codice atteso «{expected.Code}», ricevuto «{actual.Code}».");
    }
}
