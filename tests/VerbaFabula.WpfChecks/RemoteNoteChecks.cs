using System.IO;
using VerbaFabula.Desktop;
using VerbaFabula.Web;

internal static class RemoteNoteChecks
{
    internal static void Run()
    {
        var editors = new RemoteNotes();
        var browser = editors.CreateEditor();
        browser.LoadDocument(null);
        browser.SetReadOnly(false);
        browser.Replace([
            new(null, [new("Città", true), new(" e ", false, true), new("porti", false, false, true)]),
            new("bullet", [new("Primo")]), new("bullet", [new("Secondo")]),
            new("number", [new("Ancora", true, true, true)]),
            new(null, [new("Epilogo", true), new("\n", true), new("Seconda riga")])
        ]);
        var desktop = new NotesPanel();
        desktop.LoadDocument(browser.CaptureDocument());
        var other = editors.CreateEditor();
        other.LoadDocument(desktop.CaptureDocument());
        var rows = other.Document;
        if (!string.Join("\n", rows.Select(row => string.Concat(row.Runs.Select(run => run.Text))))
                .Replace("\r\n", "\n").EndsWith("Epilogo\nSeconda riga", StringComparison.Ordinal))
            throw new InvalidDataException("A capo perso tra testo formattato e normale. " +
                System.Text.Json.JsonSerializer.Serialize(rows));
        if (rows.Length != 5 || rows[0].Runs is not [{ Text: "Città", Bold: true }, { Italic: true }, { Underline: true }] ||
            rows[1].List != "bullet" || rows[2].List != "bullet" || rows[3].List != "number" ||
            rows[3].Runs is not [{ Bold: true, Italic: true, Underline: true }] || rows[4].List != null)
            throw new InvalidDataException("Formattazione persa tra editor web, RTF e WPF. " +
                System.Text.Json.JsonSerializer.Serialize(rows));
        try
        {
            other.LoadDocument("{\\rtf1{\\object}}"u8.ToArray());
            throw new InvalidOperationException("Oggetto RTF accolto dall’editor remoto.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("OK note RTF condivise tra editor web e WPF.");
    }
}
