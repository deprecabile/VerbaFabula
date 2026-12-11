using VerbaFabula.Agents;

internal static class DiagnosticsChecks
{
    private const string CodexAuthentication = "Codex richiede l’accesso. Esegui codex login e riprova.";
    private const string CodexRateLimit = "Codex ha raggiunto il limite di utilizzo. Riprova più tardi.";
    private const string CodexConnection = "Codex non riesce a raggiungere il servizio. Verifica la connessione e riprova.";
    private const string CodexSchema = "Il servizio Codex ha rifiutato lo schema della risposta di gioco.";
    private const string CodexOptions = "La CLI Codex installata non supporta le opzioni richieste. Controlla la versione di codex.exe.";
    private const string CodexFallback = "Codex si è interrotto (codice 17). Verifica l’accesso con codex login status e le impostazioni del modello.";
    private const string AntigravityAuthentication = "Antigravity richiede l’accesso. Avvia agy nel terminale, accedi e riprova.";
    private const string AntigravityRateLimit = "Antigravity ha raggiunto il limite di utilizzo. Riprova più tardi.";
    private const string AntigravityModel = "Antigravity ha rifiutato il modello o il livello di ragionamento. Controlla le Impostazioni IA.";
    private const string AntigravityOptions = "La CLI Antigravity ha rifiutato le opzioni richieste. Verifica la versione di agy.";
    private const string AntigravityFallback = "Antigravity non ha completato la richiesta (codice 17). Verifica l’accesso con agy e le Impostazioni IA.";

    internal static Task RunAsync()
    {
        CheckCodex();
        CheckAntigravity();
        return Task.CompletedTask;
    }

    private static void CheckCodex()
    {
        (string Label, string Output, string Error, string Expected)[] cases =
        [
            ("ID, data e metadati", """
                {"type":"thread.started","thread_id":"019f2401-9429-7000-8000-0123456789ab"}
                {"type":"item.completed","item":{"type":"agent_message","text":"Anno 2401. Il segreto è nel pozzo. Login, quota exceeded e response_format."}}
                {"type":"item.completed","item":{"type":"command_execution","aggregated_output":"HTTP 401 Unauthorized"}}
                {"type":"turn.completed","usage":{"input_tokens":401,"output_tokens":429}}
                """, "model: gpt-demo-401\nreasoning effort: high", CodexFallback),
            ("diagnostica testuale su stdout", "Error: unexpected status 401 Unauthorized", "", CodexFallback),
            ("testo narrativo su stderr", "", "Il registro indica Anno 2401 e stanza 429. Si parla di rate limit e login.", CodexFallback),
            ("testo estraneo con prefisso error", "", "Error: dati privati con HTTP 401 e invalid schema.", CodexFallback),
            ("numeri, parole e identificatori isolati", "", "Error: 401\nError: 429\nHTTP 4010\nHTTP 429-abc\nError: response_format", CodexFallback),
            ("guasto senza categoria", """{"type":"turn.failed","error":{"message":"Percorso privato C:\\Campagna\\Segreti\\429\\model.json"}}""",
                "Error: Anno 2401", CodexFallback),
            ("JSONL malformato o sconosciuto", """
                {"type":"error","message":"HTTP 401 Unauthorized"
                {"type":401,"message":"HTTP 401 Unauthorized"}
                {"type":"unknown","error":{"message":"usage limit exceeded"}}
                {"type":"turn.failed","error":[429]}
                """, "Error: motivo privato", CodexFallback),
            ("evento Codex di autenticazione con dati riservati",
                """{"type":"error","message":"unexpected status 401 Unauthorized: token-di-prova e richiesta segreta"}""",
                "Error: HTTP 429 Too Many Requests", CodexAuthentication),
            ("errore terminale e riga JSONL malformata", """
                {"type":"error",}
                {"type":"error","message":"stream disconnected before completion"}
                {"type":"turn.failed","error":{"message":"exceeded retry limit, last status: 429 Too Many Requests: richiesta segreta"}}
                """, "", CodexRateLimit),
            ("accesso su stderr", "", "ERROR: HTTP/1.1 401 Unauthorized: token-di-prova", CodexAuthentication),
            ("limite di utilizzo Codex", """{"type":"error","message":"You've hit your usage limit. Progetto riservato."}""", "", CodexRateLimit),
            ("HTTP 429 su stderr", "", "Error: HTTP error: 429 Too Many Requests: progetto riservato", CodexRateLimit),
            ("connessione", "", "Error: stream disconnected before completion: indirizzo privato", CodexConnection),
            ("schema JSON", """{"type":"turn.failed","error":{"message":"Invalid schema for response_format 'verbafabula': dati privati"}}""",
                "", CodexSchema),
            ("opzioni CLI", "", "error: unexpected argument '--opzione-riservata' found", CodexOptions)
        ];
        foreach (var (label, output, error, expected) in cases)
            Require(label, expected, CliDiagnostics.DescribeCodexFailure(new(17, output, error)));
    }

