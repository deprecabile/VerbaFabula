using System.Text.Json;
using VerbaFabula.Core;
using static VerbaFabula.Agents.PermissionProbe;

namespace VerbaFabula.Agents;

internal static class ClaudeCodeEvents
{
    private const CliProvider Provider = CliProvider.ClaudeCode;

    internal static JsonElement ReadResult(CliOutput process, Guid? resume)
    {
        var fallback = new CliDiagnostic(CliFailure.Unknown, process.ExitCode == 0 ? null : process.ExitCode);
        JsonElement terminal = default;
        string? rejectedSession = null;
        bool disabled = false, conflict = false;
        try
        {
            using var lines = new StringReader(process.Output);
            while (lines.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var json = CliOutput.ParseJson(line);
                var item = json.RootElement;
                if (terminal.ValueKind != JsonValueKind.Undefined || Field(item, "type") is not { } type)
                    throw new JsonException();
                if (type == "result")
                {
                    terminal = item.Clone();
                    continue;
                }
                if (type == "assistant" && item.TryGetProperty("error", out var error) &&
                    error.ValueKind != JsonValueKind.Null && Field(item, "error") != "rate_limit")
                    conflict = true;
                if (type != "rate_limit_event") continue;
                if (!item.TryGetProperty("rate_limit_info", out var info) ||
                    Field(info, "status") != "rejected" || rejectedSession != null)
                {
                    if (rejectedSession != null || Field(info, "status") is not ("allowed" or "allowed_warning"))
                        conflict = true;
                    continue;
                }
                rejectedSession = Field(item, "session_id");
                if (!Guid.TryParseExact(rejectedSession, "D", out var session) || session == Guid.Empty ||
                    resume.HasValue && resume != session)
                    conflict = true;
                // Verified in 2.1.352. Never infer a credit problem from exit 1 or a model name.
                disabled = Field(info, "overageDisabledReason") == "org_level_disabled";
                if (disabled && info.TryGetProperty("overageEnabled", out var enabled) &&
                    enabled.ValueKind != JsonValueKind.False)
                    conflict = true;
            }
            if (terminal.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (!conflict && process.ExitCode is 0 or 1 && rejectedSession != null &&
                Field(terminal, "session_id") == rejectedSession && Field(terminal, "subtype") == "success" &&
                terminal.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True &&
                terminal.TryGetProperty("api_error_status", out var status) && status.ValueKind == JsonValueKind.Number &&
                status.TryGetInt32(out var http) && http == 429)
            {
                if (disabled) throw new AppException(new("agents.extraUsageDisabled", ("provider", "Claude Code")));
                throw new AppException(CliDiagnostics.Failure(Provider, new(CliFailure.RequestLimit)));
            }
        }
        catch (JsonException) when (process.ExitCode != 0)
        {
            // A partial stream does not override the exit status.
        }
        if (process.ExitCode != 0)
            throw new AppException(CliDiagnostics.Failure(Provider, fallback));
        return terminal;
    }
}
