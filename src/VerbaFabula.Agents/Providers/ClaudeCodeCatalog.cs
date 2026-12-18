using System.Text.Json;

namespace VerbaFabula.Agents;

internal static class ClaudeCodeCatalog
{
    internal static Task<IReadOnlyList<CliModel>> ReadModelsAsync(string executable, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        // Only initialize the control channel. No user message, tools or persistent session.
        var input = JsonSerializer.Serialize(new
        {
            type = "control_request", request_id = id, request = new { subtype = "initialize", hooks = new { } }
        }) + "\n";
        return ModelCatalog.ReadAsync(CliProvider.ClaudeCode, executable,
            ["-p", "--tools", "", "--permission-mode", "dontAsk", "--no-session-persistence",
             "--input-format", "stream-json", "--output-format", "stream-json", "--verbose"],
            output => Parse(output, id), ct, input: input, startInfo: ClaudeCodeAgentRunner.StartInfo);
    }

    private static List<CliModel> Parse(string stream, string id)
    {
        using var lines = new StringReader(stream);
        List<CliModel>? models = null;
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = CliOutput.ParseJson(line);
            var root = json.RootElement;
            if (root.GetProperty("type").GetString() != "control_response") continue;
            var envelope = root.GetProperty("response");
            if (envelope.GetProperty("request_id").GetString() != id) continue;
            if (models != null || envelope.GetProperty("subtype").GetString() != "success")
                throw new JsonException();
            models = ParseModels(envelope.GetProperty("response").GetProperty("models"));
        }
        return models ?? throw new JsonException();
    }

    private static List<CliModel> ParseModels(JsonElement entries)
    {
        var choices = new List<CliModel>();
        var versions = new List<CliModel>();
        string? defaultId = null;
        foreach (var item in entries.EnumerateArray())
        {
            var value = CliOutput.ReadString(item.GetProperty("value"));
            if (value == "default")
            {
                defaultId = PermissionProbe.Field(item, "resolvedModel");
                continue; // The common selector already offers the CLI default.
            }
            var name = CliOutput.ReadString(item.GetProperty("displayName"));
            var resolved = item.TryGetProperty("resolvedModel", out var target) && target.ValueKind != JsonValueKind.Null
                ? CliOutput.ReadString(target) : null;
            if (resolved != null && ModelCatalog.InvalidToken(resolved)) throw new JsonException();
            var efforts = item.TryGetProperty("supportedEffortLevels", out var levels) &&
                levels.ValueKind != JsonValueKind.Null &&
                (!item.TryGetProperty("supportsEffort", out var enabled) || enabled.GetBoolean())
                ? levels.EnumerateArray().Select(CliOutput.ReadString).Distinct().ToArray() : [];
            var kind = resolved == null ? CliModelKind.Listed :
                resolved == value ? CliModelKind.Version : CliModelKind.Alias;
            choices.Add(new(value, name, efforts) { Kind = kind, ResolvedId = resolved });
            if (kind == CliModelKind.Alias)
                versions.Add(new(resolved!, name, efforts) { Kind = CliModelKind.Version, ResolvedId = resolved });
        }
        // Prefer the CLI's own explicit entry when it also appears as an alias target.
        var listed = choices.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        choices.AddRange(versions.Where(m => listed.Add(m.Id)));
        int index = choices.FindIndex(m => m.Id == defaultId);
        if (index >= 0) choices[index] = choices[index] with { IsDefault = true };
        return choices;
    }
}
