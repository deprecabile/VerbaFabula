using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using VerbaFabula.Application;
using VerbaFabula.Core;

namespace VerbaFabula.Web;

public sealed partial class RemoteServer
{
    private sealed record CreatorAccess(Guid EditorId, string SettingId, bool Acquire = false);
    private sealed record CreatorCommand(Guid EditorId, Guid DraftId, long Revision, string Text, string Action,
        string? Message = null, int Index = -1, Guid? RequestId = null, Guid? CommandId = null,
        long? OperationId = null);

    private sealed class CreatorTab(Credential device, DateTimeOffset expires)
    {
        internal readonly Guid EditorId = Guid.NewGuid();
        internal readonly Credential Device = device;
        internal DateTimeOffset Expires = expires;
    }

    private readonly Dictionary<(string Device, Guid BrowserTab), CreatorTab> creatorTabs = [];

    private void MapCreator(WebApplication web)
    {
        web.MapPost("/api/creator/read", (HttpContext ctx, CreatorAccess input) =>
        {
            if (input.EditorId == Guid.Empty || input.SettingId is not { Length: > 0 and <= 256 })
                return Error(400, "web.error.badCommand");
            var device = Device(ctx);
            lock (gate)
            {
                if (!Authorized(device)) return Error(401, "web.error.deviceUnauthorized");
                var key = (device.Id, input.EditorId);
                if (creatorTabs.TryGetValue(key, out var tab) && tab.Expires <= Now)
                {
                    creatorTabs.Remove(key);
                    session.ReleaseCreator(tab.EditorId);
                    tab = null;
                }
                if (tab is null)
                {
                    if (creatorTabs.Count >= 512) return Error(429, "web.error.commandLimit");
                    tab = new(device, Now.AddSeconds(60));
                }
                var view = session.ReadCreator(input.SettingId, tab.EditorId, !paused && input.Acquire);
                if (view is null) return Results.Json(new { view = (object?)null });
                tab.Expires = Now.AddSeconds(60);
                creatorTabs[key] = tab;
                return CreatorResponse(view, null);
            }
        });
        web.MapPost("/api/creator/release", (HttpContext ctx, CreatorAccess input) =>
        {
            var device = Device(ctx);
            lock (gate)
            {
                if (!Authorized(device)) return Error(401, "web.error.deviceUnauthorized");
                if (creatorTabs.Remove((device.Id, input.EditorId), out var tab))
                    session.ReleaseCreator(tab.EditorId);
                return Results.Json(new { });
            }
        });
        web.MapPost("/api/creator/edit", EditCreatorFromWebAsync);
        web.MapPost("/api/creator/create", (HttpContext ctx, CreatorCommand input) =>
        {
            var device = Device(ctx);
            if (!ValidCreatorCommand(input) || input.CommandId is not Guid commandId || commandId == Guid.Empty ||
                input.OperationId is null) return Error(400, "web.error.badCommand");
            return Submit(device.Id, commandId, () => Authorized(device), () =>
            {
                return CreatorTabFor(device, input.EditorId) is { } tab
                    ? session.CreateFromCreatorAsync(ToCreatorEdit(input, tab, CreatorAction.Save), input.OperationId)
                    : Task.FromResult(new CommandResult(CommandOutcome.Rejected));
            });
        });
    }

    private async Task<IResult> EditCreatorFromWebAsync(HttpContext ctx, CreatorCommand input)
    {
        if (!ValidCreatorCommand(input) || !Enum.TryParse<CreatorAction>(input.Action, out var action) ||
            action.ToString() != input.Action) return Error(400, "web.error.badCommand");
        var device = Device(ctx);
        Task<CreatorResult> update;
        lock (gate)
        {
            if (!Authorized(device)) return Error(401, "web.error.deviceUnauthorized");
            if (paused || CreatorTabFor(device, input.EditorId) is not { } tab)
                return Error(409, "pg.readOnly");
            update = session.EditCreatorAsync(ToCreatorEdit(input, tab, action));
        }
        var result = await update;
        if (!Authorized(device)) return Error(401, "web.error.deviceUnauthorized");
        return CreatorResponse(result.View, result.Error);
    }

    private static bool ValidCreatorCommand(CreatorCommand input) =>
        input.EditorId != Guid.Empty && input.DraftId != Guid.Empty && input.Revision >= 0 &&
        input.Text is { Length: <= 64000 } && input.Message?.Length is not > 64000;

    private static CreatorEdit ToCreatorEdit(CreatorCommand input, CreatorTab tab, CreatorAction action) =>
        new(tab.EditorId, input.DraftId, input.Revision, input.Text, action, input.Message, input.Index, input.RequestId);

    private CreatorTab? CreatorTabFor(Credential device, Guid editorId)
    {
        if (!creatorTabs.TryGetValue((device.Id, editorId), out var tab) || tab.Expires <= Now) return null;
        tab.Expires = Now.AddSeconds(60);
        return tab;
    }

    private IResult CreatorResponse(CreatorView? view, AppMessage? error)
    {
        var loc = Localization;
        return Results.Json(new
        {
            View = view is null ? null : new
            {
                view.DraftId, view.SettingId, view.Title, view.Description, view.Revision, view.Text, view.Chat,
                view.Editing, view.RequestId, view.Ready, view.Conflicts, view.CanUndo,
                ErrorCode = view.Error is { } cause ? CreatorErrorCode(cause) : null,
                Error = view.Error is { } failure ? loc.Text(CreatorErrorCode(failure)) : null
            },
            ErrorCode = error is null ? null : CreatorErrorCode(error),
            Error = error is null ? null : loc.Text(CreatorErrorCode(error))
        });
    }

    private static string CreatorErrorCode(AppMessage error) => error.Code switch
    {
        "pg.cacheFailed" or "pg.saveFailed" or "pg.readOnly" or "pg.tooLong" => error.Code,
        _ => "pg.unavailable"
    };

    private void ReleaseCreatorTabs(Credential? revoked = null, bool all = false)
    {
        lock (gate)
        {
            foreach (var (key, tab) in creatorTabs.ToArray())
            {
                if (!all && tab.Device != revoked && Authorized(tab.Device) && tab.Expires > Now) continue;
                creatorTabs.Remove(key);
                session.ReleaseCreator(tab.EditorId);
            }
        }
    }
}
