using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed record CliDefinition(CliProvider Id, string Name, string Executable,
    Environment.SpecialFolder Folder, string Subdirectory,
    Func<string, CancellationToken, Task<IReadOnlyList<CliModel>>> ReadModelsAsync,
    Func<CliProfile, AgentRequest, CancellationToken, Task<AgentResult>> RunAsync);

public static class CliRegistry
{
    // Registration order also determines the fallback when the preferred CLI is missing.
    public static IReadOnlyList<CliDefinition> All { get; } = Array.AsReadOnly<CliDefinition>(
    [
        new(CliProvider.Antigravity, "Google Antigravity", "agy.exe", Environment.SpecialFolder.UserProfile,
            @".gemini\bin", AntigravityAgentRunner.ReadModelsAsync,
            (profile, request, ct) => AntigravityAgentRunner.RunAsync(profile, request, ct)),
        new(CliProvider.Codex, "OpenAI Codex", "codex.exe", Environment.SpecialFolder.LocalApplicationData,
            @"Programs\OpenAI\Codex\bin", CodexAgentRunner.ReadModelsAsync,
            (profile, request, ct) => CodexAgentRunner.RunAsync(profile, request, ct))
    ]);

    public static string Names => FormatNames(All);

    internal static string FormatNames(IReadOnlyList<CliDefinition> providers) => providers.Count switch
    {
        0 => "",
        1 => providers[0].Name,
        _ => string.Join(", ", providers.SkipLast(1).Select(c => c.Name)) + " o " + providers[^1].Name
    };

    public static CliDefinition Get(CliProvider id) => All.Single(c => c.Id == id);

    internal static string[] SearchDirectories(Func<EnvironmentVariableTarget, string?> readPath)
    {
        var directories = new List<string>();
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            string? path;
            try { path = readPath(target); }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                continue;
            }
            if (string.IsNullOrWhiteSpace(path)) continue;
            foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var directory = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
                if (Path.IsPathFullyQualified(directory)) directories.Add(directory);
            }
        }
        return directories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string? Find(CliDefinition cli, string executable, IEnumerable<string> directories,
        Func<Environment.SpecialFolder, string> folder)
    {
        if (!Path.HasExtension(executable)) executable += ".exe";
        if (Path.IsPathFullyQualified(executable)) return File.Exists(executable) ? executable : null;
        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate)) return candidate;
        }
        if (!cli.Executable.Equals(executable, StringComparison.OrdinalIgnoreCase)) return null;
        var root = folder(cli.Folder);
        if (!Path.IsPathFullyQualified(root)) return null;
        var fallback = Path.Combine(root, cli.Subdirectory, executable);
        return File.Exists(fallback) ? fallback : null;
    }

    internal static CliDefinition? Select(IReadOnlyList<CliDefinition> available, CliProvider preferred) =>
        available.FirstOrDefault(c => c.Id == preferred) ?? available.FirstOrDefault();
}

public sealed record CliSelection(AgentPreferences Preferences, IReadOnlyList<CliDefinition> Available, string? Notice);
