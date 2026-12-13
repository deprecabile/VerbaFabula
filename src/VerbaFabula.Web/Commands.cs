using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using VerbaFabula.Application;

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
                return Error(409, "Operazione sospesa. Controlla il PC.");
            if (requests.Count >= 512)
            {
                if (!completed.TryDequeue(out var oldest))
                    return Error(429, "Troppe operazioni in corso. Riprova tra poco.");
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
                    cmd.Character?.Length > 64000 || cmd.SettingId?.Length > 256)
                    return Error(400, "Richiesta incompleta o troppo lunga.");
                return Submit(device.Id, cmd.RequestId, () => Authorized(device), () => execute(cmd));
            });
        }
        Map("catalog/refresh", c => session.RefreshCatalogAsync(c.OperationId));
        Map("campaigns/create", c => session.CreateCampaignAsync(c.SettingId ?? "", c.Character, c.OperationId));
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
                        ? Results.Json(new { }) : Error(409, "Operazione non più annullabile.");
        });
    }

    internal IResult Result(string device, Guid id)
    {
        lock (gate)
        {
            if (!requests.TryGetValue((device, id), out var result))
                return Error(404, "Esito non disponibile. Controlla lo storico prima di riprovare.");
            if (result is null) return Accepted();
            string? message = result.Outcome switch
            {
                CommandOutcome.Cancelled => "Operazione annullata.",
                CommandOutcome.Rejected => "La partita è cambiata. Controlla lo stato prima di riprovare.",
                CommandOutcome.Failed => "Operazione non completata. Controlla il PC.",
                _ when result.Message != null => "Consulta il messaggio sul PC.",
                _ => null
            };
            return Results.Json(new { Outcome = result.Outcome.ToString(), message, result.MessageRecorded });
        }
    }
}
