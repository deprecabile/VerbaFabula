var scratch = Directory.CreateTempSubdirectory("verbafabula-benchmark-");
try
{
    SyncBenchmark.Run(scratch.FullName, RepositoryPaths.Current.Settings);
}
finally
{
    scratch.Delete(recursive: true);
}
