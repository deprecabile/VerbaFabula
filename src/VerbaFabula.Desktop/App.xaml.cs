using System.IO;
using System.Windows;
using System.Text.Json;
using VerbaFabula.Codex;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (CampaignFileServer.TryRun(e.Args))
        {
            Shutdown(0);
            return;
        }
        if (e.Args is not (["--verify-install"] or ["--stage-settings", _]))
        {
            base.OnStartup(e);
            CreateMainWindow().Show();
            return;
        }

        try
        {
            var root = AppContext.BaseDirectory;
            var settings = Path.Combine(root, "ambientazioni");
            if (e.Args.Length == 2) SettingDistribution.CopyPackages(e.Args[1], settings);
            else
            {
                SettingDistribution.Validate(settings);
                using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "codex.settings.json")));
                if (string.IsNullOrWhiteSpace(config.RootElement.GetProperty("executable").GetString()))
                    throw new InvalidDataException("Configurazione Codex incompleta.");
                var window = CreateMainWindow();
                window.ApplyTemplate();
            }
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Shutdown(1);
        }
    }

    private static MainWindow CreateMainWindow()
    {
        var root = FindContentRoot();
        var settings = Path.Combine(root, "ambientazioni");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var store = new CampaignStore(settings, Path.Combine(local, "VerbaFabula"), Path.Combine(local, "fantasy_cli"));
        var localConfig = Path.Combine(root, "codex.settings.local.json");
        var config = File.Exists(localConfig) ? localConfig : Path.Combine(root, "codex.settings.json");
        return new MainWindow(settings, store, new GameEngine(store, new CodexAgentRunner(config)));
    }

    private static string FindContentRoot()
    {
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "ambientazioni"))
            && File.Exists(Path.Combine(AppContext.BaseDirectory, "codex.settings.json"))) return AppContext.BaseDirectory;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "VerbaFabula.slnx"))) return dir.FullName;
        return AppContext.BaseDirectory;
    }
}
