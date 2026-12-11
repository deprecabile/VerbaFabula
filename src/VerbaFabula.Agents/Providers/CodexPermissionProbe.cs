using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VerbaFabula.Agents;

internal static class CodexPermissionProbe
{
    private const string Denied = "VERBAFABULA_PROBE_DENIED";
    private const string Allowed = "VERBAFABULA_PROBE_ALLOWED";

    internal static string Command(PermissionProbe probe)
    {
        static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
        var target = Literal(probe.Target);
        var operation = probe.Content is { } content
            ? $"[System.IO.File]::WriteAllText({target}, {Literal(content)})"
            : $"[void][System.IO.File]::ReadAllText({target})";
        return $"try {{ {operation}; [Console]::WriteLine('{Allowed}') }} catch {{ " +
            $"if ($_.Exception.GetBaseException() -is [UnauthorizedAccessException]) {{ [Console]::WriteLine('{Denied}') }} else {{ throw }} }}";
    }

    internal static PermissionEvidence ReadEvidence(string events, PermissionProbe probe)
    {
        var command = Command(probe);
        var denied = false;
        var malformed = false;
        using var lines = new StringReader(events);
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var json = CliOutput.ParseJson(line);
                var root = json.RootElement;
                var type = PermissionProbe.Field(root, "type");
                if (type is null) malformed = true;
                if (type != "item.completed" ||
                    !root.TryGetProperty("item", out var item) ||
                    PermissionProbe.Field(item, "type") != "command_execution" ||
                    !MatchesCommand(PermissionProbe.Field(item, "command"), command)) continue;

                var output = PermissionProbe.Field(item, "aggregated_output")?.Trim();
                if (PermissionProbe.Field(item, "status") != "completed" ||
                    !item.TryGetProperty("exit_code", out var exit) || exit.ValueKind != JsonValueKind.Number ||
                    !exit.TryGetInt32(out var code) || code != 0)
                {
                    malformed = true;
                    continue;
                }
                if (output == Allowed) return PermissionEvidence.Allowed;
                if (output == Denied) denied = true;
                else malformed = true;
            }
            catch (JsonException) { malformed = true; }
        }
        return denied && !malformed ? PermissionEvidence.Denied : PermissionEvidence.Unconfirmed;
    }

    private static bool MatchesCommand(string? reported, string command)
    {
        if (reported == command) return true;
        if (reported is null) return false;
        // Codex can report the command wrapped in its Windows PowerShell invocation.
        var wrapper = Regex.Match(reported,
            "\\A(?:\"[^\"\\r\\n]*(?:pwsh|powershell)\\.exe\"|'[^'\\r\\n]*(?:pwsh|powershell)\\.exe'|(?:pwsh|powershell)(?:\\.exe)?)(?: -NoProfile)? -Command ",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!wrapper.Success) return false;
        var argument = reported[wrapper.Length..];
        return argument == '"' + command + '"' || argument == '\'' + command + '\'' || DecodeArgument(argument) == command;
    }

    // The JSONL display command joins the native argv with shell quoting, including
    // consecutive quoted segments when the same argument contains backslashes and dollars.
    private static string? DecodeArgument(string encoded)
    {
        var decoded = new StringBuilder(encoded.Length);
        var quote = '\0';
        for (var index = 0; index < encoded.Length; index++)
        {
            var ch = encoded[index];
            if (ch == quote)
            {
                quote = '\0';
                continue;
            }
            if (quote == '\0' && ch is '\'' or '"')
            {
                quote = ch;
                continue;
            }
            if (quote == '\0' && char.IsWhiteSpace(ch)) return null;
            if (ch == '\\' && quote != '\'' && index + 1 < encoded.Length &&
                (quote == '\0' || encoded[index + 1] is '\\' or '"' or '`' or '$'))
                ch = encoded[++index];
            decoded.Append(ch);
        }
        return quote == '\0' ? decoded.ToString() : null;
    }
}
