using System.Security.Cryptography;
using System.Text.Json;

namespace VerbaFabula.Core;

public sealed record CreatorTurn(Guid Id, string Original, string Message, string? Proposal = null);
public sealed record CreatorUndo(string Before, string After);

public sealed record CharacterDraft(Guid Id, string SettingId, CampaignLanguage Language, string WikiHash)
{
    public long Revision { get; init; }
    public string Text { get; init; } = "";
    public ChatLine[] Chat { get; init; } = [];
    public CharacterConflict[] Conflicts { get; init; } = [];
    public CreatorUndo? Undo { get; init; }
    public CreatorTurn? Pending { get; init; }
    public AgentSession? Session { get; init; }
    public Guid? Creating { get; init; }
    public int? CreatingNumber { get; init; }

    public CharacterDraft Edit(string text) => this with
    {
        Text = text, Conflicts = CharacterMerge.Rebase(Text, text, Conflicts)
    };

    public CharacterDraft ApplyProposal()
    {
        if (Pending is not { Proposal: { } proposal } turn) throw new InvalidOperationException();
        if (proposal.Length == 0) return this with { Pending = null };
        var merge = CharacterMerge.Combine(turn.Original, Text, proposal);
        return this with
        {
            Pending = null, Text = merge.Text, Conflicts = merge.Conflicts,
            Undo = merge.Text == Text ? null : new(Text, merge.Text)
        };
    }

    public CharacterDraft Resolve(int index, bool accept)
    {
        var c = Conflicts[index];
        string next = accept ? Text.Remove(c.Start, c.Current.Length).Insert(c.Start, c.Proposed) : Text;
        var remaining = Conflicts.Where((_, i) => i != index).Select(item => item.Start > c.Start
            ? item with { Start = item.Start + next.Length - Text.Length } : item).ToArray();
        return this with
        {
            Text = next, Conflicts = remaining,
            Undo = accept ? new(Text, next) : Undo
        };
    }

    public CharacterDraft Revert()
    {
        var undo = Undo ?? throw new InvalidOperationException();
        var merge = CharacterMerge.Combine(undo.After, Text, undo.Before);
        return this with { Text = merge.Text, Conflicts = merge.Conflicts, Undo = null };
    }
}

// One host owns the file while the draft is open. The browser never receives this object.
public sealed class CharacterDraftStore : IDisposable
{
    private readonly string file;
    private readonly FileStream ownership;
    private readonly CampaignStore campaigns;
    private readonly string hash;
    public PreparedCharacterMaterials Materials { get; }

    public CharacterDraftStore(CampaignStore campaigns, PreparedCharacterMaterials materials)
    {
        this.campaigns = campaigns;
        Materials = materials;
        var directory = Path.Combine(campaigns.UserDirectory, "bozze", materials.SettingId);
        file = Path.Combine(directory, TranslationFolder.Name(materials.Language) + ".json");
        SettingPackage.RejectLink(file);
        SettingPackage.RejectLink(file + ".lock");
        Directory.CreateDirectory(directory);
        var pages = materials.PublicWiki.OrderBy(p => p.Key, StringComparer.Ordinal);
        hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(pages)));
        ownership = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public CharacterDraft Empty() => new(Guid.NewGuid(), Materials.SettingId, Materials.Language, hash);

    public CharacterDraft Load()
    {
        if (!File.Exists(file)) return Empty();
        CharacterDraft draft;
        using (var stream = FileContent.OpenRead(file))
            draft = JsonSerializer.Deserialize<CharacterDraft>(stream, CampaignTranslator.Json)
                ?? throw new InvalidDataException();
        if (draft.Id == Guid.Empty || draft.SettingId != Materials.SettingId || draft.Language != Materials.Language ||
            draft.Creating == Guid.Empty || draft.CreatingNumber is <= 0 ||
            (draft.CreatingNumber.HasValue && !draft.Creating.HasValue) ||
            draft.Text is not { Length: <= 64000 } || draft.Chat is null || draft.Conflicts is null ||
            draft.Conflicts.Any(c => c.Start < 0 || c.Start > draft.Text.Length ||
                !draft.Text.AsSpan(c.Start).StartsWith(c.Current, StringComparison.Ordinal)))
            throw new InvalidDataException();

        if (draft.Creating is { } id)
        {
            if (campaigns.WasPublished(draft.SettingId, id, draft.CreatingNumber))
            {
                Consume(draft);
                return Empty();
            }
            draft = draft with { Creating = null, CreatingNumber = null };
        }

        // A request interrupted before its validated answer reached disk may already
        // have advanced the native conversation. Rebuild only from the saved history.
        if (draft.Pending is { Proposal: null } || draft.WikiHash != hash)
            draft = draft with { Pending = null, Session = null, WikiHash = hash };
        Save(draft);
        return draft;
    }

    public void Save(CharacterDraft draft)
    {
        if (draft.Text.Length > 64000) throw new AppException(new("pg.tooLong"));
        SettingPackage.RejectLink(file);
        FileContent.Json(draft, CampaignTranslator.Json).Replace(file, Path.GetDirectoryName(file)!);
    }

    public void Consume(CharacterDraft draft)
    {
        ClearWorkspace(draft);
        SettingPackage.RejectLink(file);
        File.Delete(file);
    }

    internal static string WorkspaceRoot(CampaignStore campaigns, Guid draftId) =>
        Path.Combine(campaigns.UserDirectory, "workspace", "pg-" + draftId.ToString("N"));

    public void ClearWorkspace(CharacterDraft draft)
    {
        var root = WorkspaceRoot(campaigns, draft.Id);
        SettingPackage.RejectLink(root);
        if (Directory.Exists(root)) CampaignWorkspace.DeleteEntry(new DirectoryInfo(root));
    }

    public void Dispose() => ownership.Dispose();
}
