using VerbaFabula.Core;

internal static class NotesAutosaveChecks
{
    internal static async Task RunAsync()
    {
        var clock = new ManualClock();
        var context = new EditorContext();
        var previousContext = SynchronizationContext.Current;
        var written = new List<byte>();
        var statuses = new List<(string, bool)>();
        var version = (byte)1;
        var error = new IOException("Disco non disponibile");
        var nextWrite = Task.CompletedTask;

        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            using var autosave = new NotesAutosave(
                () =>
                {
                    Check(SynchronizationContext.Current == context, "acquisizione nel contesto dell'editor");
                    return [version];
                },
                bytes =>
                {
                    written.Add(bytes.Single());
                    var write = nextWrite;
                    nextWrite = Task.CompletedTask;
                    return write;
                },
                (message, isError) =>
                {
                    Check(SynchronizationContext.Current == context, "stato nel contesto dell'editor");
                    statuses.Add((message, isError));
                }, clock);

            autosave.MarkChanged();
            clock.Advance(2);
            version++;
            autosave.MarkChanged();
            clock.Advance(2);
            context.Drain();
            Check(written.Count == 0, "il salvataggio attende tre secondi dall'ultima modifica");
            clock.Advance(1);
            context.Drain();
            Check(written.SequenceEqual(new byte[] { 2 }) && !autosave.HasPendingChanges, "salvataggio dell'ultima modifica");

            nextWrite = Task.FromException(error);
            version++;
            autosave.MarkChanged();
            clock.Advance(3);
            context.Drain();
            Check(autosave.HasPendingChanges && autosave.LastError == error &&
                statuses[^1] == ("Errore durante il salvataggio", true), "errore visibile e modifiche in attesa");
            clock.Advance(9);
            context.Drain();
            Check(written.Count == 2, "il nuovo tentativo attende dieci secondi");
            clock.Advance(1);
            context.Drain();
            Check(written.SequenceEqual(new byte[] { 2, 3, 3 }) && autosave.LastError is null &&
                !autosave.HasPendingChanges, "nuovo tentativo automatico");

            var writeInProgress = new TaskCompletionSource();
            nextWrite = writeInProgress.Task;
            version++;
            autosave.MarkChanged();
            var firstFlush = autosave.FlushAsync();
            version++;
            autosave.MarkChanged();
            var secondFlush = autosave.FlushAsync();
            Check(ReferenceEquals(firstFlush, secondFlush) && written.Count == 4, "salvataggi simultanei condividono la scrittura");
            writeInProgress.SetResult();
            context.Drain();
            Check(firstFlush.IsCompletedSuccessfully && await firstFlush &&
                written.SequenceEqual(new byte[] { 2, 3, 3, 4, 5 }), "salvataggio delle modifiche arrivate durante la scrittura");

            writeInProgress = new TaskCompletionSource();
            nextWrite = writeInProgress.Task;
            version++;
            autosave.MarkChanged();
            firstFlush = autosave.FlushAsync();
            secondFlush = autosave.FlushAsync(retryOnError: false);
            writeInProgress.SetException(error);
            context.Drain();
            Check(ReferenceEquals(firstFlush, secondFlush) && firstFlush.IsCompletedSuccessfully &&
                !await firstFlush && autosave.HasPendingChanges, "l'uscita riceve l'errore del salvataggio in corso");
            clock.Advance(10);
            context.Drain();
            Check(written.Count == 6, "l'uscita sospende i tentativi automatici");
            autosave.ScheduleRetry();
            clock.Advance(10);
            context.Drain();
            Check(written.Count == 7 && written[^1] == 6 && !autosave.HasPendingChanges &&
                statuses[^1] == ("Note salvate", false), "il nuovo tentativo riprende dopo l'annullamento dell'uscita");

            writeInProgress = new TaskCompletionSource();
            nextWrite = writeInProgress.Task;
            version++;
            autosave.MarkChanged();
            clock.Advance(3);
            context.Drain();
            version++;
            autosave.MarkChanged();
            writeInProgress.SetResult();
            context.Drain();
            Check(written.Count == 8 && written[^1] == 7 && autosave.HasPendingChanges,
                "le modifiche durante il salvataggio automatico attendono il loro intervallo");
            clock.Advance(3);
            context.Drain();
            Check(written.Count == 9 && written[^1] == 8 && !autosave.HasPendingChanges,
                "il salvataggio automatico riprende con l'ultima modifica");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException($"Note: {scenario}");
    }

    private sealed class EditorContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> pending = new();

        public override void Post(SendOrPostCallback callback, object? state) => pending.Enqueue((callback, state));

        internal void Drain()
        {
            while (pending.TryDequeue(out var work))
                work.Callback(work.State);
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private TimeSpan elapsed;
        private Alarm? alarm;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            alarm = new Alarm(callback, state, elapsed + dueTime);
            return alarm;
        }

        internal void Advance(int seconds)
        {
            elapsed += TimeSpan.FromSeconds(seconds);
            while (alarm is { } next && next.Due <= elapsed)
            {
                alarm = null;
                next.Fire();
            }
        }

        private sealed class Alarm(TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            private bool disposed;
            internal TimeSpan Due { get; } = due;

            internal void Fire()
            {
                if (disposed)
                    return;
                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(null);
                try
                {
                    callback(state);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => disposed = true;
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
