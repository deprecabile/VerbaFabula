using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using VerbaFabula.Core;

internal static class IncrementalChecks
{
    private static readonly DateTime Sentinel = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private const string ChangedPage = "wiki/pubblica/prova/23.md";
    private const string UnchangedPage = "wiki/pubblica/prova/24.md";

    internal static void Run(string root, string settingsRoot)
    {
        var folder = Path.Combine(root, "confronto-incrementale");
        var store = new CampaignStore(settingsRoot, Path.Combine(folder, "campagne"));
        var data = store.Create(store.ListSettings().Single(setting => setting.Id == "high_fantasy"), null);
        var wiki = new Dictionary<string, string>(data.Wiki);
        for (int i = 0; i < 500; i++)
            wiki[$"pubblica/prova/{i}.md"] = $"# Pagina {i}\n" + new string('x', 2048);
        data = store.Save(data with { Wiki = wiki });

        var state = Path.Combine(data.Path, "stato");
        var fullState = Path.Combine(folder, ".creazione-confronto");
        var timer = Stopwatch.StartNew();
        CampaignFileSync.Instance.SaveState(fullState, data with { Revision = 0 }, CancellationToken.None);
        int fullStateCount = Report("stato completo", Path.Combine(fullState, "stato"), timer).Length;

        timer.Restart();
        string view = OpenWorkspace(data);
        int fullViewCount = Report("workspace completo", view, timer).Length;
        Check(fullStateCount >= 500 && fullViewCount >= 500, "dimensione della campagna di prova");

        Stamp(state);
        Stamp(view);
        var stateIdentity = FileIdentity(Path.Combine(state, UnchangedPage));
        var viewIdentity = FileIdentity(Path.Combine(view, UnchangedPage));
        var newText = "# Cambiata\n" + new string('y', 2048);
        wiki = new Dictionary<string, string>(data.Wiki) { ["pubblica/prova/23.md"] = newText };

        timer.Restart();
        data = store.Save(data with { Wiki = wiki });
        Expect(Report("stato con una pagina aggiornata", state, timer), "campagna.json", ChangedPage);
        timer.Restart();
        Check(OpenWorkspace(data) == view, "riuso del workspace");
        Expect(Report("workspace con una pagina aggiornata", view, timer), ChangedPage);
        Check(File.ReadAllText(Path.Combine(state, ChangedPage)) == newText &&
              File.ReadAllText(Path.Combine(view, ChangedPage)) == newText, "contenuto pubblicato");
        Check(FileIdentity(Path.Combine(state, UnchangedPage)) == stateIdentity &&
              FileIdentity(Path.Combine(view, UnchangedPage)) == viewIdentity, "identità dei file invariati");

        Stamp(view);
        timer.Restart();
        OpenWorkspace(data);
        Expect(Report("workspace invariato", view, timer));

        string localPage = Path.Combine(view, ChangedPage);
        File.WriteAllText(localPage, newText.Replace('y', 'z'));
        File.SetLastWriteTimeUtc(localPage, Sentinel);
        Check(new FileInfo(localPage).Length == Encoding.UTF8.GetByteCount(newText), "lunghezza della modifica locale");
        OpenWorkspace(data);
        Expect(ChangedFiles(view), ChangedPage);
        Check(File.ReadAllText(localPage) == newText, "ripristino di una modifica locale a parità di data e lunghezza");

        Stamp(state);
        data = store.Save(data with { PendingWikiReview = !data.PendingWikiReview });
        Expect(ChangedFiles(state), "campagna.json");

        var plot = new Plot("prova", "Prova", "local", data.LocationId, "open", "Prima");
        data = store.Save(data with { Plots = [plot] });
        OpenWorkspace(data);
        Stamp(state);
        Stamp(view);
        data = store.Save(data with { Plots = [plot with { Notes = "Dopo" }] });
        Expect(ChangedFiles(state), "campagna.json", "trame/trama_prova.json");
        OpenWorkspace(data);
        Expect(ChangedFiles(view), "fonti/trame.json");

        Stamp(state);
        Stamp(view);
        byte[] notes = Encoding.ASCII.GetBytes(@"{\rtf1 Note riservate}");
        store.SaveNotesAsync(data.Path, notes).GetAwaiter().GetResult();
        OpenWorkspace(data);
        Expect(ChangedFiles(state));
        Expect(ChangedFiles(view));
        Check(File.ReadAllBytes(Path.Combine(data.Path, "note.rtf")).SequenceEqual(notes), "note salvate separatamente");
    }

    private static string OpenWorkspace(CampaignData data)
    {
        using var workspace = CampaignWorkspace.Open(data, AgentRole.GameMaster);
        return workspace.Path;
    }

    private static void Stamp(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(file, Sentinel);
    }

    private static FileInfo[] ChangedFiles(string directory) => new DirectoryInfo(directory)
        .EnumerateFiles("*", SearchOption.AllDirectories).Where(file => file.LastWriteTimeUtc != Sentinel).ToArray();

    private static FileInfo[] Report(string label, string directory, Stopwatch timer)
    {
        timer.Stop();
        var files = ChangedFiles(directory);
        string unit = files.Length == 1 ? "documento" : "documenti";
        Console.WriteLine($"{label} — {files.Length} {unit}, {files.Sum(file => file.Length)} byte logici di destinazione, {timer.Elapsed.TotalMilliseconds:F1} ms");
        return files;
    }

    private static void Expect(FileInfo[] actual, params string[] expected)
    {
        var names = actual.Select(file => file.FullName.Replace(Path.DirectorySeparatorChar, '/')).ToArray();
        Check(names.Length == expected.Length &&
              expected.All(path => names.Any(name => name.EndsWith("/" + path, StringComparison.Ordinal))),
            $"file aggiornati [{string.Join(", ", names)}], file attesi [{string.Join(", ", expected)}]");
    }

    private static FileId? FileIdentity(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var file = File.OpenHandle(path);
        Check(GetFileInformationByHandleEx(file, 18, out var identity, (uint)Marshal.SizeOf<FileId>()),
            "identificativo Windows del file");
        return identity;
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidDataException($"Sincronizzazione incrementale: {context}.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FileId(ulong VolumeSerialNumber, ulong Low, ulong High);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out FileId info, uint size);
}
