using System.Text.Json;
using VerbaFabula.Application;
using VerbaFabula.Core;

[TestClass, TestCategory("Creator")]
public sealed class CreatorChecks : CheckFixture
{
    private const string Setting = "high_fantasy";
    private readonly Guid editor = Guid.NewGuid();
    private readonly Runner runner = new();
    private CampaignStore Store => new(Settings, Path.Combine(Scratch, "campagne"));

    private sealed class Runner : IAgentRunner
    {
        public readonly ScriptedRunner Game = new() { CharacterQuestions = 1 };
        public TaskCompletionSource<AgentRequest> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            if (request.Role != AgentRole.PgCreator) return await Game.RunAsync(request, ct);
            Started.SetResult(request);
            string description = await Reply.Task.WaitAsync(ct);
            return new(JsonSerializer.Serialize(new { message = "Risposta", description }), new("private-handle"));
        }
    }

    private async Task<GameSessionManager> OpenAsync()
    {
        var session = new GameSessionManager(Store, runner);
        session.SetLanguages("eng", new("ita"));
        Assert.AreEqual(CommandOutcome.Completed, (await session.RefreshCatalogAsync()).Outcome);
        Assert.AreEqual(CommandOutcome.Completed, (await session.OpenCreatorAsync(Setting)).Outcome);
        Assert.IsTrue(session.ReadCreator(Setting, editor, true)!.Editing);
        return session;
    }

    private CreatorEdit Edit(CreatorView view, string text, CreatorAction action = CreatorAction.Save,
        string? message = null, int index = -1) =>
        new(editor, view.DraftId, view.Revision, text, action, message, index, view.RequestId);

    private async Task<CreatorView> UpdateAsync(GameSessionManager session, CreatorEdit edit)
    {
        var result = await session.EditCreatorAsync(edit);
        Assert.IsNull(result.Error, result.Error?.Code);
        return result.View!;
    }

    private async Task<CreatorView> WaitForResponseAsync(GameSessionManager session)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            var next = session.ReadCreator(Setting, editor)!;
            Assert.IsNull(next.Error, next.Error?.Code);
            if (next.Ready) return next;
            await Task.Delay(10, limit.Token);
        }
    }

    [TestMethod]
    public async Task UseTranslatedBiographerPromptAcrossRestartsAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        TestSetting.Create(Path.Combine(catalog, Setting), "Port", "porto", "Ada", "Boats.", language: "eng");
        var cache = Path.Combine(Scratch, "multilang", "vie", "sys_prompts", "pg-creator.md");
        var source = File.ReadAllText(Path.Combine(Repo, "prompts", "eng", "pg-creator.md")).Trim();
        foreach (bool resume in new[] { false, true })
        {
            var agent = new Runner();
            var translator = new TranslationWorkspaceRunner { Game = agent };
            var store = new CampaignStore(catalog, Path.Combine(Scratch, "campagne"));
            var session = new GameSessionManager(store, translator);
            try
            {
                session.SetLanguages("ita", new("vie"));
                Assert.AreEqual(CommandOutcome.Completed, (await session.RefreshCatalogAsync()).Outcome);
                Assert.AreEqual(CommandOutcome.Completed, (await session.OpenCreatorAsync(Setting)).Outcome);
                if (resume) Assert.IsEmpty(translator.Calls);
                else
                {
                    var target = translator.Calls.Single(c => c.File == "sys_prompts/pg-creator.md");
                    Assert.AreEqual(source, target.Input[target.File]);
                }
                var translated = File.ReadAllText(cache);
                Assert.AreNotEqual(source, translated);
                var view = session.ReadCreator(Setting, editor, true)!;
                var sent = await UpdateAsync(session, Edit(view, "Mira", CreatorAction.Send, "Dov’è il porto?"));
                var request = await agent.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual(translated, request.Instructions);
                Assert.AreEqual(resume, request.Conversation!.Previous != null);
                using var context = JsonDocument.Parse(request.Context);
                Assert.AreEqual("vie", context.RootElement.GetProperty("targetLanguage").GetProperty("code").GetString());
                agent.Reply.SetResult("");
                await WaitForResponseAsync(session);
                await UpdateAsync(session, Edit(sent, sent.Text, CreatorAction.Sync));
            }
            finally { await session.ShutdownAsync(); }
        }
    }

    [TestMethod]
    public async Task ResumeDraftAndSyncUnsentTypingAsync()
    {
        var session = await OpenAsync();
        const string original = "Ada viene da Oria. Ha gli occhi verdi.";
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            var sent = await UpdateAsync(session, Edit(view, original, CreatorAction.Send, "Sposta la città"));
            var call = await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsNull(call.Conversation!.Previous);
            Assert.AreEqual(File.ReadAllText(Path.Combine(Repo, "prompts", "ita", "pg-creator.md")).Trim(),
                call.Instructions, "La lingua narrativa italiana prevale sulla lingua inglese dell’interfaccia.");
            Assert.IsFalse(Directory.Exists(Path.Combine(call.WorkspacePath!, "wiki", "privata")));
            Assert.IsTrue(File.Exists(Path.Combine(call.WorkspacePath!, "fonti", "elenco-file.md")));
            Assert.IsFalse(File.Exists(Path.Combine(call.WorkspacePath!, "note.rtf")));
            Assert.IsEmpty(Store.ListCampaigns());
            Assert.IsNotNull((await session.EditCreatorAsync(Edit(view, "stale"))).Error);
            runner.Reply.SetResult(original.Replace("Oria", "Alda"));
            await WaitForResponseAsync(session);
            var merged = await UpdateAsync(session, Edit(sent, original.Replace("verdi", "blu"), CreatorAction.Sync));
            Assert.AreEqual("Ada viene da Alda. Ha gli occhi blu.", merged.Text);
            Assert.IsTrue(merged.CanUndo);
            Assert.DoesNotContain("private-handle", JsonSerializer.Serialize(merged));
            var undo = await UpdateAsync(session, Edit(merged, merged.Text + " 🌿", CreatorAction.Undo));
            Assert.AreEqual("Ada viene da Oria. Ha gli occhi blu. 🌿", undo.Text);
        }
        finally { await session.ShutdownAsync(); }

        runner.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            Assert.HasCount(2, view.Chat);
            Assert.AreEqual("Ada viene da Oria. Ha gli occhi blu. 🌿", view.Text);
            var sent = await UpdateAsync(session, Edit(view, "Mira", CreatorAction.Send, "Dov’è il porto?"));
            var call = await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual("private-handle", call.Conversation!.Previous!.Id);
            StringAssert.Contains(call.Conversation.ResumeContext!, "Mira");
            runner.Reply.SetResult("");
            await WaitForResponseAsync(session);
            var answer = await UpdateAsync(session, Edit(sent, "Mira II", CreatorAction.Sync));
            Assert.AreEqual("Mira II", answer.Text);
            Assert.HasCount(4, answer.Chat);
            var reset = await UpdateAsync(session, Edit(answer, answer.Text, CreatorAction.Reset));
            Assert.AreNotEqual(view.DraftId, reset.DraftId);
            Assert.IsEmpty(reset.Chat);
            Assert.IsEmpty(reset.Text);
            Assert.IsFalse(Directory.Exists(call.WorkspacePath));
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task KeepConflictThroughRestartAsync()
    {
        var session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            var sent = await UpdateAsync(session, Edit(view, "Ada da Oria", CreatorAction.Send, "Origine"));
            runner.Reply.SetResult("Ada da Roma");
            await WaitForResponseAsync(session);
            var next = await UpdateAsync(session, Edit(sent, "Ada da Pisa", CreatorAction.Sync));
            Assert.AreEqual("Pisa", next.Conflicts.Single().Current);
            Assert.AreEqual(CommandOutcome.Rejected, (await session.CreateFromCreatorAsync(Edit(next, next.Text))).Outcome);
        }
        finally { await session.ShutdownAsync(); }
        session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            Assert.AreEqual("Roma", view.Conflicts.Single().Proposed);
            var next = await UpdateAsync(session, Edit(view, "La maga Ada da Pisa", CreatorAction.Accept, index: 0));
            Assert.AreEqual("La maga Ada da Roma", next.Text);
            Assert.IsEmpty(next.Conflicts);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task ConfirmOnlyCurrentRequestAndConsumeDraftOnceAsync()
    {
        var session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            var sent = await UpdateAsync(session, Edit(view, "Ada", CreatorAction.Send, "Scrivi"));
            var request = await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var confirmed = Edit(sent, "Ada, maga del porto.");
            Assert.AreEqual(CommandOutcome.Rejected,
                (await session.CreateFromCreatorAsync(confirmed with { RequestId = null })).Outcome);
            runner.Game.CustomProfile = confirmed.Text;
            var first = session.CreateFromCreatorAsync(confirmed);
            Assert.AreEqual(CommandOutcome.Rejected, (await session.CreateFromCreatorAsync(confirmed)).Outcome);
            var result = await first;
            Assert.AreEqual(CommandOutcome.Completed, result.Outcome, result.Message?.Code);
            var saved = Store.Read(Store.ListCampaigns().Single().Path);
            Assert.AreEqual(confirmed.Text, saved.CharacterInput);
            Assert.IsFalse(Directory.Exists(request.WorkspacePath));
            Assert.IsEmpty(Directory.GetFiles(Path.Combine(Scratch, "bozze"), "*.json", SearchOption.AllDirectories));
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task IsolateLanguagesAndRejectStaleOwnerAsync()
    {
        var session = await OpenAsync();
        try
        {
            var original = session.ReadCreator(Setting, editor)!;
            var saved = await UpdateAsync(session, Edit(original, "Ada"));
            session.ReleaseCreator(editor);
            session.SetLanguages("ita", new("eng"));
            Assert.AreEqual(CommandOutcome.Completed, (await session.OpenCreatorAsync(Setting)).Outcome);
            var english = session.ReadCreator(Setting, editor, true)!;
            Assert.AreNotEqual(original.DraftId, english.DraftId);
            Assert.IsEmpty(english.Text);
            Assert.IsNotNull((await session.EditCreatorAsync(Edit(saved, "Vecchia pagina"))).Error);
            session.ReleaseCreator(editor);
            session.SetLanguages("jpn", new("ita"));
            var remote = Guid.NewGuid();
            var restored = session.ReadCreator(Setting, remote, true)!;
            Assert.AreEqual("Ada", restored.Text);
            Assert.IsFalse(session.ReadCreator(Setting, editor, true)!.Editing);
            Assert.IsNotNull((await session.EditCreatorAsync(Edit(saved, "Editor precedente"))).Error);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RecoverOlderDraftWithOnlyPublicationIdAsync()
    {
        var store = Store;
        var engine = new GameEngine(store, runner);
        var materials = await engine.PrepareCharacterMaterialsAsync(
            store.ListSettings().Single(s => s.Id == Setting), new("ita"), default);
        var id = Guid.NewGuid();
        using (var files = new CharacterDraftStore(store, materials))
        {
            var draft = files.Empty() with { Text = "Ada", Creating = id };
            files.Save(draft);
            var recovered = files.Load();
            Assert.AreEqual(draft.Id, recovered.Id);
            Assert.AreEqual("Ada", recovered.Text);
            Assert.IsNull(recovered.Creating);
            files.Save(draft);
            var (_, lease) = await engine.BeginCampaignAsync(materials, draft.Text, id, default);
            lease.Dispose();
        }
        using var reopened = new CharacterDraftStore(store, materials);
        Assert.IsEmpty(reopened.Load().Text);
        Assert.HasCount(1, store.ListCampaigns());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RecoverUnpublishedDraftDespiteDamagedSiblingAsync(bool reuseNumber)
    {
        var store = Store;
        var engine = new GameEngine(store, runner);
        var materials = await engine.PrepareCharacterMaterialsAsync(
            store.ListSettings().Single(s => s.Id == Setting), new("ita"), default);
        var (other, lease) = await engine.BeginCampaignAsync(materials, "Mira", Guid.NewGuid(), default);
        lease.Dispose();
        File.WriteAllText(Path.Combine(other.Path, "stato", "campagna.json"), "{");
        var id = Guid.NewGuid();
        using (var files = new CharacterDraftStore(store, materials))
        {
            var draft = files.Empty() with { Text = "Ada", Revision = 7 };
            await Assert.ThrowsAsync<IOException>(() => engine.BeginCampaignAsync(materials, draft.Text, id, default,
                number =>
                {
                    Assert.AreEqual(2, number);
                    files.Save(draft with { Creating = id, CreatingNumber = number });
                    throw new IOException("Interruzione prima della pubblicazione");
                }));
            Assert.IsFalse(Directory.Exists(Path.Combine(Scratch, "campagne", Setting, "campagna_2")));
        }
        if (reuseNumber)
        {
            var (replacement, nextLease) = await engine.BeginCampaignAsync(materials, "Iria", Guid.NewGuid(), default);
            nextLease.Dispose();
            Assert.AreEqual(2, replacement.Number);
        }

        var session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            Assert.AreEqual("Ada", view.Text);
            Assert.AreEqual(7L, view.Revision);
            var reset = await UpdateAsync(session, Edit(view, view.Text, CreatorAction.Reset));
            Assert.IsEmpty(reset.Text);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task KeepReservationUntilPublishedTargetCanBeReadAsync()
    {
        var store = Store;
        var session = await OpenAsync();
        try
        {
            var view = session.ReadCreator(Setting, editor)!;
            runner.Game.CustomProfile = "Ada";
            // Block Consume after publication so the real creation path leaves its reservation on disk.
            var workspace = CharacterDraftStore.WorkspaceRoot(store, view.DraftId);
            Directory.CreateDirectory(workspace);
            using var block = File.Create(Path.Combine(workspace, "busy"));
            var result = await session.CreateFromCreatorAsync(Edit(view, "Ada"));
            Assert.AreEqual(CommandOutcome.Completed, result.Outcome, result.Message?.Code);
        }
        finally { await session.ShutdownAsync(); }

        var target = store.ListCampaigns().Single();
        var file = Directory.GetFiles(Path.Combine(Scratch, "bozze"), "*.json", SearchOption.AllDirectories).Single();
        var saved = File.ReadAllBytes(file);
        var draft = JsonSerializer.Deserialize<CharacterDraft>(saved, CampaignTranslator.Json)!;
        Assert.AreEqual(target.CampaignId, draft.Creating);
        Assert.AreEqual(target.Number, draft.CreatingNumber);
        var metadata = Path.Combine(target.Path, "stato", "campagna.json");
        var original = File.ReadAllBytes(metadata);
        File.WriteAllText(metadata, "{");
        var engine = new GameEngine(store, runner);
        var materials = await engine.PrepareCharacterMaterialsAsync(
            store.ListSettings().Single(s => s.Id == Setting), new("ita"), default);
        using var files = new CharacterDraftStore(store, materials);
        var error = Assert.Throws<AppException>(() => files.Load());
        Assert.IsTrue(error.Error.HasCode("failure.catalogItem"));
        CollectionAssert.AreEqual(saved, File.ReadAllBytes(file));
        File.WriteAllBytes(metadata, original);
        Assert.IsEmpty(files.Load().Text);
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    public async Task FailedCreationKeepsLatestTextAndReadyAnswerAsync()
    {
        var session = await OpenAsync();
        try
        {
            var first = session.ReadCreator(Setting, editor)!;
            var sent = await UpdateAsync(session, Edit(first, "Ada", CreatorAction.Send, "Aggiungi il luogo"));
            runner.Reply.SetResult("Ada da Roma");
            await WaitForResponseAsync(session);
            string block = Path.Combine(Scratch, "campagne");
            File.WriteAllText(block, "bloccato");
            var result = await session.CreateFromCreatorAsync(Edit(sent, "Ada e Mira"));
            Assert.AreEqual(CommandOutcome.Failed, result.Outcome);
            var restored = session.ReadCreator(Setting, editor)!;
            Assert.AreEqual("Ada e Mira", restored.Text);
            Assert.IsTrue(restored.Ready);
            Assert.IsTrue(restored.Revision > sent.Revision);
            Assert.IsNotNull((await session.EditCreatorAsync(Edit(sent, "obsoleto"))).Error);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    [DataRow("Z fine!", "Z", "X Y")]
    [DataRow(" fine", "", "X Y")]
    public void RebaseJoinedConflicts(string current, string range, string proposed)
    {
        CharacterConflict[] pending = [new(0, "A", "X"), new(2, "B", "Y")];
        var changed = CharacterMerge.Rebase("A B fine", current, pending);
        Assert.AreEqual(new CharacterConflict(0, range, proposed), changed.Single());
    }

    [TestMethod]
    public void CombineDisjointEditsAndReportOverlaps()
    {
        var result = CharacterMerge.Combine("Ada di Roma, occhi blu. Ada di Roma.",
            "Ada di Pisa, occhi blu. Ada di Roma.", "Ada di Bari, occhi verdi. Ada di Roma.");
        Assert.AreEqual("Ada di Pisa, occhi verdi. Ada di Roma.", result.Text);
        Assert.AreEqual(new CharacterConflict(7, "Pisa", "Bari"), result.Conflicts.Single());
        Assert.IsEmpty(CharacterMerge.Combine("Ada", "Mira", "Mira").Conflicts);
        Assert.HasCount(1, CharacterMerge.Combine("", "Mira", "Eva").Conflicts);
        Assert.AreEqual("月🌼イタリア", CharacterMerge.Combine("星🌿イタリア", "月🌿イタリア", "星🌼イタリア").Text);
        Assert.AreEqual("caffè\nmare", CharacterMerge.Combine("caffe\nsole", "caffè\nsole", "caffe\nmare").Text);
        Assert.AreEqual("Mira ha magia", CharacterMerge.Combine("Ada ha una magia", "Mira ha una magia", "Ada ha magia").Text);
    }
}
