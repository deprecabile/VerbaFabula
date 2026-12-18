using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using VerbaFabula.Application;
using VerbaFabula.Localization;

namespace VerbaFabula.Web;

public sealed partial class RemoteServer
{
    private sealed record Command(Guid RequestId, long? OperationId, Guid SessionId, Guid Selection,
        string? SettingId, string? Character, string? Message);
    private readonly Dictionary<(string Device, Guid Request), CommandResult?> requests = [];
    private readonly Queue<(string Device, Guid Request)> completed = [];

    // Admission and publication share the device gate. Pending requests have
    // no position in the eviction queue until their result is available.
    internal IResult Submit(string device, Guid id, Func<bool> authorized, Func<Task<CommandResult>> execute)
    {
        lock (gate)
        {
            var key = (device, id);
            if (requests.ContainsKey(key)) return Accepted();
            if (paused || !authorized())
                return Error(409, "web.error.commandPaused");
            if (requests.Count >= 512)
            {
                if (!completed.TryDequeue(out var oldest))
                    return Error(429, "web.error.commandLimit");
                requests.Remove(oldest);
            }
            requests.Add(key, null);
            _ = CompleteAsync(key, execute);
            return Accepted();
        }
    }

    private async Task CompleteAsync((string Device, Guid Request) key, Func<Task<CommandResult>> execute)
    {
        CommandResult result;
        try { result = await execute().ConfigureAwait(false); }
        catch (Exception) { result = new(CommandOutcome.Failed); }
        lock (gate)
        {
            requests[key] = result;
            completed.Enqueue(key);
        }
    }

    private void MapCommands(WebApplication web)
    {
        void Map(string path, Func<Command, Task<CommandResult>> execute)
        {
            web.MapPost("/api/" + path, (HttpContext ctx, Command cmd) =>
            {
                var device = Device(ctx);
                if (cmd.RequestId == Guid.Empty || cmd.OperationId is null || cmd.Message?.Length > 64000 ||
                    cmd.Character is not null || cmd.SettingId?.Length > 256)
                    return Error(400, "web.error.badCommand");
                return Submit(device.Id, cmd.RequestId, () => Authorized(device), () => execute(cmd));
            });
        }
        Map("catalog/refresh", c => session.RefreshCatalogAsync(c.OperationId));
        Map("campaigns/create", c => session.CreateCampaignAsync(c.SettingId ?? "", null, c.OperationId));
        Map("creator/open", c => session.OpenCreatorAsync(c.SettingId ?? "", c.OperationId));
        Map("campaigns/load", c => session.LoadCampaignAsync(c.Selection, c.OperationId));
        Map("campaigns/leave", c => session.LeaveCampaignAsync(c.SessionId, c.OperationId));
        Map("game/act", c => session.ActAsync(c.SessionId, c.Message ?? "", c.OperationId));
        Map("game/advise", c => session.AdviseAsync(c.SessionId, c.Message ?? "", c.OperationId));
        Map("game/prepare", c => session.RetryPreparationAsync(c.SessionId, c.OperationId));
        Map("game/clear-advisor", c => session.ClearAdvisorChatAsync(c.SessionId, c.OperationId));
        web.MapPost("/api/game/cancel", (HttpContext ctx, Command c) =>
        {
            lock (gate)
                return !paused && Authorized(Device(ctx)) &&
                    c.OperationId is long id && session.CancelCurrentOperation(id)
                        ? Results.Json(new { }) : Error(409, "web.error.cancelUnavailable");
        });
    }

    internal IResult Result(string device, Guid id)
    {
        lock (gate)
        {
            if (!requests.TryGetValue((device, id), out var result))
                return Error(404, "web.error.resultUnavailable");
            if (result is null) return Accepted();
            if (result.Outcome == CommandOutcome.Failed && result.Message is { } failure)
            {
                var loc = Localization;
                var checks = failure.Details.Prepend(failure).Select(m => ModelCheckPresentation.Format(m, loc.Text))
                    .OfType<string>().Distinct().ToArray();
                if (checks.Length != 0)
                    return Results.Json(new { Outcome = result.Outcome.ToString(), message = string.Join(" ", checks),
                        messageCode = (string?)null, result.MessageRecorded });
            }
            string? messageCode = result.Outcome switch
            {
                CommandOutcome.Cancelled => "web.command.cancelled",
                CommandOutcome.Rejected => "web.command.rejected",
                CommandOutcome.Failed => result.Message?.Code == "pg.cacheFailed" ? "pg.cacheFailed" : "web.command.failed",
                _ when result.Message?.Code == "pg.cacheFailed" => "pg.cacheFailed",
                _ when result.Message != null => "web.command.seePc",
                _ => null
            };
            return Results.Json(new { Outcome = result.Outcome.ToString(),
                message = messageCode is null ? null : Localization.Text(messageCode), messageCode, result.MessageRecorded });
        }
    }
}
