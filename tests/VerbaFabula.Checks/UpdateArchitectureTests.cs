using System.Xml.Linq;
using VerbaFabula.Updates;

[TestClass]
public sealed class UpdateArchitectureTests : CheckFixture
{
    [TestMethod, TestCategory("Architecture")]
    public void UpdatesRemainIndependentOfGameAndPresentation()
    {
        var library = typeof(UpdateChecker).Assembly;
        var name = library.GetName().Name!;
        var project = XDocument.Load(Path.Combine(Repo, "src", name, name + ".csproj"));
        Assert.AreEqual("net11.0", project.Descendants("TargetFramework").Single().Value);
        Assert.IsFalse(project.Descendants("ProjectReference").Any());
        Assert.IsFalse(project.Descendants("UseWPF").Any());
        foreach (var assembly in library.GetReferencedAssemblies())
        {
            Assert.IsFalse(assembly.Name!.StartsWith("VerbaFabula", StringComparison.Ordinal)
                || assembly.Name is "PresentationFramework" or "PresentationCore" or "WindowsBase", assembly.Name);
        }

        var consumers = XDocument.Load(Path.Combine(Repo, "VerbaFabula.slnx")).Descendants("Project")
            .Select(item => Path.Combine(Repo, item.Attribute("Path")!.Value))
            .Where(file => XDocument.Load(file).Descendants("ProjectReference").Any(reference =>
                string.Equals(Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")),
                    name, StringComparison.OrdinalIgnoreCase)))
            .Select(file => Path.GetFileNameWithoutExtension(file)).ToArray();
        CollectionAssert.AreEquivalent(new[] { "VerbaFabula.Desktop", "VerbaFabula.Checks" }, consumers);
    }
}
