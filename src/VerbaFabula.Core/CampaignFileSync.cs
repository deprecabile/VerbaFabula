namespace VerbaFabula.Core;

// The store owns campaign locks. The synchronizer owns the physical representation
// of the committed state and the detached, rebuildable views derived from it.
internal interface ICampaignFileSync
{
    void SyncWorkspace(CampaignData data, AgentRole role, string path);
    CampaignData ReadState(string root, bool includeContents = true);
    void EnsureCurrent(CampaignData data);
    CampaignData SaveState(string root, CampaignData data, CancellationToken ct);
}

internal sealed partial class CampaignFileSync : ICampaignFileSync
{
    internal static ICampaignFileSync Instance { get; } = new CampaignFileSync();

    private CampaignFileSync() { }
}

internal static class CampaignWorkspaceLink
{
    // Informational only. A copied or edited text file must never select a workspace.
    internal static void Ensure(string path, Guid campaignId, string? stage = null)
    {
        var file = Path.Combine(stage ?? path, "workspace.txt");
        var key = FileContent.Text(CampaignWorkspace.WorkspaceKey(path, campaignId));
        if (!key.Matches(file)) key.Replace(file);
    }
}
