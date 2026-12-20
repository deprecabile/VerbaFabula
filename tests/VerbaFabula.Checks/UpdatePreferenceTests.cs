using VerbaFabula.Updates;

[TestClass]
[TestCategory("Updates")]
public sealed class UpdatePreferenceTests : CheckFixture
{
    [TestMethod]
    public void DefaultsAndRoundTrip()
    {
        Assert.IsTrue(UpdatePreferences.Load(Scratch).Automatic);
        var preferences = new UpdatePreferences(false, "1.2.3");
        Assert.IsTrue(preferences.TrySave(Scratch));
        Assert.AreEqual(preferences, UpdatePreferences.Load(Scratch));
        Assert.IsTrue(new UpdatePreferences().TrySave(Scratch));
        Assert.AreEqual(new UpdatePreferences(), UpdatePreferences.Load(Scratch));
    }

    [TestMethod]
    public void InvalidPreferencesDisableAutomaticChecks()
    {
        foreach (var contents in new[] { "not json", "", "{}", "null", "{\"automatic\":null}" })
        {
            File.WriteAllText(Path.Combine(Scratch, "aggiornamenti.json"), contents);
            Assert.IsFalse(UpdatePreferences.Load(Scratch).Automatic);
        }
    }

    [TestMethod]
    public void FailedSaveCleansUpTemporaryFile()
    {
        Directory.CreateDirectory(Path.Combine(Scratch, "aggiornamenti.json"));
        Assert.IsFalse(new UpdatePreferences().TrySave(Scratch));
        Assert.AreEqual(0, Directory.GetFiles(Scratch, ".aggiornamenti-*.tmp").Length);
    }
}
