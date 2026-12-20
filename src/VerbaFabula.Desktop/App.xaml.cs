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

    // I materiali distribuiti si trovano accanto all'eseguibile.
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
            var window = CreateMainWindow();
            window.ContentRendered += StartUpdates;
            window.Show();
            return;
        }

        try
        {
            var root = InstallDirectory;
            var settings = Path.Combine(root, "ambientazioni");
            if (e.Args.Length == 2) SettingDistribution.CopyPackages(e.Args[1], settings);
            else
            {
                if (Environment.GetEnvironmentVariable("VERBAFABULA_RELEASE_VERSION") is { } expected &&
                    BuildInfo.Current.Release?.ToString() != expected)
                    throw new InvalidDataException("La versione del gioco non corrisponde al tag del pacchetto.");
                SettingDistribution.Validate(settings);
                RemoteServer.VerifyAssets();
                RemoteAccessWindow.VerifyQrCode();
                var prompts = new NarrativeInstructions(Path.Combine(root, "prompts"));
                prompts.ValidateInstallation(Loc.Languages);
                var scratch = Directory.CreateTempSubdirectory("verbafabula-install-");
                try
                {
                    var preferences = new AgentPreferencesStore(root, scratch.FullName);
                    var defaults = preferences.Load();
                    var alternative = CliRegistry.All.First(cli => cli.Id != defaults.Active);
                    preferences.Save(defaults with { Active = alternative.Id });
                    if (preferences.Load().Active != alternative.Id)
                        throw new InvalidDataException("Configurazione IA incompleta.");
                    foreach (var list in new[] { Array.Empty<CliDefinition>(), CliRegistry.All.ToArray() })
                    {
                        var selection = new CliSelection(defaults, list, null);
                        var panel = new SettingsPanel();
                        panel.SetAi(preferences, selection, loadModels: false);
                        panel.ApplyTemplate();
                        if ((panel.NoProviders.Visibility == Visibility.Visible) != (list.Length == 0) ||
                            panel.Provider.Items.Count != list.Length)
                            throw new InvalidDataException("Interfaccia IA incompleta.");
                    }
                }
                finally { scratch.Delete(recursive: true); }
                var window = CreateMainWindow(saveDetectedLanguage: false);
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

    private static void StartUpdates(object? sender, EventArgs e)
    {
        var window = (MainWindow)sender!;
        window.ContentRendered -= StartUpdates;
        window.UpdatesPanel.Start(UserDirectory);
    }

    private static string UserDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VerbaFabula");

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

    private static MainWindow CreateMainWindow(bool saveDetectedLanguage = true)
    {
        var root = FindContentRoot();
        var settings = Path.Combine(root, "ambientazioni");
        var userDirectory = UserDirectory;
        Loc.Initialize(userDirectory, persist: saveDetectedLanguage);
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
