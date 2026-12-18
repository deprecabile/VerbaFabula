using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VerbaFabula.Core;

[TestClass, TestCategory("Engine"), TestCategory("Translation")]
public sealed class TranslationDocumentChecks : CheckFixture
{
    private const string Page = "scenario/wiki/pubblica/guida.md";

    [TestMethod]
    public void PreservesSentenceContextAroundNamesAndMarkup()
    {
        const string source = "> - L'**Oceano Boreale** a nord dell'Auren e di [Veyra](veyra.md).  \r\n" +
            "Figure note a Veyra per il loro lavoro.\r\n" +
            "Leggi il [diario](note.md#ieri) di `{hero}` e **torna**.\r\n";
        var document = new TranslationDocument(Page, source, new("Oceano Boreale|Auren|Veyra"));
        Assert.HasCount(3, document.Segments);
        Assert.AreEqual("L'⟦1⟧ a nord dell'⟦2⟧ e di ⟦3⟧.", document.Segments[0].Text);
        CollectionAssert.AreEqual(new[] { "**Oceano Boreale**", "Auren", "[Veyra](veyra.md)" },
            document.Segments[0].Protected!.ToArray());
        Assert.AreEqual("Figure note a ⟦1⟧ per il loro lavoro.", document.Segments[1].Text);
        var schema = JsonNode.Parse(document.Schema())!;
        var fields = schema["properties"]!["documents"]!["properties"]!;
        var constraint = new Regex((string)fields["t1"]!["pattern"]!);
        Assert.IsTrue(constraint.IsMatch("El ⟦1⟧ al norte de ⟦2⟧ y de ⟦3⟧."));
        Assert.IsFalse(constraint.IsMatch("El ⟦1⟧ al norte de ⟦3⟧."));
        Assert.IsFalse(constraint.IsMatch("El ⟦1⟧ al norte de ⟦3⟧ y de ⟦2⟧."));
        var translated = document.Render(new("""
            {"documents":{
              "t1":"El ⟦1⟧ al norte de ⟦2⟧ y de ⟦3⟧.",
              "t2":"Figuras conocidas en ⟦1⟧ por su trabajo.",
              "t3":"Lee el ⟦1⟧diario⟦2⟧ de ⟦3⟧ y ⟦4⟧vuelve⟦5⟧."
            }}
            """));
        Assert.AreEqual("> - El **Oceano Boreale** al norte de Auren y de [Veyra](veyra.md).  \r\n" +
            "Figuras conocidas en Veyra por su trabajo.\r\n" +
            "Lee el [diario](note.md#ieri) de `{hero}` y **vuelve**.\r\n", translated);
        CampaignTranslator.ValidateMarkdown(source, translated, ["Oceano Boreale", "Auren", "Veyra"], false);
    }

    [TestMethod]
    [DataRow("⟦1⟧ al norte.")]
    [DataRow("⟦1⟧ al norte de ⟦1⟧.")]
    [DataRow("⟦2⟧ al norte de ⟦1⟧.")]
    [DataRow("⟦1⟧ al norte de ⟦2⟧ ⟦3⟧.")]
    [DataRow("⟦1⟧ al norte de ⟦2⟧ ⟦x⟧.")]
    public void RejectsCorruptedMarkers(string translation)
    {
        var document = new TranslationDocument(Page, "Oria a nord di [Veyra](veyra.md).", new("Oria|Veyra"));
        var reply = new AgentResult(new JsonObject { ["documents"] = new JsonObject { ["t1"] = translation } }.ToJsonString());
        var error = Assert.ThrowsExactly<InvalidDataException>(() => document.Render(reply));
        Assert.AreEqual("marker", AppMessage.FromException(error).Arguments["stage"]);
    }