    private static void CheckAntigravity()
    {
        (string Label, string Output, string Error, string Expected)[] cases =
        [
            ("ID, dati e metadati", """
                {"status":"ERROR","conversation_id":"019f2401-9429-7000-8000-0123456789ab","error":"Problema sconosciuto","response":"Anno 2401. HTTP 401. Il segreto è nel pozzo.","structured_output":{"text":"HTTP 429"},"model":"model-401","effort":"high"}
                """, "model: gemini-429\nreasoning effort: high", AntigravityFallback),
            ("solo metadati", """{"status":"ERROR","model":"invalid_model","reasoning_effort":"high","error_id":"429"}""",
                "", AntigravityFallback),
            ("envelope di successo", """{"status":"SUCCESS","error":"HTTP 401 Unauthorized","response":"HTTP 429"}""",
                "", AntigravityFallback),
            ("envelope con stato sconosciuto", """{"status":"WAITING","error":{"status":"RESOURCE_EXHAUSTED","code":429}}""",
                "", AntigravityFallback),
            ("envelope malformato", """{"status":"ERROR","error":"HTTP 401 Unauthorized" """,
                """AGY_ERROR: {"status":401,"error_code":"429","code_kind":"http","short_error":["HTTP 429"]}""", AntigravityFallback),
            ("envelope con campi del tipo errato", """{"status":["ERROR"],"error":{"code":401}}""", "", AntigravityFallback),
            ("diagnostica stderr malformata", "", """AGY_ERROR: {"status":"RESOURCE_EXHAUSTED" """, AntigravityFallback),
            ("numeri e parole fuori contesto", "", "Error: Anno 2401, stanza 429, model, effort, authentication, login e sign in.", AntigravityFallback),
            ("metadati nella descrizione dell’errore", """{"status":"ERROR","error":"Model metadata: effort high, login model-401."}""",
                "Error: modello di prova 429", AntigravityFallback),
            ("errore quota API", """{"status":"ERROR","error":"API error (attempt 3): RESOURCE_EXHAUSTED (code 429): progetto riservato"}""",
                "", AntigravityRateLimit),
            ("errore JSON con stato FAILED", """{"status":"FAILED","error":{"message":"unauthenticated","code":401}}""",
                "", AntigravityAuthentication),
            ("errore JSON con stato FAILURE", """{"status":"FAILURE","error":{"status":"RESOURCE_EXHAUSTED","message":"progetto riservato"}}""",
                "", AntigravityRateLimit),
            ("selezione modello Antigravity", """
                {"status":"ERROR","error":"invalid model selection (--model \"modello-privato\" --effort \"low\"): model modello-privato is not recognized as a known model or custom model in settings\n Available models:"}
                """, "", AntigravityModel),
            ("effort non valido", "", "error: invalid reasoning effort: impostazione privata", AntigravityModel),
            ("codice HTTP in AGY_ERROR", "", """
                AGY_ERROR: {"short_error":"progetto riservato","status":"RESOURCE_EXHAUSTED","error_code":429,"code_kind":"http","retryable":true,"error_id":"019f2401-9429-7000-8000-0123456789ab"}
                """, AntigravityRateLimit),
            ("codice gRPC in AGY_ERROR", "", """
                AGY_ERROR: {"short_error":"token-di-prova","error_code":16,"code_kind":"grpc","retryable":false}
                """, AntigravityAuthentication),
            ("fallback a stderr dopo JSON malformato", "{malformato", "AGY_ERROR: {\nerror: HTTP status code: 401", AntigravityAuthentication),
            ("codice HTTP 429 su stderr", "", "error: 429 Too Many Requests: progetto riservato", AntigravityRateLimit),
            ("accesso richiesto su stderr", "", "error: please sign in to use Antigravity.", AntigravityAuthentication),
            ("opzioni CLI", "", "flag provided but not defined: --opzione-riservata", AntigravityOptions)
        ];
        foreach (var (label, output, error, expected) in cases)
            Require(label, expected, CliDiagnostics.DescribeAntigravityFailure(new(17, output, error), structuredOutput: true));

        var textFailure = new CliOutput(17, """{"status":"ERROR","error":"HTTP 401 Unauthorized"}""", "");
        Require("risposta testuale dal contenuto simile a un envelope", AntigravityFallback,
            CliDiagnostics.DescribeAntigravityFailure(textFailure, structuredOutput: false));
        Require("errore Antigravity JSON con codice di uscita zero", AntigravityRateLimit,
            CliDiagnostics.DescribeAntigravityFailure(new(0, """{"status":"ERROR","error":"Individual quota reached."}""", ""),
                structuredOutput: true));
    }

    private static void Require(string label, string expected, string actual)
    {
        // Full equality also verifies that private input is never echoed in the error.
        if (expected != actual)
            throw new InvalidDataException($"Diagnosi CLI errata per {label}. Attesa «{expected}», ricevuta «{actual}».");
    }
}
