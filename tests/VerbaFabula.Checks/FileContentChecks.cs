using System.Text;
using System.Text.Json;
using VerbaFabula.Core;

internal static class FileContentChecks
{
    internal static void Run(string root)
    {
        var folder = Path.Combine(root, "confronto-binario");
        var path = Path.Combine(folder, "nuova", "pagina.md");
        var text = FileContent.Text("Città\r\n🌒");
        Check(!text.Matches(path), "percorso assente");
        text.WriteNew(path, durable: true);
        Check(text.Matches(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes("Città\r\n🌒")),
            "scrittura UTF-8 senza BOM");

        var unchangedTime = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "Cittè\r\n🌒");
        File.SetLastWriteTimeUtc(path, unchangedTime);
        Check(!text.Matches(path), "contenuto diverso a parità di lunghezza e data");

        var binary = File.ReadAllBytes(path);
        binary[0] = 0xff;
        File.WriteAllBytes(path, binary);
        Check(!text.Matches(path), "contenuto che non si può decodificare come testo");
        FileContent.Read(path).Replace(Path.Combine(folder, "copia.bin"));
        Check(FileContent.Read(path).Matches(Path.Combine(folder, "copia.bin")), "copia binaria");

        text.Replace(path);
        Check(text.Matches(path), "sostituzione atomica");
        try
        {
            FileContent.Text("\ud800").Replace(path);
            throw new InvalidDataException("La sostituzione ha accettato testo non valido.");
        }
        catch (EncoderFallbackException) { }
        Check(text.Matches(path) && Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1,
            "sostituzione fallita senza residui");

        var jsonPath = Path.Combine(folder, "storico.json");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        var history = Enumerable.Repeat(new { Turno = 10, Testo = new string('a', 1000) }, 100).ToArray();
        var json = FileContent.Json(history, options);
        json.WriteNew(jsonPath);
        Check(json.Matches(jsonPath) &&
            File.ReadAllBytes(jsonPath).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(history, options)),
            "serializzazione JSON identica");
        using (var stream = new FileStream(jsonPath, FileMode.Open))
            stream.SetLength(stream.Length - 1);
        Check(!json.Matches(jsonPath), "JSON troncato");
        json.Replace(jsonPath);
        File.AppendAllText(jsonPath, " ");
        Check(!json.Matches(jsonPath), "JSON con byte finale aggiunto");

        var largeText = FileContent.Text(new string('a', 8191) + "🌒" + new string('è', 4 * 1024 * 1024));
        largeText.Replace(path);
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool matches = largeText.Matches(path);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(matches && allocated < 512 * 1024, "confronto di testo esteso con memoria limitata");
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidDataException($"Confronto binario: {context}.");
    }
}
