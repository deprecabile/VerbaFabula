using System.Text.Json;
using System.Text.RegularExpressions;

namespace VerbaFabula.Agents;

internal static partial class CliDiagnostics
{
    private enum Failure { Authentication, RateLimit, Connection, Schema, UnsupportedOptions, Model }

    internal static string DescribeCodexFailure(CliOutput result)
    {
        var failure = ReadCodexFailure(result.Output) ?? ReadPlainFailure(result.Error, CliProvider.Codex);
        return failure switch
        {
            Failure.Authentication => "Codex richiede l’accesso. Esegui codex login e riprova.",
            Failure.RateLimit => "Codex ha raggiunto il limite di utilizzo. Riprova più tardi.",
            Failure.Connection => "Codex non riesce a raggiungere il servizio. Verifica la connessione e riprova.",
            Failure.Schema => "Il servizio Codex ha rifiutato lo schema della risposta di gioco.",
            Failure.UnsupportedOptions => "La CLI Codex installata non supporta le opzioni richieste. Controlla la versione di codex.exe.",
            _ => $"Codex si è interrotto (codice {result.ExitCode}). Verifica l’accesso con codex login status e le impostazioni del modello."
        };
    }

    internal static string DescribeAntigravityFailure(CliOutput result, bool structuredOutput)
    {
        var failure = ReadAntigravityStderr(result.Error)
            ?? (structuredOutput ? ReadAntigravityEnvelope(result.Output) : null)
            ?? ReadPlainFailure(result.Error, CliProvider.Antigravity);
        return failure switch
        {
            Failure.Authentication => "Antigravity richiede l’accesso. Avvia agy nel terminale, accedi e riprova.",
            Failure.RateLimit => "Antigravity ha raggiunto il limite di utilizzo. Riprova più tardi.",
            Failure.UnsupportedOptions => "La CLI Antigravity ha rifiutato le opzioni richieste. Verifica la versione di agy.",
            Failure.Model => "Antigravity ha rifiutato il modello o il livello di ragionamento. Controlla le Impostazioni IA.",
            _ => $"Antigravity non ha completato la richiesta (codice {result.ExitCode}). Verifica l’accesso con agy e le Impostazioni IA."
        };
    }

    private static Failure? ReadCodexFailure(string stdout)
    {
        // JSONL also contains conversation IDs, model output and tool data.
        Failure? error = null;
        Failure? failedTurn = null;
        using var lines = new StringReader(stdout);
        while (lines.ReadLine() is { } line)
        {
            if (!line.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
            using var json = TryReadJson(line);
            if (json is null) continue;
            var root = json.RootElement;
            switch (ReadString(root, "type"))
            {
                case "error":
                    error = ClassifyError(root, CliProvider.Codex) ?? error;
                    break;
                case "turn.failed":
                    failedTurn = ClassifyError(ReadProperty(root, "error"), CliProvider.Codex) ?? failedTurn;
                    break;
            }
        }
        return failedTurn ?? error;
    }

    private static Failure? ReadAntigravityEnvelope(string stdout)
    {
        using var json = TryReadJson(stdout);
        if (json is null) return null;
        var root = json.RootElement;
        return ReadString(root, "status") is "ERROR" or "FAILED" or "FAILURE"
            ? ClassifyError(ReadProperty(root, "error"), CliProvider.Antigravity) : null;
    }

    private static Failure? ReadAntigravityStderr(string stderr)
    {
        const string prefix = "AGY_ERROR:";
        using var lines = new StringReader(stderr);
        while (lines.ReadLine()?.TrimStart() is { } line)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            using var json = TryReadJson(line[prefix.Length..]);
            if (json is null) continue;
            var root = json.RootElement;
            var code = ReadInt(root, "error_code");
            var status = ReadString(root, "code_kind") switch
            {
                "http" => ClassifyHttp(code),
                "grpc" => code switch { 16 => Failure.Authentication, 8 => Failure.RateLimit, _ => null },
                _ => null
            };
            var failure = ClassifyCode(ReadString(root, "status"), CliProvider.Antigravity)
                ?? status ?? ClassifyMessage(ReadString(root, "short_error"), CliProvider.Antigravity);
            if (failure.HasValue) return failure;
        }
        return null;
    }

    private static Failure? ClassifyError(JsonElement error, CliProvider provider)
    {
        if (error.ValueKind == JsonValueKind.String) return ClassifyMessage(error.GetString(), provider);
        return ClassifyCode(ReadString(error, "status"), provider)
            ?? ClassifyCode(ReadString(error, "code"), provider)
            ?? ClassifyHttp(ReadInt(error, "code"))
            ?? ClassifyMessage(ReadString(error, "message"), provider);
    }

    private static Failure? ReadPlainFailure(string stderr, CliProvider provider)
    {
        using var lines = new StringReader(stderr);
        while (lines.ReadLine() is { } line)
        {
            var failure = ClassifyMessage(line, provider);
            if (failure.HasValue) return failure;
        }
        return null;
    }

