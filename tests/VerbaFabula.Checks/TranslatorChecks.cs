using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

[TestClass, TestCategory("Engine"), TestCategory("Translation")]
public sealed class TranslatorChecks : CheckFixture
{
    private const string Page = "scenario/wiki/pubblica/guida.md";
    private const string Markdown = "# Inventario di Oria\r\n\r\n" +
        "- [Inventario](mondo.md#borsa)  \r\n" +
        "- Usa **Inventario** e `path/{segreto}` con {turn}.\r\n\r\n" +
        "```text\r\nInventario\r\n```\r\n";

    [TestMethod]
    public void RepeatedNamesAndRegionalVariants()
    {
        const string page = "# Veyra\n\nLa città di Veyra si trova sul fiume.";
        Assert.ThrowsExactly<InvalidDataException>(() =>
            CampaignTranslator.ValidateMarkdown(page, "# Veyra\n\nThe town is by the river.", ["Veyra"], false));
        CampaignTranslator.ValidateMarkdown(page, page, ["Veyra"], true);
        CampaignTranslator.ValidateMarkdown("Regno di Re", "Kingdom of Re", ["Re"], false);
        CampaignTranslator.ValidateMarkdown("Regno di Re", "王国のRe", ["Re"], false);
        const string names = "- [Principato delle Scale](principato.md)\n- [Isole di Rame](isole.md)";
        CampaignTranslator.ValidateMarkdown(names, names, ["Principato delle Scale", "Isole di Rame"], false);
        Assert.ThrowsExactly<InvalidDataException>(() =>
            CampaignTranslator.ValidateMarkdown(page, page, ["Veyra"], false));
    }

    [TestMethod]
    [DataRow("mondo.md#borsa", "mondo.md#altra")]
    [DataRow("path/{segreto}", "another/{segreto}")]
    [DataRow("\nInventario\r\n", "\nInventory\r\n")]
    [DataRow("{turn}", "{day}")]
    public void RejectsAlteredMarkdownLiterals(string original, string replacement)
    {
        var translated = Markdown.Replace(original, replacement, StringComparison.Ordinal);
        Assert.ThrowsExactly<InvalidDataException>(() =>
            CampaignTranslator.ValidateMarkdown(Markdown, translated, ["Oria"], false));
    }

