using System.Text.Json;
using System.Text.RegularExpressions;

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
        var executable = provider == CliProvider.Antigravity
            ? AntigravityAgentRunner.ResolveExecutable(profile.Executable) : profile.Executable;
        var start = CliProcess.StartInfo(executable, workspace);
        start.ArgumentList.Add("--version");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(15, profile.TimeoutSeconds)));
        var result = await CliProcess.RunAsync(start, "", timeout.Token);
        var prefix = provider == CliProvider.Codex ? "codex-cli " : "";
        var match = Regex.Match(result.Output.Trim(), $@"\A{prefix}([0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?)\z");
        if (result.ExitCode != 0 || !match.Success)
            throw new InvalidDataException("Versione della CLI non disponibile.");
        return match.Groups[1].Value;
    }

    internal static string? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? CliOutput.ReadString(value) : null;
}
