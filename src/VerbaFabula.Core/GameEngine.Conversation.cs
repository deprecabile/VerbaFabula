namespace VerbaFabula.Core;

public sealed partial class GameEngine
{
    // The external conversation can advance before a turn is validated. Only a local
    // receipt matching the committed state allows a resume, even after a crash or copy.
    private Task<CampaignData> UpdateGameMasterAsync(CampaignData data, Func<CampaignData, Task<CampaignData>> update,
        CancellationToken ct)
    {
        var root = CampaignWorkspace.RootFor(data.Path, data.CampaignId);
        var pending = Path.Combine(root, "gm-in-corso");
        var receipt = Path.Combine(root, "gm-confermato");
        return store.UpdateAsync(data, async () =>
        {
            ct.ThrowIfCancellationRequested();
            SettingPackage.RejectLink(pending);
            SettingPackage.RejectLink(receipt);
            Directory.CreateDirectory(root);
            var view = Path.GetFileName(CampaignWorkspace.PathFor(data, AgentRole.GameMaster));
            bool resume = data.ConversationCheckpoint is { } previous && !File.Exists(pending) &&
                File.Exists(receipt) && CampaignWiki.ReadPage(receipt) == $"{previous:N}/{view}";
            var checkpoint = Guid.NewGuid();
            // Never revive an old receipt if replacing a pending marker is interrupted.
            File.Delete(receipt);
            File.Delete(pending);
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(System.Text.Encoding.ASCII.GetBytes($"{checkpoint:N}/{view}"));
                stream.Flush(true);
            }
            var current = resume ? data : data with { PreparationSession = null, GameMasterSession = null };
            var next = await update(current);
            return next with { ConversationCheckpoint =
                next.PreparationSession != null || next.GameMasterSession != null ? checkpoint : null };
        }, ct, committed: () =>
        {
            // Losing this cache only forces reconstruction from the published history.
            try { File.Move(pending, receipt, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }
}