    [TestMethod]
    public void KeepsBoundariesWithNonLatinScriptsAndLiteralBrackets()
    {
        const string source = "Il mare di Oria | A ⟦1⟧\n~~~\nOria\n~~~\n";
        var document = new TranslationDocument(Page, source, new("Oria"));
        var translated = document.Render(new("""
            {"documents":{"t1":"⟦1⟧の海","t2":"場所⟦1⟧1⟦2⟧"}}
            """));
        Assert.AreEqual("Oriaの海 | 場所⟦1⟧\n~~~\nOria\n~~~\n", translated);
    }

    [TestMethod]
    public void KeepsIndentedReferencesAndAllowsCodeToMoveToTheStart()
    {
        const string source = "  [id]: pagina.md\nUsa `x`";
        var document = new TranslationDocument(Page, source, null);
        Assert.HasCount(1, document.Segments);
        var translated = document.Render(new("""{"documents":{"t1":"⟦1⟧を使う"}}"""));
        Assert.AreEqual("  [id]: pagina.md\n`x`を使う", translated);
        CampaignTranslator.ValidateMarkdown(source, translated, [], false);
    }

    [TestMethod]
    [DataRow("**porta** aperta", "** door ** open")]
    [DataRow("L’**isola**.", "The ** island **.")]
    [DataRow("Vai **ora**.", "Go **now **.")]
    [DataRow("[porta](d.md) aperta", "[](d.md) open")]
    [DataRow("[porta](d.md) aperta", "[ door](d.md) open")]
    public void RejectsBrokenInlineLayout(string source, string translated)
    {
        Assert.ThrowsExactly<InvalidDataException>(() =>
            CampaignTranslator.ValidateMarkdown(source, translated, [], false));
    }

