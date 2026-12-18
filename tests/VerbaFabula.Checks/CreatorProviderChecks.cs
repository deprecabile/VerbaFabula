using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

[TestClass, TestCategory("Providers")]
public sealed class CreatorProviderChecks : CheckFixture
{
    internal const string Schema = """
        {"type":"object","properties":{"message":{"type":"string"}},"required":["message"],"additionalProperties":false}
        """;

    [TestMethod]
    [DataRow(CliProvider.Codex)]
    [DataRow(CliProvider.Antigravity)]
    [DataRow(CliProvider.ClaudeCode)]
    public async Task IsolateAndResumeCreatorAsync(CliProvider provider)
    {
        var workspace = View("first");
        var runner = CliRegistry.Get(provider);
        var profile = new CliProfile(FakeCli.Executable, 15, ImmutableDictionary<AgentRole, RoleOptions>.Empty
            .Add(AgentRole.PgCreator, new("creator-offline")));
        var original = new AgentRequest(AgentRole.PgCreator, "Read public pages", "full-creator", Schema,
            new(), workspace);
        var first = await runner.RunAsync(profile, original, default);
        var id = CliSession.Resume(provider, first.Session, workspace, AgentRole.PgCreator);
        Assert.IsNotNull(id);
        Assert.IsNull(CliSession.Resume(provider, first.Session, workspace));
        Assert.AreEqual("Fresh", Message(first.Output));

        var resumed = original with { Conversation = new(first.Session, "resume-creator") };
        var next = await runner.RunAsync(profile, resumed, default);
        Assert.AreEqual(first.Session, next.Session);
        Assert.AreEqual("Resumed", Message(next.Output));

        var sibling = await runner.RunAsync(profile, resumed with { WorkspacePath = View("other") }, default);
        Assert.AreNotEqual(first.Session, sibling.Session);
        Assert.AreEqual("Fresh", Message(sibling.Output));

        string attempts = workspace + ".creator-attempts";
        File.Delete(attempts);
        var recovered = await runner.RunAsync(profile, resumed with { Conversation = new(first.Session, "missing-creator") }, default);
        Assert.AreNotEqual(first.Session, recovered.Session);
        Assert.AreEqual("Fresh", Message(recovered.Output));
        CollectionAssert.AreEqual(new[] { id.Value.ToString("D"), "new" }, File.ReadAllLines(attempts));

        foreach (var reply in new[] { "ambiguous-creator missing-creator", "mismatch-creator",
            "invalid-creator", "nonzero-creator", "changed-creator missing-creator" })
        {
            File.Delete(attempts);
            await Assert.ThrowsExactlyAsync<AppException>(() =>
                runner.RunAsync(profile, resumed with { Conversation = new(first.Session, reply) }, default), reply);
            CollectionAssert.AreEqual(new[] { id.Value.ToString("D") }, File.ReadAllLines(attempts), reply);
        }
        File.Delete(attempts);
        var pendingRequest = resumed with { Conversation = new(first.Session, "wait-creator") };
        using var cancellation = new CancellationTokenSource();
        var pending = runner.RunAsync(profile, pendingRequest, cancellation.Token);
        for (int i = 0; i < 500 && !File.Exists(attempts) && !pending.IsCompleted; i++) await Task.Delay(10);
        Assert.IsTrue(File.Exists(attempts));
        await cancellation.CancelAsync();
        try { await pending; Assert.Fail("Request completed after cancellation."); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        await Assert.ThrowsExactlyAsync<AppException>(() =>
            runner.RunAsync(profile with { TimeoutSeconds = 1 }, pendingRequest, default));

        string View(string name)
        {
            var root = Path.Combine(Scratch, name);
            var publicWiki = Directory.CreateDirectory(Path.Combine(root, "wiki", "pubblica")).FullName;
            File.WriteAllText(Path.Combine(publicWiki, "indice.md"), "# Public index");
            return root;
        }

        static string? Message(string output)
        {
            using var json = JsonDocument.Parse(output);
            return json.RootElement.GetProperty("message").GetString();
        }
    }
}
