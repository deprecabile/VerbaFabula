using Microsoft.AspNetCore.Http;
using VerbaFabula.Application;

namespace VerbaFabula.Web;

public sealed record NoteRun(string Text, bool Bold = false, bool Italic = false, bool Underline = false);
public sealed record NoteParagraph(string? List, NoteRun[] Runs);

public interface IRemoteNotes
{
    IRemoteEditor CreateEditor();
}

public interface IRemoteEditor : INotesEditor
{
    NoteParagraph[] Document { get; }
    bool ReadOnly { get; }
    void Replace(NoteParagraph[] document);
}

public sealed partial class RemoteServer
{
    private sealed record NoteRequest(Guid SessionId, Guid EditorId, Guid? LeaseId, long Sequence, NoteParagraph[]? Document);
    private sealed record Lease(SessionNotes Notes, Credential Device, Guid Id, IRemoteEditor Editor)
    {
        public Guid LeaseId { get; } = Guid.NewGuid();
        public long Sequence;
        public DateTimeOffset LastSeen;
    }

    private readonly SemaphoreSlim edit = new(1);
    private Lease? lease;

    private bool LeaseExpired(Lease active, SessionNotes? current) =>
        active.Notes != current || active.Device.Revoked.IsCancellationRequested ||
        active.Device.Expires <= Now || active.LastSeen.AddSeconds(60) <= Now;

    private static bool ValidDocument(NoteParagraph[]? document)
    {
        if (document is not { Length: <= 10000 }) return false;
        int count = 0;
        foreach (var paragraph in document)
        {
            if (paragraph is not { List: null or "number" or "bullet", Runs: not null }) return false;
            foreach (var run in paragraph.Runs)
            {
                if (run?.Text is null || run.Text.Contains('\0')) return false;
                // Include embedded soft breaks in the budget for WPF inline elements.
                bool first = true;
                foreach (var line in run.Text.AsSpan().EnumerateLines())
                {
                    if (!first) count++;
                    if (!line.IsEmpty || run.Text.Length == 0) count++;
                    if (count > 30000) return false;
                    first = false;
                }
            }
        }
        return true;
    }

    private async Task<IResult> HandleNotesAsync(HttpContext ctx, string action, NoteRequest input)
    {
        var device = Device(ctx);
        if (input.EditorId == Guid.Empty) return Error(400, "web.error.invalidEditor");
        await edit.WaitAsync(ctx.RequestAborted);
        try
        {
            var current = session.GetNotes(input.SessionId);
            if (current is null || !Authorized(device)) return Conflict();
            if (lease is { } old && LeaseExpired(old, current))
                await ReleaseLeaseAsync();

            var active = lease?.Device == device && lease.Id == input.EditorId && lease.Notes == current ? lease : null;
            NoteParagraph[]? document = null;
            bool editing = false;
            bool saved = true;

            if (action == "open")
            {
                var candidate = active ?? new Lease(current, device, input.EditorId, notes.CreateEditor());
                var access = await current.OpenAsync(candidate.Editor);
                if (access == NotesAccess.Unavailable)
                    return Error(409, "web.error.noteRead");
                if (access == NotesAccess.Editing) lease = active = candidate;
                await candidate.Editor.InvokeAsync(() =>
                {
                    document = candidate.Editor.Document;
                    return Task.CompletedTask;
                });
            }
            else
            {
                if (active is null || input.LeaseId != active.LeaseId) return Conflict();
                switch (action)
                {
                    case "update":
                        if (input.Sequence != active.Sequence + 1) return Conflict();
                        if (!ValidDocument(input.Document)) return Error(400, "web.error.noteFormat");
                        await active.Editor.InvokeAsync(() =>
                        {
                            if (!active.Editor.ReadOnly && Authorized(device))
                            {
                                active.Editor.Replace(input.Document!);
                                active.Sequence = input.Sequence;
                            }
                            return Task.CompletedTask;
                        });
                        if (input.Sequence != active.Sequence) return Conflict();
                        break;
                    case "flush": saved = await current.FlushAsync(active.Editor); break;
                    case "release": saved = await ReleaseLeaseAsync(); break;
                    case "ping": break;
                    default: return Error(404, "web.error.noteAction");
                }
            }

            if (active != null && active == lease)
            {
                active.LastSeen = Now;
                editing = !active.Editor.ReadOnly;
            }
            if (!Authorized(device)) return Error(401, "web.error.deviceUnauthorized");
            var snapshot = session.Current;
            if (snapshot.Campaign?.SessionId != input.SessionId || snapshot.Notes is not { } state ||
                session.GetNotes(input.SessionId) != current)
                return Conflict();
            var statusCode = StateUpdates.NoteStatusCode(state, saved);
            return Results.Json(new
            {
                editing, leaseId = active?.LeaseId, sequence = active?.Sequence ?? 0, state.Revision, document,
                status = WebLocalization.For(snapshot.UiLanguage).Text(statusCode), statusCode,
                state.Pending, error = !saved || state.Error
            });
        }
        finally { edit.Release(); }

        IResult Conflict() => Error(409, "web.error.noteConflict");
    }

    private async Task<bool> ReleaseLeaseAsync()
    {
        if (lease is not { } active) return true;
        lease = null;
        // If saving fails SessionNotes keeps the editor alive and retries automatically.
        return await active.Notes.ReleaseAsync(active.Editor);
    }

    private async Task ReleaseAllNotesAsync()
    {
        await edit.WaitAsync();
        try { await ReleaseLeaseAsync(); }
        finally { edit.Release(); }
    }

    private async Task CleanupAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                ReleaseCreatorTabs();
                await edit.WaitAsync(token);
                try
                {
                    if (lease is { } active && LeaseExpired(active, session.Notes))
                        await ReleaseLeaseAsync();
                }
                finally { edit.Release(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
