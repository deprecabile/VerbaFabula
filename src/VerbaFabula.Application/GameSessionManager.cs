using VerbaFabula.Core;

namespace VerbaFabula.Application;

public sealed partial class GameSessionManager : IGameSessionHost
{
    private readonly CampaignStore store;
    private readonly GameEngine engine;
    private readonly Lock gate = new();
    private readonly Queue<GameSessionState> notifications = new();
    private GameSessionState state = new();
    private readonly SessionUpdates updates = new();
    private SessionNotes? notes;
    private Task<CommandResult>? running;
    private CancellationTokenSource? cancellation;
    private Task cancellationCallbacks = Task.CompletedTask;
    private Task<CommandResult>? shutdown;

    public GameSessionManager(CampaignStore store, IAgentRunner runner, NarrativeInstructions? prompts = null,
        string? settingsPath = null)
    {
        this.store = store;
        engine = new GameEngine(store, runner, prompts, settingsPath);
        engine.Progress += OnProgress;
    }

    public GameSessionState Current { get { lock (gate) return state; } }
    public SessionUpdate ReadUpdate(Guid? since = null)
    {
        lock (gate) return updates.Read(state, since);
    }
    public SessionNotes? Notes { get { lock (gate) return notes; } }
    public SessionNotes? GetNotes(Guid sessionId)
    {
        lock (gate)
            return state.Campaign?.SessionId == sessionId && !state.Stopping &&
                state.Operation != GameOperation.Leave ? notes : null;
    }
    public event Action<GameSessionState>? StateChanged;

    // Only the desktop host configures the shared session, before play or while settings are open.
    public void SetAgentAvailability(bool available, string? notice = null)
    {
        lock (gate)
        {
            if (!state.Idle) throw new InvalidOperationException("Impossibile cambiare le impostazioni IA durante un’operazione.");
            if (notice != null && notice.IndexOfAny(['/', '\\']) >= 0)
                notice = "Controlla le impostazioni IA sul PC.";
            if (state.AgentsAvailable != available || state.AgentNotice != notice)
                Publish(state with { AgentsAvailable = available, AgentNotice = notice });
        }
    }

    // Publish in commit order. Slow or detached observers must never hold up the engine.
    private void Publish(GameSessionState next, CampaignRevision? revision = null)
    {
        next = next with { Version = state.Version + 1 };
        updates.Record(state, next, revision);
        state = next;
        notifications.Enqueue(state);
        if (notifications.Count == 1)
            ThreadPool.QueueUserWorkItem(_ => Notify());
    }

    private void Notify()
    {
        while (true)
        {
            GameSessionState next;
            lock (gate) next = notifications.Peek();
            if (StateChanged is { } handlers)
            {
                foreach (Action<GameSessionState> handler in handlers.GetInvocationList())
                {
                    try { handler(next); }
                    catch (Exception) { /* One faulty view cannot disconnect the others. */ }
                }
            }
            lock (gate)
            {
                notifications.Dequeue();
                if (notifications.Count == 0) return;
            }
        }
    }

    private static Task<CommandResult> Reject() =>
        Task.FromResult(new CommandResult(CommandOutcome.Rejected, "Comando non disponibile. Controlla lo stato della partita."));

    private Task<CommandResult> Start(long? expectedOperationId, GameOperation operation, string status, Func<GameSessionState, bool> allowed,
        Func<CancellationToken, Task<CommandResult>> execute)
    {
        lock (gate)
        {
            // A delayed request may arrive after another view has already completed a turn.
            if (!state.Idle || (expectedOperationId.HasValue && expectedOperationId != state.OperationId)
                || !allowed(state)) return Reject();
            var source = cancellation = new CancellationTokenSource();
            Publish(state with { Operation = operation, OperationId = state.OperationId + 1, Status = status });
            return running = Task.Run(async () =>
            {
                CommandResult result;
                try { result = await execute(source.Token); }
                catch (Exception ex) { result = Failure(ex); }

                Task callbacks;
                lock (gate)
                {
                    callbacks = cancellationCallbacks;
                    cancellationCallbacks = Task.CompletedTask;
                    // If cancellation wasn't requested, commit completion before a late
                    // cancel can race disposal. Otherwise wait for the registered callbacks.
                    if (callbacks.IsCompletedSuccessfully)
                    {
                        Complete(result);
                        source.Dispose();
                        return result;
                    }
                }
                try { await callbacks; }
                catch (Exception ex) { result = Failure(ex) with { MessageRecorded = result.MessageRecorded }; }
                finally { source.Dispose(); }
                lock (gate) Complete(result);
                return result;

                void Complete(CommandResult completed)
                {
                    cancellation = null;
                    running = null;
                    Publish(state with { Operation = null, Cancelling = false, Status = completed.Message });
                }
            });
        }
    }

    public bool CancelCurrentOperation(long operationId)
    {
        lock (gate)
        {
            if (!state.CanCancel || state.OperationId != operationId) return false;
            RequestCancellation();
            return true;
        }
    }

    private void RequestCancellation()
    {
        Publish(state with { Cancelling = true, Status = "Annullamento in corso…" });
        cancellationCallbacks = cancellation!.CancelAsync();
    }

    public Task<CommandResult> ShutdownAsync()
    {
        lock (gate)
        {
            if (shutdown is not null) return shutdown;
            if (state.CanCancel) RequestCancellation();
            var pending = running;
            bool pendingOperationBlocksShutdown = state.Operation is GameOperation.Leave or GameOperation.Delete;
            Publish(state with { Stopping = true, Status = "Chiusura della campagna in corso…" });
            return shutdown = Task.Run(async () =>
            {
                CommandResult result;
                try
                {
                    var previous = pending is null ? null : await pending;
                    if (previous is { Outcome: CommandOutcome.Failed or CommandOutcome.Cancelled } &&
                        pendingOperationBlocksShutdown)
                        result = previous;
                    else
                    {
                        lock (gate)
                            Publish(state with { Operation = GameOperation.Shutdown, OperationId = state.OperationId + 1 });
                        result = await CloseCampaignAsync(refresh: false);
                    }
                }
                catch (Exception ex) { result = Failure(ex); }
                lock (gate)
                {
                    bool stopped = result.Outcome == CommandOutcome.Completed;
                    if (stopped) engine.Progress -= OnProgress;
                    else shutdown = null;
                    Publish(state with { Operation = null, Stopping = stopped, Status = result.Message });
                }
                return result;
            });
        }
    }

    private static CommandResult Failure(Exception error) => error is OperationCanceledException
        ? new(CommandOutcome.Cancelled, "Operazione annullata.")
        : new(CommandOutcome.Failed, DisplayMessage(error.Message));

    // Local paths in IO diagnostics belong to the host, not to a shared view.
    private static string DisplayMessage(string message) =>
        message.Contains(":\\") || message.Contains(":/") || message.Contains("\\\\")
            ? "Impossibile completare l’operazione. Controlla i file locali e i permessi sul PC."
            : message;
}
