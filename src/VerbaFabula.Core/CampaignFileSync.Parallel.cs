using System.Runtime.ExceptionServices;

namespace VerbaFabula.Core;

internal sealed partial class CampaignFileSync
{
    private const int DefaultConcurrency = 4;

    // Only the offline benchmark overrides this value, scoped to its own execution flow.
    internal static AsyncLocal<int?> BenchmarkConcurrency { get; } = new();

    // Each phase joins all its workers before returning, even on cancellation or failure.
    // Callers can then commit, release a lease or remove staging files without racing I/O.
    private static void ForFiles<T>(IEnumerable<T> files, Action<T> process, CancellationToken ct = default)
    {
        var limit = BenchmarkConcurrency.Value ?? DefaultConcurrency;
        if (limit == 1 || files.TryGetNonEnumeratedCount(out int count) && count <= 1)
        {
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                process(file);
            }
            return;
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = limit, CancellationToken = ct };
        try { Parallel.ForEach(files, options, process); }
        catch (AggregateException errors)
        {
            // Preserve the original I/O or validation exception for the existing callers.
            var failure = errors.InnerExceptions.FirstOrDefault(e => e is not OperationCanceledException);
            ExceptionDispatchInfo.Throw(failure ?? errors.InnerExceptions[0]);
        }
    }

    // Workers own separate result slots. Merge into dictionaries in input order after the join.
    private static TResult[] MapFiles<T, TResult>(IEnumerable<T> files, Func<T, TResult> process,
        CancellationToken ct = default)
    {
        var items = files as T[] ?? files.ToArray();
        var results = new TResult[items.Length];
        ForFiles(Enumerable.Range(0, items.Length), i => results[i] = process(items[i]), ct);
        return results;
    }
}
