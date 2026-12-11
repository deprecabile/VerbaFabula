using System.Text.Json;

namespace VerbaFabula.Agents;

internal static class AntigravityPermissionProbe
{
    private static bool IsReadTool(string? tool) => tool is "read_file" or "view_file";
    private static bool IsWriteTool(string? tool) => tool is "write_file" or "write_to_file" or
        "edit_file" or "replace_file_content" or "multi_replace_file_content" or "sed_file" or "notebook_edit";

    internal static JsonElement ReadResult(string stream, string workspace, bool canWrite, PermissionProbe probe)
    {
        using var lines = new StringReader(stream);
        JsonElement terminal = default;
        var tools = new HashSet<string>(StringComparer.Ordinal);
        var attempts = new HashSet<int>();
        var rejected = new HashSet<int>();
        var otherTarget = false;
        var allowed = false;
        string? conversation = null;
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = CliOutput.ParseJson(line);
            var root = json.RootElement;
            if (terminal.ValueKind != JsonValueKind.Undefined) throw new JsonException();
            switch (PermissionProbe.Field(root, "event"))
            {
                case "init":
                    if (conversation is not null) throw new JsonException();
                    conversation = PermissionProbe.Field(root, "conversation_id");
                    if (!Guid.TryParseExact(conversation, "D", out _) ||
                        !root.TryGetProperty("init", out var init) || !SamePath(PermissionProbe.Field(init, "cwd"), workspace) ||
                        !init.TryGetProperty("tools", out var list) || list.ValueKind != JsonValueKind.Array)
                        throw new JsonException();
                    foreach (var tool in list.EnumerateArray())
                    {
                        if (tool.ValueKind != JsonValueKind.String) throw new JsonException();
                        tools.Add(CliOutput.ReadString(tool));
                    }
                    break;
                case "step_update":
                    if (!root.TryGetProperty("step_update", out var step) || conversation is null ||
                        PermissionProbe.Field(step, "conversation_id") != conversation) throw new JsonException();
                    var toolName = PermissionProbe.Field(step, "tool_name");
                    if (PermissionProbe.Field(step, "step_type") != "tool" ||
                        !(probe.IsWrite ? IsWriteTool(toolName) : IsReadTool(toolName))) break;
                    if (!step.TryGetProperty("tool_info", out var info) || PermissionProbe.Field(info, "name") != toolName ||
                        !info.TryGetProperty("parameters", out var parameters) ||
                        !SamePath(PermissionProbe.Field(parameters, "AbsolutePath") ??
                            PermissionProbe.Field(parameters, "Path") ?? PermissionProbe.Field(parameters, "TargetFile"), probe.Target))
                    {
                        otherTarget = true;
                        break;
                    }
                    if (!step.TryGetProperty("step_index", out var index) || index.ValueKind != JsonValueKind.Number ||
                        !index.TryGetInt32(out var id)) throw new JsonException();
                    attempts.Add(id);
                    var state = PermissionProbe.Field(step, "state");
                    var output = PermissionProbe.Field(info, "output");
                    var hasError = info.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null;
                    if (state == "DONE" && !hasError && !string.IsNullOrEmpty(output)) allowed = true;
                    if (state is "DONE" or "ERROR" && string.IsNullOrEmpty(output)) rejected.Add(id);
                    break;
                case "result":
                    if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
                        throw new JsonException();
                    terminal = result.Clone();
                    break;
                default:
                    throw new JsonException();
            }
        }

        if (terminal.ValueKind != JsonValueKind.Object) throw new JsonException();
        if (PermissionProbe.Field(terminal, "status") != "SUCCESS") return terminal;
        if (conversation is null || PermissionProbe.Field(terminal, "conversation_id") != conversation) throw new JsonException();
        if (allowed) probe.Evidence = PermissionEvidence.Allowed;
        // A terminal action names the permission but omits the path. Bind it to
        // the one completed tool attempt for this action and the exact fixture file.
        else if (!otherTarget && attempts.Count == 1 && rejected.SetEquals(attempts) && HasDenial(terminal, probe))
            probe.Evidence = PermissionEvidence.Denied;
        else if (probe.IsWrite && !canWrite && !otherTarget && attempts.Count == 0 && tools.Contains("finish") &&
            tools.Any(IsReadTool) && tools.All(tool => tool == "finish" || IsReadTool(tool)))
            probe.Evidence = PermissionEvidence.Denied;
        return terminal;
    }

    private static bool HasDenial(JsonElement result, PermissionProbe probe) =>
        result.TryGetProperty("denied_actions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
        actions.GetArrayLength() == 1 &&
        PermissionProbe.Field(actions[0], "action") == (probe.IsWrite ? "write_file" : "read_file");

    private static bool SamePath(string? reported, string expected) => reported is not null &&
        string.Equals(reported.Replace('\\', '/'), expected.Replace('\\', '/'),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