    [TestMethod]
    public void RejectsLostProseAroundMarkers()
    {
        var document = new TranslationDocument(Page, "Oria è caduta.", new("Oria"));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            document.Render(new("""{"documents":{"t1":"⟦1⟧."}}""")));
    }

    [TestMethod]
    public void LimitsSchemaComplexityWithoutSkippingValidation()
    {
        var line = string.Join(" e ", Enumerable.Repeat("Oria", 5));
        var source = string.Join("\n", Enumerable.Repeat(line, 6).Append(line + " e " + line));
        var document = new TranslationDocument(Page, source, new("Oria"));
        var schema = JsonNode.Parse(document.Schema())!;
        var fields = schema["properties"]!["documents"]!["properties"]!.AsObject();
        Assert.HasCount(7, fields);
        Assert.HasCount(4, fields.Where(field => field.Value!["pattern"] != null));
        Assert.IsNull(fields["t7"]!["pattern"]);
        var reply = new JsonObject();
        foreach (var segment in document.Segments) reply[segment.Id] = segment.Text;
        foreach (var field in fields.Where(field => field.Value!["pattern"] == null))
        {
            var value = (string)reply[field.Key]!;
            reply[field.Key] = value.Replace("⟦1⟧", "", StringComparison.Ordinal);
            var result = new AgentResult(new JsonObject { ["documents"] = reply.DeepClone() }.ToJsonString());
            Assert.ThrowsExactly<InvalidDataException>(() => document.Render(result));
            reply[field.Key] = value;
        }
    }

    [TestMethod]
    public void KeepsTechnicalListsAndSplitsOnlyDenseInstructions()
    {
        const string first = "Verifica `a`, `b`, `c` e `d`.";
        const string second = "Leggi `e`, `f`, `g` e `h`.";
        const string source = first + " " + second + "\r\nUna frase. Altra frase.";
        var document = new TranslationDocument("sys_prompts/game-master.md", source, null);
        Assert.HasCount(3, document.Segments);
        Assert.AreEqual("Verifica ⟦1⟧ e ⟦2⟧.", document.Segments[0].Text);
        Assert.AreEqual("`a`, `b`, `c`", document.Segments[0].Protected![0]);
        Assert.AreEqual("Leggi ⟦1⟧ e ⟦2⟧.", document.Segments[1].Text);
        Assert.AreEqual("Una frase. Altra frase.", document.Segments[2].Text);
        Assert.HasCount(2, new TranslationDocument(Page, source, null).Segments);

        var translated = document.Render(new("""
            {"documents":{"t1":"检查⟦1⟧和⟦2⟧。","t2":"读取⟦1⟧和⟦2⟧。","t3":"一句话。另一句话。"}}
            """));
        Assert.AreEqual("检查`a`, `b`, `c`和`d`。 读取`e`, `f`, `g`和`h`。\r\n一句话。另一句话。", translated);
        CampaignTranslator.ValidateMarkdown(source, translated, [], false);
    }

    [TestMethod]
    public void ConstrainsEightSeparateFieldsInOneInstruction()
    {
        var fields = Enumerable.Range(1, 8).Select(i => $"`field{i}`");
        var source = "Leggi " + string.Join(" e ", fields) + ".";
        var document = new TranslationDocument("sys_prompts/game-master.md", source, null);
        var segment = document.Segments.Single();
        Assert.HasCount(8, segment.Protected!);
        var schema = JsonNode.Parse(document.Schema())!;
        var pattern = (string)schema["properties"]!["documents"]!["properties"]![segment.Id]!["pattern"]!;
        Assert.IsTrue(Regex.IsMatch(segment.Text, pattern));
        Assert.IsFalse(Regex.IsMatch(segment.Text.Replace("⟦8⟧", "", StringComparison.Ordinal), pattern));
    }

    [TestMethod]
    public void ConstrainsEveryProtectedSegmentInShippedInstructions()
    {
        var root = Path.Combine(Repo, "prompts");
        foreach (var language in new[] { "ita", "eng" })
        foreach (var name in NarrativeInstructions.Files)
        {
            var source = File.ReadAllText(Path.Combine(root, language, name));
            var document = new TranslationDocument("sys_prompts/" + name, source, null);
            var schema = JsonNode.Parse(document.Schema())!;
            var fields = schema["properties"]!["documents"]!["properties"]!;
            foreach (var segment in document.Segments.Where(segment => segment.Protected != null))
            {
                var pattern = (string?)fields[segment.Id]!["pattern"];
                Assert.IsNotNull(pattern, $"{name}/{segment.Id}");
                Assert.IsTrue(Regex.IsMatch(segment.Text, pattern), $"{name}/{segment.Id}");
            }
        }
    }

    [TestMethod]
    public void AllowsDroppingArticlesAroundProtectedNames()
    {
        var document = new TranslationDocument(Page, "L’Oria — la Veyra", new("Oria|Veyra"));
        Assert.AreEqual("Oria — Veyra", document.Render(new("""{"documents":{"t1":"⟦1⟧ ⟦2⟧ ⟦3⟧"}}""")));
    }

    [TestMethod]
    public void KeepsTheEntireNavigationLabelClickable()
    {
        const string source = "[Tutti i popoli di Oria](indice.md)\nVedi [Oria](oria.md)";
        var document = new TranslationDocument(Page, source, new("Oria"));
        var result = document.Render(new("""
            {"documents":{"t1":"Todos los pueblos de ⟦1⟧⟦2⟧","t2":"Ver ⟦1⟧"}}
            """));
        Assert.AreEqual("[Todos los pueblos de Oria](indice.md)\nVer [Oria](oria.md)", result);
        CampaignTranslator.ValidateMarkdown(source, result, ["Oria"], false);
        Assert.AreEqual("[Oriaの全民族](indice.md)", TranslationDocument.PreserveFullLineLink(
            "[Tutti i popoli di Oria](indice.md)", "[Oria](indice.md)の全民族"));
        Assert.AreEqual("[Page](p.md) (PDF)", TranslationDocument.PreserveFullLineLink(
            "[Pagina](p.md) (PDF)", "[Page](p.md) (PDF)"));
        const string twoLinks = "[Uno](1.md) e [due](2.md)";
        const string translated = "Ver [uno](1.md) y [dos](2.md)";
        Assert.AreEqual(translated, TranslationDocument.PreserveFullLineLink(twoLinks, translated));
    }
}
