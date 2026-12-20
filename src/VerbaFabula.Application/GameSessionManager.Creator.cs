using VerbaFabula.Core;

namespace VerbaFabula.Application;

public sealed partial class GameSessionManager
{
    // Serializes durable draft changes, never held while awaiting a model response.
    // The session gate only protects the published snapshots and editor identities.
    private readonly SemaphoreSlim creatorWrites = new(1, 1);
    private readonly Dictionary<(string, CampaignLanguage), CreatorSlot> creators = [];

    private sealed class CreatorSlot(CharacterDraftStore files, CharacterDraft draft, TimeProvider clock)
    {
        internal readonly CharacterDraftStore Files = files;
        internal CharacterDraft Draft = draft;
        internal Guid Owner;
        internal bool Writing;
        private long lastSeen;
        internal AppMessage? Error;
        internal CancellationTokenSource? Cancel;
        internal Task<CreatorAnswer>? Invocation;

        internal void Renew() => lastSeen = clock.GetTimestamp();

        internal bool Owns(Guid editor) => editor != Guid.Empty && Owner == editor &&
            clock.GetElapsedTime(lastSeen) < TimeSpan.FromMinutes(1);

        internal CreatorView View(Guid editor) => new(Draft.Id, Draft.SettingId, Files.Materials.Title,
            Files.Materials.Description, Draft.Revision, Draft.Text, [.. Draft.Chat], Owns(editor),
            Draft.Pending?.Id, Draft.Pending?.Proposal is not null,
            [.. Draft.Conflicts.Select(c => new CreatorConflict(c.Start, c.Current, c.Proposed))],
            Draft.Undo != null && Draft.Pending == null && Draft.Conflicts.Length == 0, Error);
    }

    private void CreatorChanged() => Publish(state with { CreatorVersion = state.CreatorVersion + 1 });

