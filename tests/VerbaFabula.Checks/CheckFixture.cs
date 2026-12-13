[assembly: DoNotParallelize]

[TestClass]
public abstract class CheckFixture
{
    private DirectoryInfo? scratch;

    protected static string Repo => RepositoryPaths.Current.Root;
    protected static string Settings => RepositoryPaths.Current.Settings;
    protected string Scratch => scratch!.FullName;

    [TestInitialize]
    public void CreateScratch()
    {
        scratch = Directory.CreateTempSubdirectory("verbafabula-checks-");
    }

    [TestCleanup]
    public void DeleteScratch()
    {
        scratch?.Delete(recursive: true);
    }
}