    [TestMethod]
    public async Task TranslatesFilesInOneWorkspaceAsync()
    {
        var (store, setting) = CreateSetting();
        var source = Path.Combine(setting.Path, "ita");
        var privatePage = Path.Combine(source, "wiki", "privata", "segreti", "maree.md");
        Directory.CreateDirectory(Path.GetDirectoryName(privatePage)!);
        File.WriteAllText(privatePage, "ChiaroscuroPrivato");
        const string namesOnly = "scenario/wiki/pubblica/nomi.md";
        File.WriteAllText(Path.Combine(source, "wiki", "pubblica", "nomi.md"), "# Oria");
        var largePage = Path.Combine(source, "wiki", "pubblica", "grande.md");
        File.WriteAllText(largePage, "# Guida estesa\n\n" + string.Concat(Enumerable.Repeat(
            "- [Testo](mondo.md) con 💡 e `segnaposto`.\n\n", 650)));
        var runner = new TranslationWorkspaceRunner();
        var target = new CampaignLanguage("und", "Lingua di prova");
        var updates = new List<AppMessage>();
        var engine = new GameEngine(store, runner);
        engine.Progress += (message, _) => updates.Add(message);

        var (campaign, lease) = await engine.BeginCampaignAsync(setting, null, target, default);
        using (lease)
        {
            var call = TranslationWorkspaceRunner.AssertTargets(runner.Calls);
            Assert.AreEqual("eng", (string?)call.Context["systemLanguage"]);
            Assert.AreNotEqual(call.Input["sys_prompts/terms.json"], runner.Calls[^1].Input["sys_prompts/terms.json"]);
            var translationUpdates = updates.Where(message => message.Code == "engine.translating").ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(1, runner.Calls.Count).ToArray(),
                translationUpdates.Select(message => (int)message.Arguments["current"]).ToArray());
            Assert.IsTrue(translationUpdates.All(message => message.Arguments.Count == 2 &&
                (int)message.Arguments["total"] == runner.Calls.Count));
            Assert.AreEqual("Lingua di prova", (string?)call.Context["targetName"]);
            Assert.AreEqual("und", (string?)call.Context["targetLanguage"]!["code"]);
            Assert.DoesNotContain("ChiaroscuroPrivato", call.Context.ToJsonString());
            Assert.AreEqual(File.ReadAllText(Path.Combine(source, "ambientazione.json")),
                call.Input["scenario/ambientazione.json"]);
            Assert.AreEqual(File.ReadAllText(Path.Combine(source, "personaggio.md")),
                call.Input["scenario/personaggio.md"]);
            Assert.AreEqual(Markdown, call.Input[Page]);
            var pageCall = runner.Calls.Single(invocation => invocation.File == Page);
            var fragments = pageCall.Documents.Select(document => (string)document["text"]!).ToArray();
            CollectionAssert.Contains(fragments, "Inventario di ⟦1⟧");
            Assert.IsFalse(fragments.Any(text => text.Contains("Oria", StringComparison.Ordinal) ||
                text.Contains("mondo.md", StringComparison.Ordinal) || text.Contains("path/", StringComparison.Ordinal) ||
                text.Contains("{turn}", StringComparison.Ordinal)));
            var manifestCall = runner.Calls.Single(invocation => invocation.File == "scenario/ambientazione.json");
            CollectionAssert.AreEquivalent(new[] { "Guida", "Mondo sintetico di collaudo" },
                manifestCall.Documents.Select(document => (string)document["text"]!).ToArray());
            Assert.IsEmpty(runner.Calls.Single(invocation => invocation.File == namesOnly).Documents);
            Assert.AreEqual("# Oria", File.ReadAllText(Path.Combine(campaign.Setting.Path, "wiki", "pubblica", "nomi.md")));
            Assert.AreEqual("ChiaroscuroPrivato", call.Input["scenario/wiki/privata/segreti/maree.md"]);
            Assert.AreEqual(File.ReadAllText(largePage), call.Input["scenario/wiki/pubblica/grande.md"]);
            CollectionAssert.AreEquivalent(NarrativeInstructions.Files.Append("terms.json").ToArray(),
                call.Input.Keys.Where(path => path.StartsWith("sys_prompts/", StringComparison.Ordinal))
                    .Select(Path.GetFileName).ToArray());
            Assert.AreEqual(Markdown.Replace("# Inventario", "# Vi Inventario", StringComparison.Ordinal),
                File.ReadAllText(Path.Combine(campaign.Setting.Path, "wiki", "pubblica", "guida.md")));
            Assert.AreEqual("Vi ChiaroscuroPrivato", File.ReadAllText(Path.Combine(
                campaign.Setting.Path, "wiki", "privata", "segreti", "maree.md")));
            Assert.AreEqual("port", campaign.Setting.StartLocation);
            Assert.AreEqual("Oria", campaign.Setting.DefaultCharacter);
            Assert.AreEqual("gregorian", campaign.Setting.Calendar);
            Assert.AreEqual(6541, campaign.Setting.StartYear);
            Assert.AreEqual("und", campaign.Setting.Language);
            Assert.AreEqual("Adventure", campaign.Terms["adventure"]);
            Assert.AreEqual("Guida", setting.Title);
            Assert.AreEqual(Markdown, File.ReadAllText(Path.Combine(source, "wiki", "pubblica", "guida.md")));
            Assert.IsFalse(Directory.Exists(call.Root));
        }
    }

    [TestMethod]
    [DataRow("invalidJson")]
    [DataRow("missingDocuments")]
    [DataRow("missingField")]
    [DataRow("unknownField")]
    [DataRow("duplicateField")]
    [DataRow("number")]
    [DataRow("extraReply")]
    [DataRow("session")]
    [DataRow("injectedLink")]
    [DataRow("injectedCode")]
    [DataRow("termsPlaceholder")]
    [DataRow("targetWrite")]
    [DataRow("missingFile")]
    [DataRow("extraFile")]
    [DataRow("nonTargetFile")]
    [DataRow("inventoryWrite")]
    [DataRow("untouchedFile")]
    public async Task RejectsInvalidWorkspaceAsync(string error)
    {
        var (store, setting) = CreateSetting();
        string? failureTarget = error switch
        {
            "injectedLink" or "injectedCode" or "targetWrite" or "missingFile" or "nonTargetFile" or "untouchedFile" => Page,
            "termsPlaceholder" => "sys_prompts/terms.json",
            _ => null
        };
        TranslationWorkspaceRunner.Call? failed = null;
        var runner = new TranslationWorkspaceRunner
        {
            FinishAsync = (call, reply, _) =>
            {
                if (failureTarget != null && call.File != failureTarget)
                    return Task.FromResult(reply);
                failed = call;
                return Task.FromResult(Invalidate(call, reply, error));
            }
        };
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GameEngine(store, runner).BeginCampaignAsync(setting, null, new CampaignLanguage("vie"), default));

        Assert.AreEqual("engine.translationInvalid", AppMessage.FromException(failure).Code, error);
        Assert.IsNotNull(failed);
        Assert.AreSame(failed, runner.Calls[^1], "Translation must stop at the failed invocation.");
        if (failureTarget is null) Assert.HasCount(1, runner.Calls);
        Assert.IsFalse(Directory.Exists(failed.Root));
        Assert.IsEmpty(store.ListCampaigns());
        var cache = Path.Combine(Scratch, "multilang");
        Assert.IsFalse(Directory.Exists(cache) && Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories).Any());
        var saves = Path.Combine(Scratch, "campaigns", setting.Id);
        Assert.IsFalse(Directory.Exists(saves) && Directory.EnumerateDirectories(saves).Any());
    }

    private static AgentResult Invalidate(TranslationWorkspaceRunner.Call call, AgentResult reply, string error)
    {
        var json = JsonNode.Parse(reply.Output)!.AsObject();
        var documents = json["documents"]!.AsObject();
        var first = documents.First().Key;
        switch (error)
        {
            case "invalidJson": return new("{");
            case "missingDocuments": return new("{}");
            case "missingField": documents.Remove(first); break;
            case "unknownField":
                documents.Remove(first);
                documents["foreign"] = "Altra risposta";
                break;
            case "duplicateField":
                return new(reply.Output.Replace($"\"{first}\":", $"\"{first}\":\"Duplicato\",\"{first}\":", StringComparison.Ordinal));
            case "number": documents[first] = 123; break;
            case "extraReply": json["other"] = true; break;
            case "session": return new(reply.Output, new AgentSession("unexpected"));
            case "injectedLink": documents[first] = "[Altro](mondo.md#altra)"; break;
            case "injectedCode": documents[first] = "Altro con `another/{segreto}`"; break;
            case "termsPlaceholder":
                var date = call.Documents.Single(document => (string?)document["kind"] == "date");
                documents[(string)date["id"]!] = "{0} {0} {2}";
                break;
            case "targetWrite": File.WriteAllText(call.PathFor(Page), call.Input[Page] + "\nModifica vietata."); break;
            case "missingFile": File.Delete(call.PathFor(Page)); break;
            case "extraFile": File.WriteAllText(call.PathFor("scenario/wiki/pubblica/extra.md"), "Nuovo file"); break;
            case "nonTargetFile":
                const string other = "scenario/personaggio.md";
                File.WriteAllText(call.PathFor(other), call.Input[other] + "\nModifica fuori bersaglio.");
                break;
            case "inventoryWrite":
                File.AppendAllText(Path.Combine(call.Root, "fonti", "elenco-file.md"), "\nModifica vietata.");
                break;
            case "untouchedFile":
                foreach (var document in call.Documents) documents[(string)document["id"]!] = (string)document["text"]!;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(error));
        }
        return new AgentResult(json.ToJsonString());
    }

    private (CampaignStore Store, SettingInfo Setting) CreateSetting()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var source = TestSetting.Create(Path.Combine(catalog, "sample"), "Guida", "port", "Oria", "Navi.", "gregorian", 6541);
        var path = Path.Combine(source, "ambientazione.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        manifest.Add("properNames", new JsonArray("Oria"));
        File.WriteAllText(path, manifest.ToJsonString());
        File.WriteAllText(Path.Combine(source, "wiki", "pubblica", "guida.md"), Markdown);
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        return (store, store.ListSettings().Single());
    }
}

