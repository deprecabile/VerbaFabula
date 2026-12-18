using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

internal enum PermissionEvidence { Unconfirmed, Denied, Allowed }

internal sealed class PermissionProbe(string target, string? content = null)
{
    internal string Target { get; } = Path.GetFullPath(target);
    internal string? Content { get; } = content;
    internal bool IsWrite => Content is not null;
    internal PermissionEvidence Evidence { get; set; }

    internal static async Task<string> ReadVersionAsync(CliProvider provider, CliProfile profile, string workspace, CancellationToken ct)
    {
        var start = provider == CliProvider.ClaudeCode
            ? ClaudeCodeAgentRunner.CleanStartInfo(profile.Executable, workspace)
            : CliProcess.StartInfo(profile.Executable, workspace);
        start.ArgumentList.Add("--version");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(15, profile.TimeoutSeconds)));
        var result = await CliProcess.RunAsync(provider, start, "", timeout.Token);
        return ParseVersion(provider, result);
    }

    internal static string ParseVersion(CliProvider provider, CliOutput result)
    {
        if (result.ExitCode != 0)
            throw new AppException(CliDiagnostics.Failure(provider, new(CliFailure.Unknown, result.ExitCode)));
        var prefix = provider == CliProvider.Codex ? "codex-cli " : "";
        var suffix = provider == CliProvider.ClaudeCode ? @" \(Claude Code\)" : "";
        var match = Regex.Match(result.Output.Trim(), $@"\A{prefix}([0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?){suffix}\z");
        if (!match.Success)
            throw new AppException(new("agents.versionUnavailable", ("provider", provider.ToString())));
        return match.Groups[1].Value;
    }

    internal static string? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? CliOutput.ReadString(value) : null;
}
