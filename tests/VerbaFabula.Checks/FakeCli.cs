internal static class FakeCli
{
    internal static string Executable
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, "FakeCli", "VerbaFabula.FakeCli.exe");
            if (!File.Exists(path)) throw new FileNotFoundException($"CLI simulata mancante: {path}", path);
            return path;
        }
    }
}
