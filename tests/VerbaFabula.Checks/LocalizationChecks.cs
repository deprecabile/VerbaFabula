using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using VerbaFabula.Application;
using VerbaFabula.Core;

[TestClass]
public sealed class LocalizationChecks : CheckFixture
{
    [TestMethod, TestCategory("Localization")]
    public void Catalogs()
    {
        var root = Path.Combine(Repo, "localization");
        var languages = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(root, "languages.json")))!;
        CollectionAssert.AreEquivalent(new[] { "eng", "ita", "spa", "fra", "deu", "tur", "zho-hans", "jpn" }, languages);
        var packaged = XDocument.Load(Path.Combine(Repo, "Directory.Build.props")).Descendants("NarrativeLanguage")
            .SelectMany(item => ((string)item.Attribute("Include")!).Split(';')).ToArray();
        CollectionAssert.AreEquivalent(languages, packaged);
        Assert.AreEqual(languages.Length, languages.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var names = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
            File.ReadAllText(Path.Combine(root, "names.json")))!;
        Assert.AreEqual("Vietnamese", names["vie"]["eng"]);
        foreach (var (tag, labels) in names)
        {
            if (tag == "und") Assert.IsFalse(new CampaignLanguage(tag).IsValid, "La lingua personalizzata richiede il nome.");
            else Assert.IsTrue(new CampaignLanguage(tag).IsValid, tag);
            Assert.AreEqual(tag, LanguageCode.Normalize(tag), tag);
            Assert.IsTrue(languages.Append("native").All(code => !string.IsNullOrWhiteSpace(labels.GetValueOrDefault(code))), tag);
        }
        var reference = Read("eng");
        foreach (var tag in languages)
        {
            var catalog = Read(tag);
            Assert.IsFalse(catalog.Values.Any(value => value.Contains(nameof(AgentRole.PgCreator),
                StringComparison.OrdinalIgnoreCase)), $"Identificatore tecnico visibile in {tag}");
            if (tag == "ita") Assert.AreEqual("Biografo", catalog["pg.role"]);
            CollectionAssert.AreEquivalent(reference.Keys.ToArray(), catalog.Keys.ToArray(), tag);
            Assert.IsFalse(catalog.Keys.Any(key => Regex.IsMatch(key, @"^setting\..+\.(title|description)$")), tag);
            foreach (var (key, text) in catalog)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(text), $"{tag}/{key}");
                CollectionAssert.AreEquivalent(Parameters(reference[key]), Parameters(text), $"{tag}/{key}");
                Assert.AreEqual(reference[key].Count(c => c == '_'), text.Count(c => c == '_'), $"{tag}/{key}");
                Assert.AreEqual(reference[key].EndsWith(' '), text.EndsWith(' '), $"{tag}/{key}");
                Assert.AreEqual(reference[key].Count(c => c == '\n'), text.Count(c => c == '\n'), $"{tag}/{key}");
            }
        }

        foreach (var project in new[] { "Core", "Agents", "Application", "Desktop", "Web", "Updates" })
        {
            var path = Path.Combine(Repo, "src", "VerbaFabula." + project);
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(path, f).Split(Path.DirectorySeparatorChar).Any(d => d is "obj" or "bin")
                    && Path.GetExtension(f) is ".cs" or ".xaml" or ".html"))
            {
                var source = File.ReadAllText(file);
                if (project is "Core" or "Agents" or "Application" or "Updates")
                    Assert.IsFalse(Regex.IsMatch(source, @"\b(CurrentUICulture|ResourceManager|WebLocalization|Loc\.T)\b"), file);

                foreach (Match match in Regex.Matches(source,
                    """(?:Loc\.T\("|\{local:Tr |AppMessage\.(?:Invalid|Refused)\("|new AppMessage\("|\{\{)([\w-]+(?:\.[\w-]+)+)(?=["}, ])"""))
                    Assert.IsTrue(match.Groups[1].Value == "common.multiple" || reference.ContainsKey(match.Groups[1].Value), $"{file} {match.Value}");
            }
        }

        static string[] Parameters(string text) => Regex.Matches(text, @"\{[\w-]+(?::[^}]+)?\}")
            .Select(m => m.Value).ToArray();

        Dictionary<string, string> Read(string tag)
        {
            var json = File.ReadAllText(Path.Combine(root, tag + ".json"));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json,
                new JsonSerializerOptions { AllowDuplicateProperties = false })!;
        }
    }

    [TestMethod, TestCategory("Localization")]
    public void StructuredMessages()
    {
        foreach (var (type, name) in new (Type, string)[]
        {
            (typeof(CommandResult), "Message"), (typeof(GameSessionState), "Status"),
            (typeof(GameSessionState), "AgentNotice"), (typeof(GameSessionState), "PreparationNotice"),
            (typeof(CampaignView), "Notice"), (typeof(NotesState), "Status")
        })
            Assert.AreEqual(typeof(AppMessage), type.GetProperty(name)!.PropertyType);

        var message = new AppMessage("scene.year", ("year", 6541));
        var error = AppMessage.FromException(new Exception("PRIVATE_SENTINEL"));
        var result = AppMessage.Join(null, message, AppMessage.Join(error, message))!;
        Assert.AreEqual(3, result.Details.Length);
        Assert.AreEqual("failure.unexpected", error.Code);
        Assert.IsFalse(JsonSerializer.Serialize(result).Contains("PRIVATE_SENTINEL"));
        Assert.AreEqual(message, new AppMessage("scene.year", ("year", 6541)));
    }
}