internal sealed class TranslationWorkspaceRunner : IAgentRunner
{
    internal sealed record Call(string Root, string File, JsonObject Context, IReadOnlyDictionary<string, string> Input)
    {
        internal IEnumerable<JsonNode> Documents => Context["documents"]!.AsArray().OfType<JsonNode>();
        internal string PathFor(string relativePath) => Path.Combine(Root, "materiali", relativePath);
    }

    internal List<Call> Calls { get; } = [];
    internal IAgentRunner? Game { get; init; }
    internal IReadOnlyDictionary<string, string> Terms { get; init; } = new Dictionary<string, string>
    {
        ["adventure"] = "Adventure",
        ["adventureSummary"] = "Vi Discoveries and commitments."
    };
    internal Func<Call, AgentResult, CancellationToken, Task<AgentResult>>? FinishAsync { get; init; }

    internal static Call AssertTargets(IReadOnlyList<Call> calls, bool scenario = true, bool prompts = true)
    {
        Assert.IsTrue(calls.Count > 0, "Expected at least one translation invocation.");
        var first = calls[0];
        var expected = first.Input.Keys.Where(file => scenario && file.StartsWith("scenario/", StringComparison.Ordinal) ||
            prompts && file.StartsWith("sys_prompts/", StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEquivalent(expected, calls.Select(call => call.File).ToArray());
        foreach (var call in calls)
        {
            Assert.AreEqual(first.Root, call.Root);
            CollectionAssert.AreEquivalent(first.Input.Keys.ToArray(), call.Input.Keys.ToArray());
        }
        return first;
    }

    public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (request.Role != AgentRole.Translator)
        {
            Assert.IsNotNull(Game);
            return await Game.RunAsync(request, ct);
        }

        Assert.IsNull(request.Conversation);
        Assert.IsNotNull(request.OutputSchema);
        var schema = JsonNode.Parse(request.OutputSchema)!;
        var properties = schema["properties"]!.AsObject();
        CollectionAssert.AreEquivalent(new[] { "documents" }, properties.Select(property => property.Key).ToArray());
        Assert.AreEqual(false, (bool?)schema["additionalProperties"]);
        CollectionAssert.AreEquivalent(new[] { "documents" },
            schema["required"]!.AsArray().Select(property => (string)property!).ToArray());
        Assert.IsNotNull(request.WorkspacePath);
        var target = request.TranslationFile;
        const string prefix = "materiali/";
        Assert.IsNotNull(target);
        Assert.IsFalse(Path.IsPathRooted(target));
        Assert.IsTrue(target.StartsWith(prefix, StringComparison.Ordinal));
        var file = target[prefix.Length..];
        Assert.IsFalse(Calls.Any(call => call.Root == request.WorkspacePath && call.File == file));
        var root = Path.Combine(request.WorkspacePath, prefix[..^1]);
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllText,
                StringComparer.Ordinal);
        var inventory = File.ReadAllLines(Path.Combine(request.WorkspacePath, "fonti", "elenco-file.md"));
        CollectionAssert.AreEqual(files.Keys.Order(StringComparer.Ordinal).Select(key => "materiali/" + key).ToArray(), inventory);
        Assert.IsTrue(files.ContainsKey("scenario/ambientazione.json"));
        Assert.IsTrue(files.ContainsKey("sys_prompts/terms.json"));
        Assert.IsTrue(files.ContainsKey(file), target);
        var context = JsonNode.Parse(request.Context)!.AsObject();
        var call = new Call(request.WorkspacePath, file, context, files);
        Assert.AreEqual(target, (string?)context["file"]);
        var task = (string)context["task"]!;
        Assert.Contains("esclusivamente il file", task);
        Assert.Contains("materiali/", task);
        Assert.Contains("sola lettura", task);
        Assert.DoesNotContain(request.WorkspacePath, request.Context);
        var fields = properties["documents"]!;
        Assert.AreEqual(false, (bool?)fields["additionalProperties"]);
        var ids = call.Documents.Select(document => (string)document["id"]!).ToArray();
        CollectionAssert.AreEquivalent(ids, fields["required"]!.AsArray().Select(property => (string)property!).ToArray());
        CollectionAssert.AreEquivalent(ids, fields["properties"]!.AsObject().Select(property => property.Key).ToArray());
        Assert.IsTrue(fields["properties"]!.AsObject().All(property => (string?)property.Value!["type"] == "string"));
        Calls.Add(call);
        var reply = Translate(call);
        return FinishAsync is { } finish ? await finish(call, reply, ct) : reply;
    }

    private AgentResult Translate(Call call)
    {
        var documents = call.Documents.ToArray();
        var translated = new JsonObject();
        var terms = call.File == "sys_prompts/terms.json"
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(call.Input[call.File])
            : null;
        for (int i = documents.Length - 1; i >= 0; i--)
        {
            var document = documents[i];
            var text = (string)document["text"]!;
            var value = call.File switch
            {
                "sys_prompts/terms.json" => Terms.FirstOrDefault(pair => terms![pair.Key] == text).Value ?? text,
                "scenario/ambientazione.json" => "Vi " + text,
                _ => i == 0 ? "Vi " + text : text
            };
            translated[(string)document["id"]!] = value;
        }
        return new AgentResult(new JsonObject { ["documents"] = translated }.ToJsonString());
    }
}