    private static Failure? ClassifyMessage(string? message, CliProvider provider)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var text = ErrorPrefix().Replace(message.TrimStart(), "", 1);
        var status = HttpStatus().Match(text);
        if (status.Success && int.TryParse(status.Groups["code"].ValueSpan, out var code) &&
            ClassifyHttp(code) is { } httpFailure)
            return httpFailure;
        if (AuthenticationError().IsMatch(text)) return Failure.Authentication;
        if (RateLimitError().IsMatch(text)) return Failure.RateLimit;
        if (provider == CliProvider.Codex)
        {
            if (CodexConnectionError().IsMatch(text)) return Failure.Connection;
            if (CodexSchemaError().IsMatch(text)) return Failure.Schema;
            if (CodexOptionError().IsMatch(text)) return Failure.UnsupportedOptions;
        }
        else
        {
            if (AntigravityOptionError().IsMatch(text)) return Failure.UnsupportedOptions;
            if (AntigravityModelError().IsMatch(text)) return Failure.Model;
        }
        return null;
    }

    private static Failure? ClassifyHttp(int? code) => code switch
    {
        401 => Failure.Authentication,
        429 => Failure.RateLimit,
        _ => null
    };

    private static Failure? ClassifyCode(string? code, CliProvider provider) => code?.ToLowerInvariant() switch
    {
        "401" or "unauthenticated" or "unauthorized" or "invalid_api_key" => Failure.Authentication,
        "429" or "resource_exhausted" or "insufficient_quota" or "rate_limit_exceeded" or "usage_limit_reached" => Failure.RateLimit,
        "model_not_found" or "invalid_model" or "unsupported_model" or "invalid_reasoning_effort"
            when provider == CliProvider.Antigravity => Failure.Model,
        _ => null
    };

    private static JsonDocument? TryReadJson(string text)
    {
        try { return JsonDocument.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static JsonElement ReadProperty(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static string? ReadString(JsonElement parent, string name) =>
        ReadProperty(parent, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? ReadInt(JsonElement parent, string name) =>
        ReadProperty(parent, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    // Match whole diagnostic phrases or contextual HTTP codes at the start of the message.
    // The remaining text may include campaign content, paths or credentials.
    private const RegexOptions MatchOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:(?:error|api error(?: \(attempt \d+\))?):[ \t]*){1,2}", MatchOptions)]
    private static partial Regex ErrorPrefix();

    [GeneratedRegex(@"^(?:(?:unexpected status(?: code)?|http(?:/\d(?:\.\d)?)?(?: (?:error|status(?: code)?))?|status code|exceeded retry limit, last status)(?:\s*[:=]\s*|\s+)(?<code>[45][0-9]{2})(?=$|[\s:.,(])|(?<code>401)(?=\s+unauthorized\b)|(?<code>429)(?=\s+too many requests\b))", MatchOptions)]
    private static partial Regex HttpStatus();

    [GeneratedRegex(@"^(?:(?:you are )?not (?:logged in|authenticated)(?: to (?:codex|antigravity))?|(?:login|authentication) required|authentication failed|invalid api key|unauthenticated|unauthorized)(?=$|[.:!]| \(code \d+\))|^(?:please )?(?:sign in|log in)(?: again)? to (?:continue|use (?:codex|antigravity))\b", MatchOptions)]
    private static partial Regex AuthenticationError();

    [GeneratedRegex(@"^(?:(?:rate|usage) limit (?:exceeded|reached)|quota exceeded|individual quota reached|resource_exhausted|rate_limit_exceeded|you(?:'ve|’ve| have) hit your usage limit|you exceeded your current quota)(?=$|[\s.:!,])", MatchOptions)]
    private static partial Regex RateLimitError();

    [GeneratedRegex(@"^(?:stream disconnected|error sending request|connection refused)(?=$|[\s.:!])", MatchOptions)]
    private static partial Regex CodexConnectionError();

    [GeneratedRegex(@"^(?:invalid schema|(?:invalid|unsupported) ['`""]?response_format['`""]?)(?=$|[\s.:!])", MatchOptions)]
    private static partial Regex CodexSchemaError();

    [GeneratedRegex(@"^(?:unexpected argument|unknown feature)(?=$|[\s.:!])", MatchOptions)]
    private static partial Regex CodexOptionError();

    [GeneratedRegex(@"^(?:flag needs an argument|flag provided but not defined)(?=$|[\s.:!])", MatchOptions)]
    private static partial Regex AntigravityOptionError();

    [GeneratedRegex(@"^(?:invalid (?:model selection|model|(?:reasoning )?effort)|unsupported (?:model|(?:reasoning )?effort)|unknown model|model (?:not found|unavailable))(?=$|[\s.:!])", MatchOptions)]
    private static partial Regex AntigravityModelError();
}
