using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

[TestClass, TestCategory("Translation")]
public sealed class TranslationCacheChecks : CheckFixture
{
    private const string SettingId = "sample";
    private const string Index = "wiki/pubblica/indice.md";

    private string Root => Path.Combine(Scratch, "multilang");
    private string Scenario => Path.Combine(Root, "spa", "scenario", SettingId);

    [TestMethod]
    [DataRow("pt", "por", "pt")]
    [DataRow("vi", "vie", "vi")]
    [DataRow("it", "ita", "it")]
    [DataRow("en", "eng", "en")]
    [DataRow("pt-BR", "por-br", "pt-BR")]
    [DataRow("por-br", "por-br", "pt-BR")]
    [DataRow("zh-Hans", "zho-hans", "zh-Hans")]
    public void FolderUsesLanguageCodes(string code, string expected, string locale)
    {
        Assert.AreEqual(expected, LanguageCode.Normalize(code));
        Assert.AreEqual(locale, LanguageCode.Locale(expected));
        Assert.AreEqual(expected, TranslationFolder.Name(new(code)));
        Assert.IsTrue(new CampaignLanguage(code).Matches(expected));
        var input = Materials("original");
        new TranslationCache(Root, new(code)).Publish(null, input, Materials("translation"), default);
        Assert.IsNotNull(new TranslationCache(Root, new(expected)).Read(null, input));
    }

    [TestMethod]
    public void ReplacesCacheFromPreviousSegmentation()
    {
        var cache = new TranslationCache(Root, new("spa"));
        var originals = Materials("italiano");
        cache.Publish(SettingId, originals, Materials("elAuren"), default);
        var path = Path.Combine(Scenario, ".translation-cache.json");
        var entry = JsonNode.Parse(File.ReadAllText(path))!;
        entry["version"] = 1;
        File.WriteAllText(path, entry.ToJsonString());
        Assert.IsNull(cache.Read(SettingId, originals));
        var replacement = Materials("el Auren");
        cache.Publish(SettingId, originals, replacement, default);
        Assert.AreEqual(replacement[Index], cache.Read(SettingId, originals)![Index]);
    }

    [TestMethod]
    public void ReuseOnlyMatchingCompleteTrees()
    {
        var originals = Materials("italiano");
        var translated = Materials("español");
        var cache = new TranslationCache(Root, new("es"));
        Assert.IsNull(cache.Read(SettingId, originals));
        cache.Publish(SettingId, originals, translated, default);
        Assert.IsTrue(File.Exists(Path.Combine(Scenario, "ambientazione.json")));
        Assert.AreEqual(translated[Index], File.ReadAllText(Path.Combine(Scenario, Index)));
        Assert.AreEqual(translated[Index], cache.Read(SettingId, originals.Reverse().ToDictionary())![Index]);

        var changed = Materials("changed");
        Assert.IsNull(cache.Read(SettingId, changed));
        var renamed = new Dictionary<string, string>(originals);
        Assert.IsTrue(renamed.Remove(Index, out var index));
        renamed.Add("wiki/pubblica/nuovo.md", index);
        Assert.IsNull(cache.Read(SettingId, renamed));

        var emptyFolder = Directory.CreateDirectory(Path.Combine(Scenario, "extra"));
        Assert.IsNull(cache.Read(SettingId, originals));
        emptyFolder.Delete();
        var added = Path.Combine(Scenario, "extra.md");
        File.WriteAllText(added, "extra");
        Assert.IsNull(cache.Read(SettingId, originals));
        File.Delete(added);
        File.WriteAllText(Path.Combine(Scenario, Index), "corrupt");
        Assert.IsNull(cache.Read(SettingId, originals));
        cache.Publish(SettingId, originals, translated, default);
        Assert.AreEqual(translated[Index], cache.Read(SettingId, originals)![Index]);
        File.Delete(Path.Combine(Scenario, Index));
        Assert.IsNull(cache.Read(SettingId, originals));
    }

    [TestMethod]
    public void ScopeTranslationsByLanguageAndMaterial()
    {
        var originals = Materials("italiano");
        var first = new TranslationCache(Root, new("sr-Latn"));
        var alias = new TranslationCache(Root, new("srp-latn"));
        var second = new TranslationCache(Root, new("srp-cyrl"));
        first.Publish(SettingId, originals, Materials("Latin"), default);
        Assert.AreEqual("# Latin\r\n", alias.Read(SettingId, originals)![Index]);
        Assert.IsNull(second.Read(SettingId, originals));
        Assert.IsNull(first.Read("other", originals));

        var templates = new Dictionary<string, string> { ["terms.json"] = "{}", ["comuni.md"] = "Istruzioni" };
        first.Publish(null, templates, templates, default);
        Assert.AreEqual(templates["comuni.md"], File.ReadAllText(Path.Combine(Root, "srp-latn", "sys_prompts", "comuni.md")));
        Assert.IsNull(second.Read(null, templates));
        Assert.AreEqual("# Latin\r\n", first.Read(SettingId, originals)![Index]);

        var oneCustom = new TranslationCache(Root, new("und", "Variante / una"));
        var anotherCustom = new TranslationCache(Root, new("und", "Variante / due"));
        oneCustom.Publish(SettingId, originals, Materials("Uno"), default);
        anotherCustom.Publish(SettingId, originals, Materials("Due"), default);
        Assert.AreEqual("# Uno\r\n", oneCustom.Read(SettingId, originals)![Index]);
        Assert.AreEqual("# Due\r\n", anotherCustom.Read(SettingId, originals)![Index]);
        Assert.HasCount(2, Directory.GetDirectories(Root, "und-*"));

        var deviceTag = new TranslationCache(Root, new("con"));
        deviceTag.Publish(SettingId, originals, Materials("Cofán"), default);
        Assert.AreEqual("# Cofán\r\n", deviceTag.Read(SettingId, originals)![Index]);
    }

