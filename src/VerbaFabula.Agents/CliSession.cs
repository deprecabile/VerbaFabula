using System.Security.Cryptography;
using System.Text;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

// Only the adapters know how a saved, opaque conversation handle maps to a native thread.
internal static class CliSession
{
    // A native conversation may remember its original directory even after --cd.
    private static string Prefix(CliProvider provider, string workspace, AgentRole role)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        var rolePrefix = role == AgentRole.PgCreator ? "PgCreator/" : "";
        return $"{provider}/{rolePrefix}{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))}/";
    }

    internal static AgentSession Create(CliProvider provider, Guid id, string workspace, AgentRole role = AgentRole.GameMaster) =>
        new(Prefix(provider, workspace, role) + id.ToString("D"));

    internal static Guid? Resume(CliProvider provider, AgentSession? previous, string workspace, AgentRole role = AgentRole.GameMaster)
    {
        var prefix = Prefix(provider, workspace, role);
        return previous?.Id is { } token && token.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(token.AsSpan(prefix.Length), "D", out var id) ? id : null;
    }

    internal static AgentConversation? Conversation(AgentRequest request) =>
        request.OutputSchema is not null && request.Role is (AgentRole.GameMaster or AgentRole.PgCreator)
            ? request.Conversation : null;

    // A session lookup should fail before the agent edits anything. Never carry an
    // uncommitted wiki change into the fresh conversation if that assumption fails.
    internal static Func<bool> CaptureWikiCheck(string workspace, AgentRole role)
    {
        var wiki = Path.Combine(workspace, "wiki");
        var before = Snapshot();
        return () => before != null && Snapshot() is { } after && before.Count == after.Count &&
            before.All(page => after.GetValueOrDefault(page.Key) == page.Value);

        IReadOnlyDictionary<string, string>? Snapshot()
        {
            try { return role == AgentRole.PgCreator ? CampaignWiki.ReadPublic(wiki) : CampaignWiki.Read(wiki); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        }
    }
}