    public Task<CommandResult> OpenCreatorAsync(string settingId, long? expectedOperationId = null)
    {
        lock (gate)
        {
            var language = state.CampaignLanguage;
            var setting = settings.SingleOrDefault(x => x.Id == settingId);
            return Start(expectedOperationId, GameOperation.OpenCreator, new("pg.open"),
                s => s.InMenu && setting != null, async ct =>
                {
                    var key = (settingId, language);
                    lock (gate)
                        if (creators.ContainsKey(key)) return new(CommandOutcome.Completed);

                    var materials = await engine.PrepareCharacterMaterialsAsync(setting!, language, ct);
                    var prepared = SelectEditions(settings, language, checkCache: true);
                    ct.ThrowIfCancellationRequested();
                    var files = new CharacterDraftStore(store, materials);
                    try
                    {
                        var draft = files.Load();
                        lock (gate)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (state.CampaignLanguage != language) throw new OperationCanceledException();
                            creators.Add(key, new(files, draft, clock));
                            editions = prepared;
                            Publish(state with { Catalog = state.Catalog with { Settings = CatalogEntries(state.UiLanguage) },
                                CreatorVersion = state.CreatorVersion + 1 });
                        }
                    }
                    catch { files.Dispose(); throw; }
                    return new(CommandOutcome.Completed);
                });
        }
    }

    public CreatorView? ReadCreator(string settingId, Guid editorId, bool acquire = false)
    {
        lock (gate)
        {
            if (editorId == Guid.Empty || state.Campaign != null || state.Stopping ||
                !creators.TryGetValue((settingId, state.CampaignLanguage), out var slot)) return null;
            if (slot.Owns(editorId)) slot.Renew();
            else if (acquire && state.InMenu && !slot.Writing && !slot.Owns(slot.Owner))
            {
                slot.Owner = editorId;
                slot.Renew();
                CreatorChanged();
            }
            return slot.View(editorId);
        }
    }

    public void ReleaseCreator(Guid editorId)
    {
        lock (gate)
        {
            foreach (var slot in creators.Values)
                if (editorId != Guid.Empty && slot.Owner == editorId)
                {
                    slot.Owner = Guid.Empty;
                    CreatorChanged();
                }
        }
    }

    private CreatorSlot? Editable(CreatorEdit edit)
    {
        if (state.Stopping || state.Campaign != null || edit.Text is null || edit.Text.Contains('\0')) return null;
        return creators.Values.FirstOrDefault(slot => slot.Draft.Id == edit.DraftId &&
            slot.Draft.Language == state.CampaignLanguage && slot.Draft.Revision == edit.Revision &&
            slot.Owns(edit.EditorId));
    }

    public Task<CreatorResult> EditCreatorAsync(CreatorEdit edit) => Task.Run(async () =>
    {
        await creatorWrites.WaitAsync();
        CreatorSlot? slot = null;
        try
        {
            lock (gate)
            {
                slot = Editable(edit);
                if (slot == null || !state.InMenu) return new CreatorResult(null, new("pg.readOnly"));
                slot.Writing = true;
                slot.Renew();
            }
            var previous = slot.Draft;
            var next = previous.Edit(edit.Text.ReplaceLineEndings("\n"));
            bool idle = next.Pending == null && next.Conflicts.Length == 0;
            switch (edit.Action)
            {
                case CreatorAction.Save:
                    break;
                case CreatorAction.Send when idle && !string.IsNullOrWhiteSpace(edit.Message) &&
                    edit.Message.Length <= 64000 && !edit.Message.Contains('\0') && Current.AgentsAvailable:
                    next = next with
                    {
                        Pending = new(Guid.NewGuid(), next.Text, edit.Message),
                        Chat = [.. next.Chat, new("player", edit.Message)]
                    };
                    break;
                case CreatorAction.Sync when next.Pending?.Proposal != null && next.Pending.Id == edit.RequestId:
                    next = next.ApplyProposal();
                    break;
                case CreatorAction.Undo when idle && next.Undo != null:
                    next = next.Revert();
                    break;
                case CreatorAction.Keep or CreatorAction.Accept when next.Pending == null &&
                    (uint)edit.Index < (uint)next.Conflicts.Length:
                    // Never accept a stale replacement after the disputed range itself changed.
                    if (next.Conflicts.Length != previous.Conflicts.Length ||
                        next.Conflicts[edit.Index].Current != previous.Conflicts[edit.Index].Current)
                        return new CreatorResult(null, new("pg.conflict"));
                    next = next.Resolve(edit.Index, edit.Action == CreatorAction.Accept);
                    break;
                case CreatorAction.Cancel when next.Pending != null && next.Pending.Id == edit.RequestId:
                    next = next with { Pending = null, Session = null };
                    break;
                case CreatorAction.Reset:
                    next = slot.Files.Empty();
                    break;
                default:
                    return new CreatorResult(null, new("pg.unavailable"));
            }

            next = next with { Revision = checked(previous.Revision + 1) };
            slot.Files.Save(next);
            if (edit.Action is CreatorAction.Cancel or CreatorAction.Reset)
                await StopInvocationAsync(slot);
            lock (gate)
            {
                slot.Draft = next;
                if (edit.Action != CreatorAction.Save) slot.Error = null;
                if (edit.Action == CreatorAction.Send)
                {
                    var cancel = slot.Cancel = new CancellationTokenSource();
                    var invocation = slot.Invocation = Task.Run(() =>
                        engine.AskCreatorAsync(slot.Files.Materials, next, cancel.Token));
                    _ = ReceiveCreatorAsync(slot, invocation);
                }
                CreatorChanged();
            }
            if (edit.Action == CreatorAction.Reset)
            {
                try { slot.Files.ClearWorkspace(previous); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    lock (gate) slot.Error = AppMessage.FromException(ex);
                }
            }
            lock (gate) return new CreatorResult(slot.View(edit.EditorId), null);
        }
        catch (Exception ex)
        {
            return new CreatorResult(null, ex is AppException known ? known.Error : new("pg.saveFailed"));
        }
        finally
        {
            if (slot != null) lock (gate) slot.Writing = false;
            creatorWrites.Release();
        }
    });

    private async Task ReceiveCreatorAsync(CreatorSlot slot, Task<CreatorAnswer> invocation)
    {
        CreatorAnswer? answer = null;
        AppMessage? error = null;
        try { answer = await invocation; }
        catch (Exception ex) { error = AppMessage.FromException(ex); }

        await creatorWrites.WaitAsync();
        try
        {
            if (slot.Invocation != invocation) return;
            slot.Invocation = null;
            slot.Cancel?.Dispose();
            slot.Cancel = null;
            var draft = slot.Draft;
            // Keep the text revision stable until the editor submits its latest typing.
            // A ready result survives a restart and can be merged by the next owner.
            var next = answer == null ? draft with { Pending = null, Session = null } : draft with
            {
                Chat = [.. draft.Chat, new("pgCreator", answer.Message)],
                Session = answer.Session, Pending = draft.Pending! with { Proposal = answer.Proposal }
            };
            try { slot.Files.Save(next); }
            catch (Exception)
            {
                next = draft with { Pending = null, Session = null };
                error = new("pg.saveFailed");
            }
            lock (gate)
            {
                slot.Draft = next;
                slot.Error = error;
                CreatorChanged();
            }
        }
        finally { creatorWrites.Release(); }
    }

    private static async Task StopInvocationAsync(CreatorSlot slot)
    {
        if (slot.Invocation is not { } task) return;
        slot.Invocation = null;
        if (slot.Cancel is { } source)
        {
            await source.CancelAsync();
            await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            source.Dispose();
            slot.Cancel = null;
        }
    }

    public Task<CommandResult> CreateFromCreatorAsync(CreatorEdit edit, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Create, new("session.creating"),
            s => s.CanCreate && !string.IsNullOrWhiteSpace(edit.Text) && edit.Text.Length <= 64000 &&
                Editable(edit) is { } slot && slot.Draft.Conflicts.Length == 0 &&
                slot.Draft.Pending?.Id == edit.RequestId,
            ct => RunGameAsync(async () =>
            {
                await creatorWrites.WaitAsync(ct);
                try
                {
                    CreatorSlot slot;
                    lock (gate)
                    {
                        slot = Editable(edit) ?? throw new AppException(new("pg.readOnly"));
                        if (slot.Draft.Pending?.Id != edit.RequestId || slot.Draft.Conflicts.Length != 0)
                            throw new AppException(new("pg.unavailable"));
                    }
                    var previous = slot.Draft;
                    Guid id = Guid.NewGuid();
                    var confirmed = previous with
                    {
                        Text = edit.Text.ReplaceLineEndings("\n"),
                        Pending = previous.Pending?.Proposal is null ? null : previous.Pending,
                        Revision = checked(previous.Revision + 1),
                        Session = previous.Pending is { Proposal: null } ? null : previous.Session
                    };
                    slot.Files.Save(confirmed);
                    lock (gate) slot.Draft = confirmed;
                    try
                    {
                        await StopInvocationAsync(slot);
                        var created = await engine.BeginCampaignAsync(slot.Files.Materials, confirmed.Text, id, ct,
                            number => slot.Files.Save(confirmed with { Creating = id, CreatingNumber = number }));
                        campaignLock = created.Session;
                        path = created.Data.Path;
                        sessionId = Guid.NewGuid();
                    }
                    catch
                    {
                        lock (gate) CreatorChanged();
                        slot.Files.Save(confirmed);
                        throw;
                    }

                    lock (gate)
                    {
                        creators.Remove((confirmed.SettingId, confirmed.Language));
                        CreatorChanged();
                    }
                    // If cleanup is interrupted, Load recognizes the published campaign
                    // by its reserved ID, even when later GM preparation was cancelled.
                    try { slot.Files.Consume(confirmed); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    finally { slot.Files.Dispose(); }
                }
                finally { creatorWrites.Release(); }
                return await engine.PrepareAsync(path!, ct);
            }));

    private async Task CloseCreatorsAsync()
    {
        await creatorWrites.WaitAsync();
        try
        {
            CreatorSlot[] active;
            lock (gate)
            {
                active = [.. creators.Values];
                creators.Clear();
            }
            foreach (var slot in active)
            {
                await StopInvocationAsync(slot);
                slot.Files.Dispose();
            }
        }
        finally { creatorWrites.Release(); }
    }
}