    [TestMethod]
    public void RejectUnsafeAndCancelledPublication()
    {
        var cache = new TranslationCache(Root, new("es"));
        var originals = Materials("italiano");
        var translated = Materials("español");
        cache.Publish(SettingId, originals, translated, default);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => cache.Publish(SettingId, originals, Materials("otro"), cancelled.Token));
        Assert.ThrowsExactly<InvalidDataException>(() => cache.Publish("../external", originals, translated, default));
        Assert.ThrowsExactly<InvalidDataException>(() => cache.Publish("nul.txt", originals, translated, default));
        Assert.ThrowsExactly<InvalidDataException>(() => cache.Publish(SettingId, originals, new Dictionary<string, string>(), default));
        var unsafeFiles = new Dictionary<string, string> { ["wiki/../other.md"] = "text" };
        Assert.ThrowsExactly<InvalidDataException>(() => cache.Publish(SettingId, unsafeFiles, unsafeFiles, default));
        Assert.AreEqual(translated[Index], cache.Read(SettingId, originals)![Index]);
        Assert.IsFalse(Directory.Exists(Path.Combine(Root, "spa", "external")));
        Assert.IsEmpty(Directory.GetDirectories(Path.Combine(Root, "spa", "scenario"), ".translation-*"));
    }

    [TestMethod]
    public void RejectLinkedCacheContent()
    {
        var originals = Materials("italiano");
        var translated = Materials("español");
        var cache = new TranslationCache(Root, new("es"));
        cache.Publish(SettingId, originals, translated, default);
        var target = Path.Combine(Scratch, "external.md");
        File.WriteAllText(target, translated[Index]);
        var linked = Path.Combine(Scenario, Index);
        File.Delete(linked);
        if (OperatingSystem.IsWindows())
            Assert.IsTrue(CreateHardLink(linked, target, IntPtr.Zero), $"Win32 error {Marshal.GetLastWin32Error()}");
        else
            File.CreateSymbolicLink(linked, target);

        Assert.IsNull(cache.Read(SettingId, originals));
        cache.Publish(SettingId, originals, translated, default);
        Assert.AreEqual(translated[Index], cache.Read(SettingId, originals)![Index]);
        Assert.AreEqual(translated[Index], File.ReadAllText(target));
    }

    [TestMethod]
    public async Task ConcurrentReadersAndPublishersSeeWholeTreesAsync()
    {
        var originals = Materials("italiano");
        var first = new TranslationCache(Root, new("es"));
        var second = new TranslationCache(Root, new("es"));
        first.Publish(SettingId, Materials("old"), Materials("old translation"), default);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writers = new[] { WriteAsync(first, "uno"), WriteAsync(second, "dos") };
        var readers = new[] { ReadAsync(first), ReadAsync(second) };
        start.SetResult();
        await Task.WhenAll(writers.Concat(readers));
        AssertComplete(first.Read(SettingId, originals)!);
        Assert.IsEmpty(Directory.GetDirectories(Path.Combine(Root, "spa", "scenario"), ".translation-*"));

        async Task WriteAsync(TranslationCache cache, string text)
        {
            await start.Task;
            cache.Publish(SettingId, originals, Materials(text), default);
        }

        async Task ReadAsync(TranslationCache cache)
        {
            await start.Task;
            for (int i = 0; i < 10; i++)
            {
                if (cache.Read(SettingId, originals) is { } result) AssertComplete(result);
                await Task.Yield();
            }
        }

        static void AssertComplete(IReadOnlyDictionary<string, string> result)
        {
            Assert.IsNotNull(result);
            var expected = result[Index] == "# uno\r\n" ? Materials("uno") : Materials("dos");
            CollectionAssert.AreEquivalent(expected.ToArray(), result.ToArray());
        }
    }

    private static Dictionary<string, string> Materials(string text) => new()
    {
        ["ambientazione.json"] = $$"""{"title":"{{text}}"}""",
        [Index] = $"# {text}\r\n",
        ["wiki/privata/indice.md"] = $"## {text}\n"
    };

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
