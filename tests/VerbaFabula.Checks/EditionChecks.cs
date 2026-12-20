using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using VerbaFabula.Core;

[TestClass, TestCategory("Localization")]
public sealed class EditionChecks : CheckFixture
{
    [TestMethod]
    public void DistributedEditionsPreserveScenarioAndInstructionContracts()
    {
        var languages = JsonSerializer.Deserialize<string[]>(
            File.ReadAllText(Path.Combine(Repo, "localization", "languages.json")))!;
        var project = XDocument.Load(Path.Combine(Repo, "src", "VerbaFabula.Desktop", "VerbaFabula.Desktop.csproj"));
        var prompts = Path.Combine(Repo, "prompts");
        Assert.IsFalse(File.Exists(Path.Combine(prompts, NarrativeInstructions.CreatorFile)));
        new NarrativeInstructions(prompts).ValidateInstallation(languages);
        foreach (var language in languages)
        {
            var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(Path.Combine(Repo, "localization", language + ".json")))!;
            var creator = File.ReadAllLines(Path.Combine(prompts, language, NarrativeInstructions.CreatorFile));
            Assert.AreEqual("# " + labels["pg.role"], creator[0], language);
            foreach (var file in NarrativeInstructions.Files)
            {
                // Editorial translations may reorder technical references to fit the target grammar.
                string[] References(string code) => CampaignTranslator.Literals
                    .Matches(File.ReadAllText(Path.Combine(prompts, code, file)).ReplaceLineEndings("\n"))
                    .Select(match => match.Value).ToArray();
                CollectionAssert.AreEquivalent(References("ita"), References(language), $"{language}/{file}");
            }
        }

        var official = project.Descendants("OfficialSetting").Select(item => (string)item.Attribute("Include")!).ToArray();
        Assert.IsNotEmpty(official);
        Assert.AreEqual(official.Length, official.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var id in official)
        {
            var root = Path.Combine(Settings, id);
            var (original, manifest, character, pages) = SettingPackage.Snapshot(Path.Combine(root, "ita"), null);
            var names = (original.ProperNames ?? []).Append(original.DefaultCharacter!).ToArray();
            foreach (var language in languages)
            {
                var (pack, localized, preset, wiki) = SettingPackage.Snapshot(Path.Combine(root, language), null);
                Assert.AreEqual(language, pack.Language);
                if (id == "high_fantasy")
                    foreach (var name in new[] { "Oria", "Veyra", "Mare di Sal" })
                        Assert.Contains(name, pack.Description, language);
                Assert.IsTrue(JsonNode.DeepEquals(Structure(manifest), Structure(localized)), language);
                CollectionAssert.AreEquivalent(pages.Keys.ToArray(), wiki.Keys.ToArray(), language);
                if (language == "ita") continue;
                CheckFile("personaggio.md", character, preset);
                foreach (var (file, source) in pages) CheckFile(file, source, wiki[file]);

                void CheckFile(string file, string source, string translated)
                {
                    try { CampaignTranslator.ValidateMarkdown(source, translated, names, samePrimary: false); }
                    catch (InvalidDataException ex) { Assert.Fail($"{language}/{file} {ex.Message}"); }
                }
            }
        }

        static JsonObject Structure(string json)
        {
            var fields = JsonNode.Parse(json)!.AsObject();
            foreach (var key in new[] { "title", "description", "language" }) fields.Remove(key);
            return fields;
        }
    }
}
