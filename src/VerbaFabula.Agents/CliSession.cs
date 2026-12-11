using System.Security.Cryptography;
using System.Text;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

// Only the adapters know how a saved, opaque conversation handle maps to a native thread.
internal static class CliSession
{
    // A native conversation may remember its original directory even after --cd.
    private static string Prefix(CliProvider provider, string workspace)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        return $"{provider}/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))}/";
    }

    internal static AgentSession Create(CliProvider provider, Guid id, string workspace) =>
        new(Prefix(provider, workspace) + id.ToString("D"));

    internal static Guid? Resume(CliProvider provider, AgentSession? previous, string workspace)
    {
        var prefix = Prefix(provider, workspace);
        return previous?.Id is { } token && token.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(token.AsSpan(prefix.Length), "D", out var id) ? id : null;
    }
}
