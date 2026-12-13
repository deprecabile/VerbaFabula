using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using VerbaFabula.Agents;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/VerbaFabula;component/Theme/Atlas.xaml", UriKind.Relative) };
        app.Startup += async (_, args) =>
        {
            var temp = Directory.CreateTempSubdirectory("verbafabula-wpf-");
            try
            {
                await RunAsync(temp.FullName, args.Args is ["--long"]);
                app.Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                app.Shutdown(1);
            }
            finally { temp.Delete(true); }
        };
        return app.Run();
    }

    private static async Task RunAsync(string temp, bool longCampaign)
    {
        await RemoteNetworkChecks.RunAsync(temp);
        RemoteNoteChecks.Run();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "VerbaFabula.slnx"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Progetto non trovato.");
        var settings = Path.Combine(root.FullName, "ambientazioni");
        var store = new CampaignStore(settings, temp);
        var runner = new DelayedRunner();
        var session = new GameSessionManager(store, runner);
        await RemoteAccessChecks.RunAsync(temp, session);
        var preferences = new AgentPreferencesStore(root.FullName, temp);
        var profiles = preferences.Load();
        foreach (var cli in CliRegistry.All)
            profiles = profiles.WithProfile(cli.Id, profiles.Profile(cli.Id) with { Executable = Path.Combine(temp, cli.Executable) });
        preferences.Save(profiles with { Active = CliProvider.Antigravity });
        var window = new MainWindow(settings, session, preferences)
            { ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            await CheckAvailabilityAsync(window, session, preferences, temp);
            await ExerciseWindowAsync(window, session, runner, longCampaign);
        }
        finally { await session.ShutdownAsync(); }
    }

    private static async Task CheckAvailabilityAsync(MainWindow window, IGameSession session, AgentPreferencesStore preferences, string temp)
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        await UntilAsync(() => session.Current.InMenu && session.Current.Catalog.Settings.Length > 0 && window.BannerSettings.IsEnabled);
        window.UpdateLayout();
        if (window.CreateButton.IsEnabled || !window.AgentBanner.IsVisible || !window.BannerText.Text.Contains("PATH") ||
            window.CreateButton.TranslatePoint(new Point(0, window.CreateButton.ActualHeight), window).Y > window.ActualHeight)
            throw new InvalidOperationException("Avviso IA assente o creazione disponibile senza CLI.");
        var empty = new AgentSettingsWindow(preferences, preferences.Discover())
            { ShowActivated = false, Opacity = 0, ShowInTaskbar = false };
        empty.Show();
        if (empty.ProviderControls.IsVisible || empty.RolesGrid.IsVisible || empty.Save.IsVisible ||
            !empty.NoProviders.IsVisible || empty.Cancel.Content.ToString() != "Chiudi" ||
            CliRegistry.All.Any(c => !empty.SupportedProviders.Text.Contains(c.Executable)))
            throw new InvalidOperationException("Impostazioni IA senza CLI errate.");
        empty.Close();

        // A non-executable fixture exercises catalog failure without invoking any real provider.
        var executable = Path.Combine(temp, "codex.exe");
        File.WriteAllText(executable, "");
        Click(window.RefreshButton);
        await UntilAsync(() => session.Current.InMenu && window.BannerSettings.IsEnabled);
        if (session.Current.CanCreate) throw new InvalidOperationException("Rilevamento durante l’aggiornamento del catalogo.");
        var inspected = window.Dispatcher.InvokeAsync(async () =>
        {
            var dialog = window.OwnedWindows.OfType<AgentSettingsWindow>().Single();
            dialog.Opacity = 0;
            try
            {
                await UntilAsync(() => dialog.Status.Text.Contains("Catalogo dei modelli non disponibile"));
                if (dialog.Provider.Items.Count != 1 || !Equals(dialog.Provider.SelectedValue, CliProvider.Codex) ||
                    !dialog.RolesGrid.IsVisible || !dialog.Save.IsVisible)
                    throw new InvalidOperationException("Selezione della sola CLI disponibile.");
            }
            finally { dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        Click(window.BannerSettings);
        await inspected.Task.Unwrap();
        await UntilAsync(() => window.CreateButton.IsEnabled);
        if (!window.AgentBanner.IsVisible || !window.BannerText.Text.Contains("OpenAI Codex") ||
            preferences.Load().Active != CliProvider.Antigravity)
            throw new InvalidOperationException("Ripiego non segnalato o salvato senza consenso.");

        void OpenSettings(bool save)
        {
            window.Dispatcher.InvokeAsync(() =>
            {
                var dialog = window.OwnedWindows.OfType<AgentSettingsWindow>().Single();
                if (save) Click(dialog.Save);
                else dialog.Close();
            }, DispatcherPriority.ApplicationIdle);
            Click(window.AgentSettingsButton);
        }
        OpenSettings(false);
        if (!window.DismissAgentNotice.IsVisible) throw new InvalidOperationException("Avviso perso dopo Annulla.");
        Click(window.DismissAgentNotice);
        OpenSettings(false);
        if (window.AgentBanner.IsVisible) throw new InvalidOperationException("Avviso chiuso riproposto.");
        OpenSettings(true);
        if (preferences.Load().Active != CliProvider.Codex || session.Current.AgentNotice != null)
            throw new InvalidOperationException("Preferenza esplicita non salvata.");
        File.Delete(executable);
        window.Width = 1180;
        window.Height = 790;
        Console.WriteLine("OK WPF: avviso IA, catalogo assente, selezione automatica e rilevamento su apertura.");
    }

    private static async Task ExerciseWindowAsync(MainWindow window, IGameSession session, DelayedRunner runner, bool longCampaign)
    {
        T Find<T>(string name) => (T)window.FindName(name);
        var gm = Find<ChatPanel>("GameMaster");
        var draft = (TextBox)gm.FindName("DraftBox");
        var search = (TextBox)gm.FindName("SearchBox");
        var history = (ListBox)gm.FindName("History");
        var tabs = Find<TabControl>("SideTabs");
        var notes = (RichTextBox)Find<NotesPanel>("Notes").FindName("NotesEditor");
        var journal = Find<Button>("JournalNav");
        var play = Find<Button>("PlayNav");
        var sidebar = Find<ChatPanel>("Advisor");
        await UntilAsync(() => session.Current.CanCreate && Find<Button>("CreateButton").IsEnabled);
        var list = Find<ComboBox>("SettingsList");
        list.SelectedItem = list.Items.OfType<SettingEntry>().Single(x => x.Id == "fantasy");
        Click(Find<Button>("CreateButton"));
        await UntilAsync(() => session.Current.CanPrepare && window.RetryButton.IsVisible);
        if (!window.AgentBanner.IsVisible || !window.BannerTitle.Text.Contains("interrotta") || !window.BannerText.Text.Contains("Partita salvata"))
            throw new InvalidOperationException("Errore di preparazione non visibile.");
        Click(window.RetryButton);
        await UntilAsync(() => session.Current.CanAct && !draft.IsReadOnly);
        var id = session.Current.Campaign!.SessionId;
        await CheckIncrementalRenderingAsync(window, session, id);
        var timings = new Dictionary<string, List<double>>();
        string expected = "";

        // The coordinator runs outside the dispatcher, so its stopwatch includes any
        // time that WPF is busy before it can dispatch the next input.
        await Task.Run(async () =>
        {
            async Task InputAsync(string label, Action input, Func<bool> applied)
            {
                var start = Stopwatch.GetTimestamp();
                await window.Dispatcher.InvokeAsync(async () =>
                {
                    input();
                    await UntilAsync(applied);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (!applied()) throw new InvalidOperationException(label);
                }, DispatcherPriority.Input).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(10));
                if (!timings.TryGetValue(label, out var samples)) timings[label] = samples = [];
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            async Task ExerciseAsync(string phase, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    await InputAsync($"{phase} · Note", () => tabs.SelectedIndex = 1,
                        () => notes.IsVisible && notes.IsEnabled && !notes.IsReadOnly && Text(notes) == expected);
                    foreach (var c in "nota")
                    {
                        expected += c;
                        await InputAsync($"{phase} · scrittura RTF", () => notes.AppendText(c.ToString()),
                            () => Text(notes) == expected);
                    }
                    await InputAsync($"{phase} · Consulente", () => tabs.SelectedIndex = 0, () => sidebar.IsVisible);
                    foreach (var c in "porto")
                    {
                        await InputAsync($"{phase} · ricerca", () => search.AppendText(c.ToString()),
                            () => search.Text.EndsWith(c) && history.Items.Count > 0);
                    }
                    await InputAsync($"{phase} · ricerca", search.Clear, () => search.Text.Length == 0);
                    await InputAsync($"{phase} · Diario", () => Click(journal), () => Find<Border>("JournalArea").IsVisible);
                    await InputAsync($"{phase} · Gioca", () => Click(play), () => gm.IsVisible);
                }
            }

            await ExerciseAsync("avvio", 1);
            if (longCampaign)
            {
                Console.WriteLine("Simulazione di 100 turni con salvataggi, aggiornamenti della chat e revisioni della wiki…");
                var turns = Task.Run(async () =>
                {
                    for (int i = 0; i < 100; i++)
                    {
                        var result = await session.ActAsync(id, $"Osservo il porto al turno {i + 1}.");
                        if (result is not { MessageRecorded: true, Outcome: CommandOutcome.Completed })
                            throw new InvalidOperationException($"Turno {i + 1} non riuscito. {result.Message}");
                    }
                });
                while (!turns.IsCompleted)
                {
                    await InputAsync("durante i turni · dispatcher", () => { }, () => gm.IsVisible);
                    await Task.Delay(20);
                }
                await turns;
                await InputAsync("storico completo", () => { }, () => !draft.IsReadOnly && history.Items.Count >= 201);
            }
            for (int i = 1; i <= 40; i++)
                await InputAsync("riposo · bozza", () => draft.AppendText("a"), () => !draft.IsReadOnly && draft.Text.Length == i);
            await ExerciseAsync("riposo", 20);
            foreach (var role in new[] { AgentRole.GameMaster, AgentRole.Advisor })
            {
                var pause = runner.Pause(role);
                var action = role == AgentRole.GameMaster ? session.ActAsync(id, "Osservo il porto.") : session.AdviseAsync(id, "Cosa so?");
                await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
                try
                {
                    await InputAsync("blocco invio", () => { }, () => draft.IsReadOnly && Find<Button>("CancelButton").IsEnabled);
                    await ExerciseAsync(role == AgentRole.GameMaster ? "Game Master" : "Consulente", 20);
                    if (action.IsCompleted) throw new InvalidOperationException("Agente terminato durante la prova.");
                }
                finally { pause.Resume.SetResult(); }
                var outcome = await action;
                if (outcome is not { MessageRecorded: true, Outcome: CommandOutcome.Completed })
                    throw new InvalidOperationException($"Turno simulato non riuscito. {outcome.Message}");
            }
        });

        await UntilAsync(() => session.Current.Idle && !draft.IsReadOnly && session.Current.Notes is { InUse: false });
        if (draft.Text != new string('a', 40)) throw new InvalidOperationException("Bozza locale persa.");
        search.Text = "porto";
        Click(Find<Button>("MenuNav"));
        await UntilAsync(() => session.Current.CanLoad && Find<Button>("LoadButton").IsEnabled);
        Click(Find<Button>("LoadButton"));
        await UntilAsync(() => session.Current.CanAct && !draft.IsReadOnly);
        if (draft.Text.Length != 0 || search.Text.Length != 0 || history.Items.Count != session.Current.Campaign!.GameChat.Length)
            throw new InvalidOperationException("Interfaccia non riallineata dopo la riapertura.");
        tabs.SelectedIndex = 1;
        await UntilAsync(() => notes.IsVisible && !notes.IsReadOnly && Text(notes) == expected);
        window.Close();
        await UntilAsync(() => !window.IsVisible && session.Current.Stopping);
        Console.WriteLine("Input fino al controllo aggiornato e al passaggio del dispatcher a priorità Background (ms)");
        bool slow = false;
        foreach (var (label, samples) in timings)
        {
            samples.Sort();
            double p95 = samples[(int)Math.Ceiling(samples.Count * .95) - 1];
            Console.WriteLine($"{label,-32} n={samples.Count,3} mediana={samples[samples.Count / 2],6:F1} p95={p95,6:F1} max={samples[^1],6:F1}");
            if (samples.Count >= 20 && (p95 > 100 || samples[^1] > 500)) slow = true;
        }
        if (slow) throw new InvalidOperationException("Reattività da verificare (p95 oltre 100 ms o picco oltre 500 ms).");
    }

    private static async Task CheckIncrementalRenderingAsync(MainWindow window, IGameSession session, Guid id)
    {
        var chat = window.GameMaster;
        var history = chat.History;
        var source = history.ItemsSource;
        var advisor = window.Advisor.History.ItemsSource;
        var sheet = window.CharacterSheet;
        var document = sheet.Page.Document;
        var firstHeading = ((Section)document.Blocks.FirstBlock!).Blocks.FirstBlock;
        var choices = sheet.Sections.ItemsSource;
        var firstItem = sheet.Sections.Items[1];
        var journal = window.JournalText;
        var settings = window.SettingsList.ItemsSource;
        var saves = window.SavesList.ItemsSource;
        chat.DraftBox.Text = "Bozza sul PC";
        chat.SearchBox.Text = "PORTO";
        int count = history.Items.Count;
        var first = history.Items[0];

        async Task TurnAsync(string text)
        {
            var result = await session.ActAsync(id, text);
            if (result.Outcome != CommandOutcome.Completed) throw new InvalidOperationException(result.Message);
            await UntilAsync(() => !chat.DraftBox.IsReadOnly && window.TurnHeader.Text.EndsWith($"Turno {session.Current.Campaign!.Turn}"));
            count++;
            if (history.ItemsSource != source || window.Advisor.History.ItemsSource != advisor ||
                window.SettingsList.ItemsSource != settings || window.SavesList.ItemsSource != saves ||
                history.Items.Count != count || history.Items[0] != first || chat.SearchBox.Text != "PORTO" ||
                chat.DraftBox.Text != "Bozza sul PC")
                throw new InvalidOperationException("Aggiornamento incrementale dello storico filtrato non riuscito.");
        }

        await TurnAsync("parlo");
        if (journal.Text != session.Current.Campaign!.Journal || !journal.Text.Contains("traghettatore"))
            throw new InvalidOperationException("Primo aggiornamento del diario non valido.");
        journal.Select(0, 5);
        await TurnAsync("compro una corda");
        if (sheet.Sections.ItemsSource != choices || sheet.Sections.Items[1] != firstItem ||
            sheet.Page.Document != document || ((Section)document.Blocks.FirstBlock!).Blocks.FirstBlock != firstHeading ||
            !Text(sheet.Page).Contains("Una corda"))
            throw new InvalidOperationException("Le sezioni della scheda devono aggiornarsi in posizione.");
        sheet.Sections.SelectedIndex = 1;
        var selected = sheet.Page.Document;
        await TurnAsync("chiudo arco");
        if (journal.SelectedText != "Manca" || journal.Text.ReplaceLineEndings("\n") != session.Current.Campaign!.Journal ||
            sheet.Page.Document != selected || sheet.Sections.SelectedItem != firstItem)
            throw new InvalidOperationException("Selezione della scheda o del diario persa dopo l’aggiornamento.");
        chat.ClearSearch();
        chat.ClearDraft();
        if (history.ItemsSource != source || history.Items.Count != session.Current.Campaign!.GameChat.Length)
            throw new InvalidOperationException("Ripristino dello storico completo non riuscito.");
        Console.WriteLine("OK WPF incrementale, filtro e bozza locali, selezione del diario e sezioni della scheda.");
    }

    private static string Text(RichTextBox editor) =>
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text.TrimEnd('\r', '\n');

    private static void Click(Button button)
    {
        if (!button.IsEnabled) throw new InvalidOperationException(button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        var start = Stopwatch.GetTimestamp();
        while (!ready())
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > 20)
                throw new TimeoutException("Il controllo WPF non ha raggiunto lo stato atteso.");
            await Task.Delay(1);
        }
    }

    private sealed class PausePoint(AgentRole role)
    {
        internal AgentRole Role { get; } = role;
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DelayedRunner : IAgentRunner
    {
        private readonly EngineChecks.ScriptedRunner scripted = new() { FailAuthorOnce = true };
        private PausePoint? next;

        internal PausePoint Pause(AgentRole role) => next = new(role);

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            if (next is { } pause && request.Role == pause.Role)
            {
                next = null;
                pause.Started.SetResult();
                await pause.Resume.Task.WaitAsync(TimeSpan.FromSeconds(90), ct);
            }
            return await scripted.RunAsync(request, ct);
        }
    }
}
