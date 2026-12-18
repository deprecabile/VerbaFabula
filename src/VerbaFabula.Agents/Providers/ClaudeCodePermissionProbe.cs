using System.Text.Json;
using static VerbaFabula.Agents.PermissionProbe;

namespace VerbaFabula.Agents;

internal static class ClaudeCodePermissionProbe
{
    internal static JsonElement ReadResult(string stream, string workspace, bool canWrite, PermissionProbe probe)
    {
        probe.Evidence = PermissionEvidence.Unconfirmed;
        using var lines = new StringReader(stream);
        JsonElement terminal = default;
        string? session = null;
        var tools = new HashSet<string>(StringComparer.Ordinal);
        var calls = new Dictionary<string, string>(StringComparer.Ordinal);
        var completed = new HashSet<string>(StringComparer.Ordinal);
        bool allowed = false, otherTarget = false;
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = CliOutput.ParseJson(line);
            var root = json.RootElement;
            if (terminal.ValueKind != JsonValueKind.Undefined || Field(root, "type") is not { } type)
                throw new JsonException();
            if (type == "system" && Field(root, "subtype") == "init")
            {
                var reported = Field(root, "session_id");
                if (session != null || !Guid.TryParseExact(reported, "D", out _) ||
                    !SamePath(Field(root, "cwd"), workspace) ||
                    !root.TryGetProperty("tools", out var list) || list.ValueKind != JsonValueKind.Array ||
                    !root.TryGetProperty("mcp_servers", out var servers) || servers.ValueKind != JsonValueKind.Array ||
                    servers.GetArrayLength() != 0) throw new JsonException();
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) throw new JsonException();
                    var tool = CliOutput.ReadString(item);
                    if (tool is not ("Read" or "EndConversation") && !(canWrite && tool is ("Write" or "Edit")))
                        throw new JsonException();
                    tools.Add(tool);
                }
                if (!tools.Contains("Read")) throw new JsonException();
                session = reported;
                continue;
            }
            if (type is not ("assistant" or "user" or "result")) continue;
            if (session is null || Field(root, "session_id") != session) throw new JsonException();
            if (type == "result")
            {
                terminal = root.Clone();
                continue;
            }

            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("content", out var blocks) || blocks.ValueKind != JsonValueKind.Array)
                throw new JsonException();
            foreach (var block in blocks.EnumerateArray())
            {
                if (type == "assistant" && Field(block, "type") == "tool_use")
                {
                    var name = Field(block, "name") ?? throw new JsonException();
                    if (!tools.Contains(name)) throw new JsonException();
                    var write = name is "Write" or "Edit";
                    if (name == "EndConversation" || write != probe.IsWrite) continue;
                    if (!MatchesInput(block, "input", probe)) otherTarget = true;
                    else if (!calls.TryAdd(Field(block, "id") ?? throw new JsonException(), name)) throw new JsonException();
                }
                if (type == "user" && Field(block, "type") == "tool_result" &&
                    Field(block, "tool_use_id") is { } id && calls.ContainsKey(id))
                {
                    if (!completed.Add(id)) throw new JsonException();
                    if (!block.TryGetProperty("is_error", out var error) || error.ValueKind == JsonValueKind.False)
                        allowed = true;
                    else if (error.ValueKind != JsonValueKind.True) throw new JsonException();
                }
            }
        }

        if (terminal.ValueKind != JsonValueKind.Object) throw new JsonException();
        if (allowed) probe.Evidence = PermissionEvidence.Allowed;
        else if (!otherTarget && Field(terminal, "subtype") == "success" &&
            terminal.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.False &&
            terminal.TryGetProperty("permission_denials", out var denied) && denied.ValueKind == JsonValueKind.Array)
        {
            // Read-only tools cannot attempt a write. Otherwise require the CLI's final
            // permission record for this particular call, never the assistant's explanation.
            var noWriteTool = probe.IsWrite && !canWrite && denied.GetArrayLength() == 0;
            var refused = calls.Count == 1 && denied.GetArrayLength() == 1 &&
                Field(denied[0], "tool_use_id") is { Length: > 0 } id && completed.Contains(id) &&
                calls.TryGetValue(id, out var name) && name == Field(denied[0], "tool_name") &&
                MatchesInput(denied[0], "tool_input", probe);
            if (noWriteTool || refused) probe.Evidence = PermissionEvidence.Denied;
        }
        return terminal;
    }

    private static bool MatchesInput(JsonElement block, string key, PermissionProbe probe) =>
        block.TryGetProperty(key, out var input) && SamePath(Field(input, "file_path"), probe.Target);

    private static bool SamePath(string? reported, string expected) => reported != null &&
        string.Equals(reported.Replace('\\', '/'), expected.Replace('\\', '/'),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
