using VerbaFabula.Core;

namespace VerbaFabula.Application;

public enum NotesAccess { Editing, ReadOnly, Unavailable }
public enum NotesDecision { Retry, Stay, Discard }

public sealed record NotesState(bool InUse = false, bool Pending = false, bool Error = false, long Revision = 0)
{
    public AppMessage Status { get; init; } = new("notes.personal");
}

// All document operations, including Changed and the autosave timer, use the owner's
// serialized editor context. Closing the session may originate on another thread.
public interface INotesEditor
{
    event EventHandler? Changed;
    Task InvokeAsync(Func<Task> action);
    void LoadDocument(byte[]? rtf);
    byte[] CaptureDocument();
    void SetReadOnly(bool value);
    NotesDecision ResolveSaveError(AppMessage? details);
}

public sealed class SessionNotes
{
    private readonly CampaignStore store;
    private readonly string path;
    private readonly Action<SessionNotes, NotesState> publish;
    private readonly SemaphoreSlim access = new(1, 1);
    private INotesEditor? owner;
    private NotesAutosave? autosave;
    private bool closed;
    private bool releaseAfterRetry;
    private long revision;

    internal SessionNotes(CampaignStore store, string path, Action<SessionNotes, NotesState> publish)
    {
        this.store = store;
        this.path = path;
        this.publish = publish;
    }

    public async Task<NotesAccess> OpenAsync(INotesEditor editor)
    {
        await access.WaitAsync();
        try
        {
            if (closed) return NotesAccess.Unavailable;
            if (owner == editor)
            {
                await editor.InvokeAsync(() =>
                {
                    releaseAfterRetry = false;
                    editor.SetReadOnly(false);
                    return Task.CompletedTask;
                });
                return NotesAccess.Editing;
            }

            try
            {
                var content = await store.LoadNotesAsync(path);
                await editor.InvokeAsync(() =>
                {
                    editor.SetReadOnly(true);
                    editor.LoadDocument(content);
                    if (owner is null)
                    {
                        autosave = new NotesAutosave(editor.CaptureDocument, SaveAsync, Status);
                        owner = editor;
                        editor.Changed += Changed;
                        editor.SetReadOnly(false);
                        Status(content is null ? new("notes.personal") : new("notes.saved"), false);
                    }
                    return Task.CompletedTask;
                });
                return owner == editor ? NotesAccess.Editing : NotesAccess.ReadOnly;
            }
            catch (Exception)
            {
                // A failed import must never attach autosave to an empty document.
                if (owner is null)
                    publish(this, new(Error: true, Revision: revision) { Status = new("notes.openFailed") });
                return NotesAccess.Unavailable;
            }
        }
        finally { access.Release(); }
    }

    private void Changed(object? sender, EventArgs args) => autosave!.MarkChanged();

    private async Task SaveAsync(byte[] bytes)
    {
        await store.SaveNotesAsync(path, bytes);
        revision++;
    }

    private void Status(AppMessage message, bool error)
    {
        bool pending = autosave!.HasPendingChanges;
        publish(this, new(true, pending, error, revision) { Status = message });
        if (releaseAfterRetry && !pending && !error)
            _ = ReleaseAfterRetryAsync(owner!);
    }

    private async Task ReleaseAfterRetryAsync(INotesEditor editor)
    {
        // Let NotesAutosave complete its current flush before disposing it.
        await Task.Yield();
        await FinishAsync(editor, release: true, afterRetry: true);
    }

    public Task<bool> FlushAsync(INotesEditor editor) => FinishAsync(editor, release: false);
    public Task<bool> ReleaseAsync(INotesEditor editor) => FinishAsync(editor, release: true);
    internal Task<bool> CloseAsync() => FinishAsync(null, release: true);

    private async Task<bool> FinishAsync(INotesEditor? editor, bool release, bool afterRetry = false)
    {
        await access.WaitAsync();
        try
        {
            bool closing = editor is null;
            if (!closing && (owner != editor || (afterRetry && !releaseAfterRetry))) return false;
            bool success = true;
            if (owner is { } active)
            {
                await active.InvokeAsync(async () =>
                {
                    var pending = autosave!;
                    if (release) active.SetReadOnly(true);
                    while (!await pending.FlushAsync(retryOnError: !closing))
                    {
                        if (!closing)
                        {
                            if (release) releaseAfterRetry = true;
                            success = false;
                            return;
                        }
                        var details = pending.LastError is { } error ? AppMessage.FromException(error) : null;
                        var decision = active.ResolveSaveError(details);
                        if (decision == NotesDecision.Retry) continue;
                        if (decision == NotesDecision.Discard) break;
                        releaseAfterRetry = false;
                        active.SetReadOnly(false);
                        pending.ScheduleRetry();
                        success = false;
                        return;
                    }
                    if (!release) return;
                    active.Changed -= Changed;
                    pending.Dispose();
                    autosave = null;
                    owner = null;
                    releaseAfterRetry = false;
                    publish(this, new(Revision: revision));
                });
            }
            if (closing && success) closed = true;
            return success;
        }
        finally { access.Release(); }
    }
}
