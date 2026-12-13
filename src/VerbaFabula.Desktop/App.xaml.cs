using System.IO;
using System.Windows;
using VerbaFabula.Agents;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Web;

namespace VerbaFabula.Desktop;

public partial class App : System.Windows.Application
{
    private SingleInstance? singleInstance;

    // In una release autoestraente AppContext.BaseDirectory punta alla cache di .NET.
    private static string InstallDirectory => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (RemoteNetwork.TryFirewall(e.Args, out int exitCode))
        {
            Shutdown(exitCode);
            return;
        }
        if (e.Args is not (["--verify-install"] or ["--stage-settings", _]))
        {
            if (!SingleInstance.TryStart(ActivateMainWindow, out singleInstance))
            {
                Shutdown(0);
                return;
            }
            base.OnStartup(e);
            CreateMainWindow().Show();
            return;
        }

        try
        {
            var root = InstallDirectory;
            var settings = Path.Combine(root, "ambientazioni");
            if (e.Args.Length == 2) SettingDistribution.CopyPackages(e.Args[1], settings);
            else
            {
                SettingDistribution.Validate(settings);
                RemoteServer.VerifyAssets();
                RemoteAccessWindow.VerifyQrCode();
                var prompts = new NarrativeInstructions(Path.Combine(root, "prompts"));
                prompts.ReadCharacterCreation();
                prompts.ReadIdeation();
                foreach (var role in Enum.GetValues<AgentRole>()) prompts.Read(role);
                var scratch = Directory.CreateTempSubdirectory("verbafabula-install-");
                try
                {
                    var preferences = new AgentPreferencesStore(root, scratch.FullName);
                    var defaults = preferences.Load();
                    preferences.Save(defaults with { Active = CliProvider.Antigravity });
                    if (preferences.Load().Active != CliProvider.Antigravity)
                        throw new InvalidDataException("Configurazione IA incompleta.");
                    new AgentSettingsWindow(preferences).ApplyTemplate();
                }
                finally { scratch.Delete(recursive: true); }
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

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        singleInstance = null;
        base.OnExit(e);
    }

    private void ActivateMainWindow()
    {
        if (MainWindow is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        if (!window.IsVisible) window.Show();
        var target = window.OwnedWindows.OfType<Window>().LastOrDefault(w => w.IsVisible) ?? window;
        target.Activate();
    }

    private static MainWindow CreateMainWindow()
    {
        var root = FindContentRoot();
        var settings = Path.Combine(root, "ambientazioni");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userDirectory = Path.Combine(local, "VerbaFabula");
        var store = new CampaignStore(settings, Path.Combine(userDirectory, "campagne"));
        var preferences = new AgentPreferencesStore(root, userDirectory);
        var prompts = new NarrativeInstructions(Path.Combine(root, "prompts"));
        var session = new GameSessionManager(store, new ConfiguredAgentRunner(preferences), prompts,
            Path.Combine(root, "gioco.settings.json"));
        return new MainWindow(settings, session, preferences, userDirectory);
    }

    private static string FindContentRoot()
    {
        var root = InstallDirectory;
        if (Directory.Exists(Path.Combine(root, "ambientazioni"))
            && File.Exists(Path.Combine(root, AgentPreferencesStore.DefaultsFile))) return root;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "VerbaFabula.slnx"))) return dir.FullName;
        return AppContext.BaseDirectory;
    }
}
