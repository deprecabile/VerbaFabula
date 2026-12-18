using System.Text.Json;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed record CreatorAnswer(string Message, string Proposal, AgentSession Session);

public sealed partial class GameEngine
{
    private static readonly JsonSerializerOptions CreatorJson = new(Json) { AllowDuplicateProperties = false };

    public async Task<CreatorAnswer> AskCreatorAsync(PreparedCharacterMaterials materials, CharacterDraft draft,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var pending = draft.Pending ?? throw new InvalidOperationException();
        var root = CharacterDraftStore.WorkspaceRoot(store, draft.Id);
        SettingPackage.RejectLink(root);
        Directory.CreateDirectory(root);
        string view = Path.Combine(root, "pgCreator");
        for (int i = 1; Path.Exists(view + ".in-uso"); i++) view = Path.Combine(root, "pgCreator-" + i);
        SettingPackage.RejectLink(view);
        var lease = view + ".in-uso";
        using (File.Open(lease, FileMode.CreateNew, FileAccess.Write)) { }
        using var workspace = new CampaignWorkspace(new DirectoryInfo(view), lease);
        CampaignWiki.ValidatePages(materials.PublicWiki, publicOnly: true);
        var files = materials.PublicWiki.ToDictionary(p => "wiki/" + p.Key, p => FileContent.Text(p.Value), StringComparer.Ordinal);
        files.Add("fonti/elenco-file.md", FileContent.Text(string.Join('\n', files.Keys.Order(StringComparer.Ordinal))));
        CampaignFileSync.SyncFiles(view, files);
        VerifyCreatorWorkspace(view, files, ct);

        string Context(bool resume) => JsonSerializer.Serialize(new
        {
            targetLanguage = materials.Language,
            setting = materials.Title,
            settingDescription = materials.Description,
            description = pending.Original,
            history = resume ? [] : draft.Chat.SkipLast(1).ToArray(),
            message = pending.Message
        }, Json);
        var request = new AgentRequest(AgentRole.PgCreator, materials.CreatorInstructions,
            Context(false), CreatorSchema, new AgentConversation(draft.Session, Context(true)), view);
        var result = await runner.RunAsync(request, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        VerifyCreatorWorkspace(view, files, ct);
        try
        {
            var reply = JsonSerializer.Deserialize<CreatorReply>(result.Output, CreatorJson) ?? throw new JsonException();
            if (string.IsNullOrWhiteSpace(result.Session?.Id) || string.IsNullOrWhiteSpace(reply.Message) ||
                reply.Message.Length > 64000 || reply.Description.Length > 64000 ||
                reply.Message.Contains('\0') || reply.Description.Contains('\0'))
                throw new JsonException();
            return new(reply.Message, string.IsNullOrWhiteSpace(reply.Description) ? "" :
                reply.Description.ReplaceLineEndings("\n"), result.Session);
        }
        catch (JsonException ex) { throw AppMessage.Invalid("engine.response", ex); }
    }

    private static void VerifyCreatorWorkspace(string root, Dictionary<string, FileContent> files, CancellationToken ct)
    {
        SettingPackage.RejectLink(root);
        int count = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new(root));
        while (pending.TryPop(out var dir))
            foreach (var item in dir.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw AppMessage.Invalid("wiki.invalid");
                var name = Path.GetRelativePath(root, item.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (item is DirectoryInfo sub && files.Keys.Any(k => k.StartsWith(name + "/", StringComparison.Ordinal)))
                    pending.Push(sub);
                else if (item is FileInfo && files.TryGetValue(name, out var expected) && expected.Matches(item.FullName))
                    count++;
                else throw AppMessage.Invalid("wiki.invalid");
            }
        if (count != files.Count) throw AppMessage.Invalid("wiki.invalid");
    }
}
