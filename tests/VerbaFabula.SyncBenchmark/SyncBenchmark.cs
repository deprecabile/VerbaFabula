using System.Diagnostics;
using System.Globalization;
using VerbaFabula.Core;

internal static class SyncBenchmark
{
    // Each limit appears once in each position. Avoid giving one limit all cold runs.
    private static readonly int[][] Orders = [[1, 2, 8, 4], [2, 4, 1, 8], [4, 8, 2, 1], [8, 1, 4, 2]];
    private sealed record Sample(int Pages, int Changes, int Limit, double Read, double Save, double View, double Idle)
    {
        public double Cycle => Read + Save + View;
    }

    internal static void Run(string root, string settingsRoot)
    {
        Console.WriteLine($"Benchmark offline, {Environment.ProcessorCount} processori logici. Tempi in ms.");
        List<Sample> samples = [];
        var previous = CampaignFileSync.BenchmarkConcurrency.Value;
        try
        {
            foreach (var pages in new[] { 500, 2000 })
            {
                CampaignFileSync.BenchmarkConcurrency.Value = 4;
                var store = new CampaignStore(settingsRoot, Path.Combine(root, "campagne"));
                var data = store.Create(store.ListSettings().Single(setting => setting.Id == "high_fantasy"), null);
                var wiki = new Dictionary<string, string>(data.Wiki);
                for (int i = 0; wiki.Count < pages; i++) wiki.Add(Page(i), Body(i, 0));
                data = store.Save(data with { Wiki = wiki });
                Open(data);
                int iteration = 0;
                Measure(4, pages / 20); // Warm up serialization, file access and the worker pool.
                foreach (var order in Orders)
                foreach (int limit in order)
                foreach (int changes in new[] { 1, pages / 20 })
                    samples.Add(Measure(limit, changes));

                Sample Measure(int limit, int changes)
                {
                    CampaignFileSync.BenchmarkConcurrency.Value = limit;
                    var timer = Stopwatch.StartNew();
                    var current = store.Read(data.Path);
                    var read = timer.Elapsed.TotalMilliseconds;
                    if (current.Revision != data.Revision || current.Wiki.Count != pages)
                        throw new InvalidDataException("Revisione del benchmark incoerente.");
                    var updated = new Dictionary<string, string>(current.Wiki);
                    iteration++;
                    for (int i = 0; i < changes; i++) updated[Page(i)] = Body(i, iteration);

                    timer.Restart();
                    data = store.Save(current with { Wiki = updated });
                    var save = timer.Elapsed.TotalMilliseconds;
                    timer.Restart();
                    string view = Open(data);
                    var sync = timer.Elapsed.TotalMilliseconds;
                    timer.Restart();
                    Open(data);
                    var idle = timer.Elapsed.TotalMilliseconds;
                    for (int i = 0; i < changes; i++)
                    {
                        var page = Page(i);
                        if (File.ReadAllText(Path.Combine(view, "wiki", page)) != updated[page] ||
                            File.ReadAllText(Path.Combine(data.Path, "stato", "wiki", page)) != updated[page])
                            throw new InvalidDataException("Contenuto errato dopo la sincronizzazione.");
                    }
                    return new(pages, changes, limit, read, save, sync, idle);
                }
                Console.WriteLine($"Completate {pages} pagine, {Orders.Length} ripetizioni per combinazione.");
            }
        }
        finally { CampaignFileSync.BenchmarkConcurrency.Value = previous; }

        Console.WriteLine("Pagine Modificate Limite Lettura Salvataggio Vista Invariata Ciclo");
        var scores = new Dictionary<int, double>();
        foreach (var scenario in samples.GroupBy(s => (s.Pages, s.Changes)))
        {
            var serial = Median(scenario.Where(s => s.Limit == 1).Select(s => s.Cycle));
            foreach (var group in scenario.GroupBy(s => s.Limit).OrderBy(g => g.Key))
            {
                var cycle = Median(group.Select(s => s.Cycle));
                scores[group.Key] = scores.GetValueOrDefault(group.Key) + Math.Log(cycle / serial);
                Console.WriteLine(FormattableString.Invariant(
                    $"{scenario.Key.Pages} {scenario.Key.Changes} {group.Key} {Median(group.Select(s => s.Read)):F1} {Median(group.Select(s => s.Save)):F1} {Median(group.Select(s => s.View)):F1} {Median(group.Select(s => s.Idle)):F1} {cycle:F1}"));
            }
        }
        // Normalize against serial so both sizes and both workloads have equal weight.
        foreach (var (limit, score) in scores)
            Console.WriteLine($"Limite {limit}, tempo relativo {Math.Exp(score / 4).ToString("P1", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"Limite migliore: {scores.MinBy(pair => pair.Value).Key}");
    }

    private static string Open(CampaignData data)
    {
        using var view = CampaignWorkspace.Open(data, AgentRole.GameMaster);
        return view.Path;
    }

    private static string Page(int index) => $"pubblica/prova/{index:D4}.md";
    private static string Body(int index, int version) => $"# Pagina {index:D4}\n" + new string('x', 2048) + $"{version:D4}";

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }
}
