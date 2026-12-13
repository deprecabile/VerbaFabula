using VerbaFabula.Core;

namespace VerbaFabula.Application;

public sealed partial class GameSessionManager
{
    public Task<CommandResult> ActAsync(Guid sessionId, string message, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Act, "Il Game Master sta risolvendo la tua azione…",
            s => s.CanAct && s.Campaign!.SessionId == sessionId && !string.IsNullOrWhiteSpace(message),
            ct => RunGameAsync(() => engine.ActAsync(path!, message, ct), message));

    public Task<CommandResult> AdviseAsync(Guid sessionId, string message, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Advise, "Il Consulente sta rispondendo…",
            s => s.CanAdvise && s.Campaign!.SessionId == sessionId && !string.IsNullOrWhiteSpace(message),
            ct => RunGameAsync(() => engine.AdviseAsync(path!, message, ct), message));

    public Task<CommandResult> ClearAdvisorChatAsync(Guid sessionId, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.ClearAdvisor, "Pulizia della chat del Consulente…",
            s => s.CanClearAdvisor && s.Campaign!.SessionId == sessionId,
            ct => RunGameAsync(() => Task.FromResult(store.ClearAdvisorChat(path!, ct))));

    public Task<CommandResult> RetryPreparationAsync(Guid sessionId, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Prepare, "Preparazione della scena…",
            s => s.CanPrepare && s.Campaign!.SessionId == sessionId,
            ct => RunGameAsync(() => engine.PrepareAsync(path!, ct)));

    private async Task<CommandResult> RunGameAsync(Func<Task<CampaignView>> run, string? message = null)
    {
        var before = Current;
        CommandResult result;
        try
        {
            var view = await run();
            Show(view);
            var outcome = view.Interruption switch
            {
                PreparationInterruption.Cancelled => CommandOutcome.Cancelled,
                PreparationInterruption.Failed => CommandOutcome.Failed,
                _ => CommandOutcome.Completed
            };
            result = new(outcome, view.Notice is { } notice ? DisplayMessage(notice)
                : view.NeedsPreparation ? "La preparazione della campagna è in sospeso." : null);
        }
        catch (Exception ex)
        {
            result = Failure(ex);
            if (Current.Campaign is not null)
            {
                try { Show(store.LoadView(path!)); }
                catch (Exception reload)
                {
                    result = result with { Message = $"{result.Message} Impossibile rileggere il salvataggio. {DisplayMessage(reload.Message)}" };
                }
            }
            else
            {
                ReleaseCampaign();
                Scan();
            }
        }

        // The player exchange can already be durable when the following preparation fails.
        if (message is null || before.Campaign is not { } previous || Current.Campaign is not { } now) return result;
        bool advisor = before.Operation == GameOperation.Advise;
        int length = advisor ? previous.AdvisorChat.Length : previous.GameChat.Length;
        var history = advisor ? now.AdvisorChat : now.GameChat;
        return result with { MessageRecorded = history.Skip(length).Any(line => line.Speaker == "Giocatore" && line.Text == message) };
    }

    private void OnProgress(string message, CampaignView? view)
    {
        if (view is not null) Show(view);
        lock (gate)
            if (!state.Cancelling && !state.Stopping) Publish(state with { Status = message });
    }

    private void Show(CampaignView view)
    {
        var campaign = new PlayingCampaign(sessionId, view.Info.SettingTitle, view.Info.Number, view.Info.CharacterName,
            view.Turn, view.Phase, view.NeedsPreparation, view.Scene, view.Journal,
            [.. view.GameChat], [.. view.AdvisorChat], [.. view.CharacterSections]);
        // Only the admitted command publishes campaign data. Compare long histories on
        // its worker before taking the gate, so neither view has to scan them again.
        var revision = CampaignRevision.Compare(Current.Campaign, campaign);
        lock (gate)
        {
            notes ??= new SessionNotes(store, view.Info.Path, OnNotesChanged);
            var preparation = !view.NeedsPreparation ? null :
                view.Interruption is PreparationInterruption.Failed or PreparationInterruption.Cancelled
                    ? DisplayMessage(view.Notice ?? "Riprendi la preparazione dallo stato salvato.")
                    : state.PreparationNotice;
            Publish(state with
            {
                Campaign = campaign, Notes = state.Notes ?? new NotesState(), PreparationNotice = preparation
            }, revision);
        }
    }

    private void OnNotesChanged(SessionNotes source, NotesState next)
    {
        lock (gate)
            if (notes == source && state.Notes != next) Publish(state with { Notes = next });
    }
}
