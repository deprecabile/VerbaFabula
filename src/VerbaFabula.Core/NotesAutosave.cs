namespace VerbaFabula.Core;

// Use from the editor's synchronization context. Save receives an independent snapshot.
public sealed class NotesAutosave : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly Func<byte[]> capture;
    private readonly Func<byte[], Task> save;
    private readonly Action<AppMessage, bool> status;
    private readonly TimeProvider timeProvider;
    private CancellationTokenSource? scheduled;
    private Task<bool>? flush;
    private long revision;
    private long savedRevision;
    private bool retryAfterFlush;
    private bool drainChanges;
    private bool disposed;

    public NotesAutosave(Func<byte[]> capture, Func<byte[], Task> save, Action<AppMessage, bool> status,
        TimeProvider? timeProvider = null)
    {
        this.capture = capture;
        this.save = save;
        this.status = status;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool HasPendingChanges => revision != savedRevision;
    public Exception? LastError { get; private set; }

    public void MarkChanged()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        revision++;
        if (LastError is null)
            status(new AppMessage("notes.dirty"), false);
        if (drainChanges)
            return;
        if (flush is not null || LastError is null)
            Schedule(Debounce);
        else if (scheduled is null)
            Schedule(RetryDelay);
    }

    public Task<bool> FlushAsync(bool retryOnError = true) => FlushAsync(retryOnError, drain: true);

    private Task<bool> FlushAsync(bool retryOnError, bool drain)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CancelScheduled();
        if (flush is not null)
        {
            drainChanges = true;
            retryAfterFlush &= retryOnError;
            return flush;
        }
        if (!HasPendingChanges)
            return Task.FromResult(true);

        drainChanges = drain;
        retryAfterFlush = retryOnError;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        flush = completion.Task;
        _ = SavePendingAsync(completion);
        return completion.Task;
    }

    public void ScheduleRetry()
    {
        if (!disposed && HasPendingChanges && flush is null)
            Schedule(RetryDelay);
    }

    public void Dispose()
    {
        disposed = true;
        CancelScheduled();
    }

    private async Task SavePendingAsync(TaskCompletionSource<bool> completion)
    {
        try
        {
            status(new AppMessage("notes.saving"), false);
            do
            {
                var capturedRevision = revision;
                await save(capture());
                savedRevision = capturedRevision;
                LastError = null;
            }
            while (!disposed && drainChanges && HasPendingChanges);
            if (!disposed)
                status(HasPendingChanges ? new AppMessage("notes.dirty") : new AppMessage("notes.saved"), false);
        }
        catch (Exception error)
        {
            LastError = error;
            if (!disposed)
                status(new AppMessage("notes.failed"), true);
        }
        finally
        {
            flush = null;
            drainChanges = false;
            if (LastError is not null && retryAfterFlush)
                ScheduleRetry();
            completion.SetResult(!HasPendingChanges);
        }
    }

    private void Schedule(TimeSpan delay)
    {
        CancelScheduled();
        scheduled = new CancellationTokenSource();
        _ = SaveAfterDelayAsync(delay, scheduled);
    }

    private async Task SaveAfterDelayAsync(TimeSpan delay, CancellationTokenSource timer)
    {
        try
        {
            await Task.Delay(delay, timeProvider, timer.Token);
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            timer.Dispose();
        }
        if (ReferenceEquals(scheduled, timer))
        {
            scheduled = null;
            await FlushAsync(retryOnError: true, drain: false);
        }
    }

    private void CancelScheduled()
    {
        var timer = scheduled;
        scheduled = null;
        timer?.Cancel();
    }
}
