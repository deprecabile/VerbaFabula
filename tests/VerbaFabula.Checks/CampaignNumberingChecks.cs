using System.Diagnostics;
using VerbaFabula.Core;

[TestClass, TestCategory("Store")]
public sealed class CampaignNumberingChecks : CheckFixture
{
    private string Saves => Path.Combine(Scratch, "campagne");
    private string Parent => Path.Combine(Saves, "high_fantasy");

    [TestMethod]
    public async Task CreationWaitsForNumberingLockAsync()
    {
        Task<CampaignData> pending;
        using (HoldNumberingLock())
        {
            pending = CreateAsync();
            await Task.Delay(TimeSpan.FromSeconds(2));
            Assert.IsFalse(pending.IsCompleted);
            Assert.IsEmpty(Directory.EnumerateDirectories(Parent, "campagna_*"));
        }

        var created = await pending;
        Assert.AreEqual(1, created.Number);
        Assert.AreEqual(created.CampaignId, new CampaignStore(Settings, Saves).Read(created.Path).CampaignId);
        Assert.IsEmpty(Directory.EnumerateDirectories(Parent, ".creazione-*"));
    }

    [TestMethod]
    public async Task CancellationWhileWaitingForNumberingRemovesStagingAsync()
    {
        using var guard = HoldNumberingLock();
        using var cancellation = new CancellationTokenSource();
        var pending = CreateAsync(cancellation.Token);
        Assert.IsFalse(pending.IsCompleted);
        cancellation.Cancel();
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
        Assert.IsEmpty(Directory.EnumerateDirectories(Parent));
    }

    [TestMethod]
    public async Task NumberingTimeoutLeavesNoCampaignAsync()
    {
        using var guard = HoldNumberingLock();
        var elapsed = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<IOException>(() => CreateAsync().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.AreEqual(32, error.HResult & 0xffff);
        Assert.IsTrue(elapsed.Elapsed >= TimeSpan.FromSeconds(10));
        Assert.IsEmpty(Directory.EnumerateDirectories(Parent));
    }

    private FileStream HoldNumberingLock()
    {
        Directory.CreateDirectory(Parent);
        return File.Open(Path.Combine(Parent, ".numerazione.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    private async Task<CampaignData> CreateAsync(CancellationToken ct = default)
    {
        var store = new CampaignStore(Settings, Saves);
        var setting = store.ListSettings().Single(item => item.Id == "high_fantasy");
        var prompts = new NarrativeInstructions(Path.Combine(Repo, "prompts"));
        var (data, session) = await store.CreateAsync(setting, null, new(setting.Language), prompts, null, _ => { }, ct);
        using (session) return data;
    }
}
