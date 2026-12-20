using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        CheckLanguagePreference(temp);
        await UpdatePanelChecks.RunAsync(temp);
        await RemoteNetworkChecks.RunAsync(temp);
        RemoteNoteChecks.Run();
        var settings = RepositoryPaths.Current.Settings;
        await CheckCreatorLeaseAsync(settings, temp);
        var store = new CampaignStore(settings, Path.Combine(temp, "campagne"));
        var runner = new DelayedRunner();
        var session = new GameSessionManager(store, runner);
        await RemoteAccessChecks.RunAsync(temp, session);
        var preferences = new AgentPreferencesStore(RepositoryPaths.Current.Root, temp);
        var profiles = preferences.Load();
        foreach (var cli in CliRegistry.All)
            profiles = profiles.WithProfile(cli.Id, profiles.Profile(cli.Id) with { Executable = Path.Combine(temp, cli.Executable) });
        preferences.Save(profiles with { Active = CliProvider.Antigravity });
        var window = new MainWindow(settings, session, preferences, temp)
            { ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            await CheckAvailabilityAsync(window, session, preferences, temp);
            await CheckCreatorAsync(window, session, runner);
            await ExerciseWindowAsync(window, session, runner, longCampaign);
        }
        finally { await session.ShutdownAsync(); }

        // Keep the extra DPI and language sweeps out of the timed input scenario.
        var creatorPreview = new CreatorPanel { FontFamily = window.FontFamily, FontSize = window.FontSize };
        foreach (string tag in Loc.Languages)
        {
            Loc.Save(temp, tag, null);
            creatorPreview.Language = System.Windows.Markup.XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag);
            CheckCreatorLayout(creatorPreview, tag);
        }
        Console.WriteLine("OK layout di pgCreator in tutte le lingue al 100%, 125%, 150% e 200%.");
    }

    private static void CheckLanguagePreference(string temp)
    {
        foreach (var (display, expected) in new[]
        {
            ("it-IT", "ita"), ("en-US", "eng"), ("es-MX", "spa"), ("de-AT", "deu"), ("fr-CA", "fra"),
            ("tr-TR", "tur"), ("zh-CN", "zho-hans"), ("zh-SG", "zho-hans"), ("ja-JP", "jpn"), ("vi-VN", "eng")
        })
        {
            string path = Path.Combine(temp, display);
            Loc.Initialize(path, CultureInfo.GetCultureInfo(display));
            using var preference = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, "lingua.json")));
            if (Loc.Language != expected || Loc.PreferredCampaignLanguage is not null ||
                preference.RootElement.GetProperty("language").GetString() != expected)
                throw new InvalidOperationException($"Lingua predefinita non valida per {display}.");
            Loc.Initialize(path, CultureInfo.GetCultureInfo("fr-FR"));
            if (Loc.Language != expected) throw new InvalidOperationException("Lingua salvata non ripristinata.");
        }
        var oldPreference = Path.Combine(temp, "lingua.json");
        File.WriteAllText(oldPreference, """{"language":"it"}""");
        Loc.Initialize(temp, CultureInfo.GetCultureInfo("en-US"));
        if (Loc.Language != "ita" || Loc.PreferredCampaignLanguage is not null)
            throw new InvalidOperationException("La vecchia preferenza deve seguire la lingua dell’interfaccia.");
        File.WriteAllText(oldPreference, """{"language":"it","campaignLanguage":{"code":"pt-BR"}}""");
        Loc.Initialize(temp, CultureInfo.GetCultureInfo("en-US"));
        if (Loc.Language != "ita" || Loc.PreferredCampaignLanguage?.Code != "por-br")
            throw new InvalidOperationException("La vecchia preferenza narrativa deve conservare la variante della lingua.");
        var language = new CampaignLanguage("und", "لسان البحر");
        Loc.Save(temp, "ita", language);
        Loc.Initialize(temp, CultureInfo.GetCultureInfo("en-US"));
        if (Loc.Language != "ita" || Loc.PreferredCampaignLanguage != language)
            throw new InvalidOperationException("Lingua personalizzata non ripristinata.");
        Loc.Save(temp, "ita", null);
        Loc.Initialize(temp, CultureInfo.GetCultureInfo("it-IT"));
    }

    private static void CheckAgentToolTips(SettingsPanel panel, Func<string, string> text)
    {
        var titles = panel.RolesGrid.Children.OfType<TextBlock>()
            .Where(item => Grid.GetColumn(item) == 0 && Grid.GetRow(item) > 0);
        foreach (var (label, role) in new[]
        {
            ("speaker.gm", "gm"), ("speaker.advisor", "advisor"), ("settings.ai.author", "author"),
            ("settings.ai.curator", "curator"), ("settings.ai.translator", "translator"), ("pg.role", "pg")
        })
        {
            var title = titles.Single(item => item.Text == text(label));
            if (title.ToolTip is not TextBlock { TextWrapping: TextWrapping.Wrap } tip ||
                !double.IsFinite(tip.MaxWidth) || tip.Text != text(role == "pg" ? "pg.roleHint" : $"settings.ai.tooltip.{role}") ||
                !ToolTipService.GetShowOnDisabled(title) || AutomationProperties.GetHelpText(title) != tip.Text)
                throw new InvalidOperationException($"Tooltip errato per {role} ({Loc.Language}).");
            if (role == "pg")
            {
                tip.Measure(new Size(tip.MaxWidth, double.PositiveInfinity));
                if (tip.DesiredSize.Width > tip.MaxWidth || tip.DesiredSize.Height <= 0 ||
                    tip.Text.Contains("pgCreator", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Tooltip del Biografo non leggibile ({Loc.Language}).");
                foreach (var selector in panel.RolesGrid.Children.OfType<ComboBox>().Where(c => Grid.GetRow(c) == Grid.GetRow(title)))
                    if (AutomationProperties.GetHelpText(selector) != tip.Text ||
                        !AutomationProperties.GetName(selector).Contains(title.Text))
                        throw new InvalidOperationException($"Descrizione accessibile del Biografo errata ({Loc.Language}).");
            }
        }
    }

    private static async Task CheckAvailabilityAsync(MainWindow window, IGameSession session, AgentPreferencesStore preferences, string temp)
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        await UntilAsync(() => session.Current.InMenu && session.Current.Catalog.Settings.Length > 0 && window.BannerSettings.IsEnabled);
        await UpdatePanelChecks.CheckPopupAsync(window.UpdatesPanel);
        window.UpdateLayout();
        if (window.CreateButton.IsEnabled || !window.AgentBanner.IsVisible || !window.BannerText.Text.Contains("PATH") ||
            window.CreateButton.TranslatePoint(new Point(0, window.CreateButton.ActualHeight), window).Y > window.ActualHeight)
            throw new InvalidOperationException("Avviso IA assente o creazione disponibile senza CLI.");
        var panel = window.SettingsArea;
        CheckCampaignGroups(window);
        Click(window.BannerSettings);
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (panel.Sections.SelectedIndex != 1 || panel.ProviderControls.IsVisible || panel.RolesGrid.IsVisible ||
            panel.SaveAi.IsVisible || !panel.NoProviders.IsVisible ||
            CliRegistry.All.Any(c => !panel.SupportedProviders.Text.Contains(c.Executable)))
            throw new InvalidOperationException(
                $"Impostazioni IA senza CLI errate ({panel.Sections.SelectedIndex}, {panel.ProviderControls.IsVisible}, " +
                $"{panel.RolesGrid.IsVisible}, {panel.SaveAi.IsVisible}, {panel.NoProviders.IsVisible}).");
        Click(panel.Back);

        var screenshots = Environment.GetEnvironmentVariable("VERBAFABULA_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(screenshots))
        {
            window.Width = 1180;
            window.Height = 790;
        }
        window.SettingsList.SelectedItem = window.SettingsList.Items.OfType<SettingEntry>().Single(x => x.Id == "high_fantasy");
        Click(window.SettingsButton);
        foreach (var tag in Loc.Languages.OrderBy(code => code == "ita"))
        {
            using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Current.Root,
                "localization", tag + ".json")));
            string Text(string key) => catalog.RootElement.GetProperty(key).GetString()!;
            var text = Text("desktop.nav.settings");
            var actionName = Text("settings.language");
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Current.Settings,
                "high_fantasy", tag, "ambientazione.json")));
            panel.LanguageChoice.SelectedValue = tag;
            Click(panel.SaveLanguage);
            await UntilAsync(() => Equals(window.SettingsButton.Content, text));
            window.UpdateLayout();
            if (window.UpdatesPanel.ActualWidth < 38 ||
                AutomationProperties.GetName(window.UpdatesPanel.Indicator) != Text("desktop.updates.title") ||
                !window.UpdatesPanel.Installed.Text.Contains(BuildInfo.Current.Display, StringComparison.Ordinal))
                throw new InvalidOperationException($"Icona aggiornamenti non disponibile o non tradotta ({tag}).");
            if (!Equals(window.CreateButton.Content, Text("desktop.catalog.create")))
                throw new InvalidOperationException($"Lingua precedente sul pulsante della campagna ({tag}).");
            window.Custom.IsChecked = true;
            if (!Equals(window.CreateButton.Content, Text("pg.open")))
                throw new InvalidOperationException($"Lingua precedente sul pulsante del personaggio ({tag}).");
            window.Preset.IsChecked = true;
            void CheckName(FrameworkElement element, string key)
            {
                if (AutomationProperties.GetName(element) != Text(key))
                    throw new InvalidOperationException($"Nome accessibile errato per {element.Name} ({tag}).");
            }
            CheckName(panel.CampaignLanguageSearch, "settings.campaignLanguage.search");
            CheckName(panel.CampaignLanguageChoice, "settings.campaignLanguage");
            CheckName(panel.CustomLanguage, "settings.campaignLanguage.customName");
            CheckName(window.GameMaster.DraftBox, "desktop.chat.gm.input");
            CheckName(window.Advisor.DraftBox, "desktop.chat.advisor.input");
            CheckName(window.CreatorArea.Editor, "pg.editor");
            CheckAgentToolTips(panel, Text);
            CheckAdvisorDpi(window, tag);
            using var preference = JsonDocument.Parse(File.ReadAllText(Path.Combine(temp, "lingua.json")));
            if (session.Current.UiLanguage != tag || session.Current.CampaignLanguage.Code != tag ||
                preference.RootElement.GetProperty("language").GetString() != tag ||
                panel.Sections.SelectedIndex != 0 || !panel.LanguagePane.IsVisible || window.MenuArea.IsVisible ||
                !window.BannerText.Text.Contains("PATH") ||
                !AutomationProperties.GetName(panel.LanguageChoice).Contains(actionName, StringComparison.Ordinal))
                throw new InvalidOperationException($"Cambio istantaneo della lingua non riuscito per {tag}.");
            if (window.SettingsList.SelectedItem is not SettingEntry { Id: "high_fantasy" } setting ||
                setting.Title != manifest.RootElement.GetProperty("title").GetString() ||
                setting.Description != manifest.RootElement.GetProperty("description").GetString() ||
                window.SettingDescription.Text != setting.Description ||
                setting.Language != tag || setting.TranslationNeeded)
                throw new InvalidOperationException("Anteprima dell’ambientazione non tradotta.");
            var date = new DateTimeOffset(2026, 12, 21, 17, 8, 0, TimeSpan.Zero);
            var locale = LanguageCode.Locale(tag);
            if (window.Language.IetfLanguageTag != locale.ToLowerInvariant() ||
                Loc.T("desktop.catalog.updatedAt", ("date", date)) != date.ToString("g", CultureInfo.GetCultureInfo(locale)))
                throw new InvalidOperationException("Data visualizzata con le impostazioni internazionali errate.");
            if (tag == "tur")
            {
                var search = new ChatPanel();
                search.Configure("gm");
                search.ShowHistory([new("gm", "İzmir"), new("gm", "Isparta")]);
                search.SearchBox.Text = "i";
                if (search.History.Items.Count != 1 || ((ChatLine)search.History.Items[0]).Text != "İzmir")
                    throw new InvalidOperationException("Ricerca turca non sensibile alla distinzione tra I e İ.");
            }
            if (tag is "jpn" or "zho-hans")
            {
                var chat = new ChatPanel();
                chat.Configure("gm");
                chat.AllowSending(true);
                bool sent = false;
                chat.Submitted += (_, _) => sent = true;
                var composition = tag == "jpn" ? "城に向かう" : "前往城堡";
                chat.DraftBox.Text = composition;
                var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window), Environment.TickCount, System.Windows.Input.Key.ImeProcessed)
                {
                    RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
                };
                chat.DraftBox.RaiseEvent(key);
                if (sent || key.Handled || chat.Draft != composition)
                    throw new InvalidOperationException("Composizione IME inviata prima della conferma.");
            }
            if (!string.IsNullOrWhiteSpace(screenshots))
            {
                CaptureSettings(window, screenshots, tag);
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                await Dispatcher.Yield(DispatcherPriority.Background);
                CaptureSettings(window, screenshots, tag + "-small");
                CaptureSettings(window, screenshots, tag + "-small-144", 144);
                var dialog = new NotesSaveErrorWindow(null)
                    { Owner = window, ShowActivated = false, Opacity = 0 };
                try
                {
                    dialog.Show();
                    if (dialog.Title != Text("desktop.notes.personal"))
                        throw new InvalidOperationException($"Titolo del dialogo note errato ({tag}).");
                    CaptureSettings(dialog, screenshots, tag + "-notes");
                }
                finally { dialog.Close(); }
                Click(panel.Back);
                await Dispatcher.Yield(DispatcherPriority.Background);
                CaptureSettings(window, screenshots, tag + "-catalog");
                Click(window.SettingsButton);
                window.Width = 1180;
                window.Height = 790;
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
        int unfiltered = panel.CampaignLanguageChoice.Items.Count;
        foreach (var query in new[] { "por-br", "pt-BR" })
        {
            panel.CampaignLanguageSearch.Text = query;
            panel.CampaignLanguageChoice.SelectedValue = "por-br";
            if (!Equals(panel.CampaignLanguageChoice.SelectedValue, "por-br") ||
                panel.CampaignLanguageChoice.Text != "portoghese brasiliano · português (Brasil)")
                throw new InvalidOperationException("Variante della lingua narrativa o nome visualizzato errato.");
        }
        Click(panel.SaveLanguage);
        if (session.Current.CampaignLanguage.Code != "por-br")
            throw new InvalidOperationException("Variante della lingua narrativa persa al salvataggio.");
        CheckAgentToolTips(panel, key => Loc.T(key));
        foreach (var query in new[] { "ara", "arabo", "العربية" })
        {
            panel.CampaignLanguageSearch.Text = query;
            panel.CampaignLanguageChoice.SelectedValue = "ara";
            if (!Equals(panel.CampaignLanguageChoice.SelectedValue, "ara") || panel.CampaignLanguageChoice.Items.Count >= unfiltered ||
                panel.CampaignLanguageChoice.Text != "arabo · العربية")
                throw new InvalidOperationException("Ricerca della lingua per codice, nome localizzato o nome nativo.");
        }
        Click(panel.SaveLanguage);
        if (session.Current.CampaignLanguage.Code != "ara" || window.TranslationWarning.Visibility != Visibility.Visible ||
            !window.NewCampaignLanguage.Text.Contains("arabo"))
            throw new InvalidOperationException("Riepilogo della lingua narrativa o avviso di traduzione assente.");
        panel.CampaignLanguageSearch.Text = "vietnamita";
        panel.CampaignLanguageSearch.Clear();
        if (!Equals(panel.CampaignLanguageChoice.SelectedValue, "ara"))
            throw new InvalidOperationException("Lingua selezionata persa durante la ricerca.");
        panel.CampaignLanguageChoice.SelectedValue = "und";
        if (!string.IsNullOrEmpty(panel.LanguageStatus.Text))
            throw new InvalidOperationException("Conferma di salvataggio non aggiornata.");
        panel.CustomLanguage.Text = "لسان البحر";
        Click(panel.SaveLanguage);
        if (session.Current.CampaignLanguage != new CampaignLanguage("und", "لسان البحر") ||
            panel.CustomLanguage.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("Scelta della lingua personalizzata o direzione errata.");
        var catalogItems = window.SettingsList.ItemsSource;
        panel.CustomLanguage.Text = "Lingua del mare";
        Click(panel.SaveLanguage);
        if (window.SettingsList.ItemsSource != catalogItems || !window.NewCampaignLanguage.Text.Contains("Lingua del mare"))
            throw new InvalidOperationException("Il cambio del nome della lingua deve aggiornare solo il riepilogo.");
        panel.CampaignLanguageChoice.SelectedValue = "";
        Click(panel.SaveLanguage);
        if (session.Current.CampaignLanguage.Code != "ita" || window.TranslationWarning.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Ripristino della lingua dell’interfaccia per le nuove campagne.");
        Click(panel.Back);

        // A non-executable fixture exercises catalog failure without invoking any real provider.
        var executable = Path.Combine(temp, "codex.exe");
        File.WriteAllText(executable, "");
        Click(window.RefreshButton);
        await UntilAsync(() => session.Current.InMenu && window.BannerSettings.IsEnabled);
        if (session.Current.CanCreate) throw new InvalidOperationException("Rilevamento durante l’aggiornamento del catalogo.");
        Click(window.BannerSettings);
        await UntilAsync(() => panel.Status.Text.Contains("Catalogo dei modelli non disponibile"));
        if (panel.Provider.Items.Count != 1 || !Equals(panel.Provider.SelectedValue, CliProvider.Codex) ||
            !panel.RolesGrid.IsVisible || !panel.SaveAi.IsVisible ||
            panel.RolesGrid.RowDefinitions.Count != Enum.GetValues<AgentRole>().Length + 1)
            throw new InvalidOperationException("Selezione della sola CLI disponibile.");
        Click(panel.Back);
        await UntilAsync(() => window.CreateButton.IsEnabled);
        if (!window.AgentBanner.IsVisible || !window.BannerText.Text.Contains("OpenAI Codex") ||
            preferences.Load().Active != CliProvider.Antigravity)
            throw new InvalidOperationException("Ripiego non segnalato o salvato senza consenso.");

        void OpenSettings(bool save)
        {
            Click(window.SettingsButton);
            window.SettingsArea.Sections.SelectedIndex = 1;
            if (save) Click(panel.SaveAi);
            Click(panel.Back);
        }
        OpenSettings(false);
        if (!window.DismissAgentNotice.IsVisible) throw new InvalidOperationException("Avviso perso dopo Annulla.");
        Click(window.DismissAgentNotice);
        OpenSettings(false);
        if (window.AgentBanner.IsVisible) throw new InvalidOperationException("Avviso chiuso riproposto.");
        OpenSettings(true);
        if (preferences.Load().Active != CliProvider.Codex || session.Current.AgentNotice != null)
            throw new InvalidOperationException("Preferenza esplicita non salvata.");
        var claude = Path.Combine(AppContext.BaseDirectory, "FakeCli", "VerbaFabula.FakeCli.exe");
        var configured = preferences.Load();
        var previousClaude = configured.Profile(CliProvider.ClaudeCode);
        var stale = previousClaude.Roles.SetItem(AgentRole.GameMaster, new RoleOptions("retired-model", "high"));
        preferences.Save(configured.WithProfile(CliProvider.ClaudeCode, previousClaude with { Executable = claude, Roles = stale }));
        var agy = Path.Combine(temp, "agy.exe");
        File.WriteAllText(agy, "");
        Click(window.SettingsButton);
        panel.Sections.SelectedIndex = 1;
        panel.Provider.SelectedValue = CliProvider.ClaudeCode;
        await UntilAsync(() => panel.CatalogSource.IsVisible && panel.RolesGrid.IsEnabled);
        var gm = panel.RolesGrid.Children.OfType<ComboBox>().Single(c => Grid.GetRow(c) == 1 && Grid.GetColumn(c) == 1);
        if (panel.Provider.Items.Count != 3 || !panel.CatalogSource.Text.Contains("Claude Code") ||
            !gm.Text.Contains("retired-model", StringComparison.Ordinal))
            throw new InvalidOperationException("Modello ritirato non segnalato.");
        var models = await preferences.ReadModelsAsync(CliProvider.ClaudeCode, default);
        gm.SelectedIndex = models.ToList().FindIndex(m => m.Id == "fable") + 1;
        if (!gm.Text.Contains("Fable", StringComparison.Ordinal) || panel.CatalogSource.Text != Loc.T("settings.ai.catalogCli"))
            throw new InvalidOperationException("Selezione del nuovo alias dal catalogo della CLI.");
        if (!string.IsNullOrWhiteSpace(screenshots))
            CaptureSettings(window, screenshots, "ita-claude");
        var version = models.Single(m => m.Id == "claude-fable-5-2");
        gm.SelectedIndex = models.ToList().IndexOf(version) + 1;
        Click(panel.SaveAi);
        Click(panel.Back);
        var saved = preferences.Load();
        if (saved.Active != CliProvider.ClaudeCode || saved.Profile(saved.Active).Roles[AgentRole.GameMaster].Model != version.Id ||
            saved.Profile(saved.Active).Roles[AgentRole.Advisor] != new RoleOptions("sonnet", "medium"))
            throw new InvalidOperationException("Versione esplicita o selezioni degli altri ruoli alterate.");
        File.Delete(agy);
        preferences.Save(configured);
        File.Delete(executable);
        window.Width = 1180;
        window.Height = 790;
        Console.WriteLine("OK WPF: lingua, avviso IA, catalogo assente, selezione automatica e rilevamento su apertura.");
    }

    private static void CheckAdvisorDpi(MainWindow window, string tag)
    {
        var advisor = new ChatPanel
        {
            FontFamily = window.FontFamily, FontSize = window.FontSize, Language = window.Language
        };
        advisor.Configure("advisor");
        advisor.ClearChatButton.Visibility = Visibility.Visible;
        var size = new Size(300, 300);
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            VisualTreeHelper.SetRootDpi(advisor, new DpiScale(scale, scale));
            advisor.Measure(size);
            advisor.Arrange(new Rect(size));
            advisor.UpdateLayout();
            if (VisualTreeHelper.GetDpi(advisor.SearchBox).DpiScaleX != scale ||
                advisor.History.ActualHeight < 48 || advisor.SearchBox.ActualWidth < 80)
                throw new InvalidOperationException($"Layout consulente {tag} a {scale:P0}, storico {advisor.History.ActualHeight}, ricerca {advisor.SearchBox.ActualWidth}.");
        }
    }

    private static void CheckCreatorLayout(CreatorPanel panel, string tag)
    {
        var size = new Size(764, 443); // Content below the main toolbar at 780 × 540.
        panel.Message.Text = string.Join("\n", Enumerable.Repeat(Loc.T("pg.message"), 20));
        var draft = new CreatorView(Guid.NewGuid(), "test", "Oria", "", 0, "Mira", [new("pgCreator", tag)], false,
            null, false, [], false, null);
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            VisualTreeHelper.SetRootDpi(panel, new DpiScale(scale, scale));
            void Show(CreatorView snapshot)
            {
                panel.Apply(snapshot, true);
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                panel.UpdateLayout();
                if (panel.Editor.ActualHeight < 60 || panel.History.ActualHeight < 40 || panel.SaveStatus.ActualWidth < 300 ||
                    panel.SaveStatus.TranslatePoint(new Point(0, panel.SaveStatus.ActualHeight), panel).Y >
                    panel.CreateButton.TranslatePoint(new Point(), panel).Y)
                    throw new InvalidOperationException($"Editor o stato troncato ({tag}, {scale:P0}), conflitti {snapshot.Conflicts.Length}, " +
                        $"editor {panel.Editor.ActualHeight}, stato {panel.SaveStatus.ActualWidth}×{panel.SaveStatus.ActualHeight}, " +
                        $"fine stato {panel.SaveStatus.TranslatePoint(new Point(0, panel.SaveStatus.ActualHeight), panel).Y}, " +
                        $"inizio pulsanti {panel.CreateButton.TranslatePoint(new Point(), panel).Y}.");
            }

            Show(draft);
            if (panel.CreatorTitle.Text != Loc.T("pg.role") || panel.History.Items[0] is not TextBlock author ||
                author.Text != Loc.T("pg.role") + ":\n" + tag)
                throw new InvalidOperationException($"Nome del Biografo errato ({tag}).");
            if (panel.UndoButton.Visibility != Visibility.Collapsed || panel.TakeButton.Visibility != Visibility.Visible)
                throw new InvalidOperationException($"Comandi di sola lettura errati ({tag}).");
            Show(draft with { Editing = true, Error = new AppMessage("pg.unavailable") });
            Show(draft with { Editing = true, Conflicts = [new(0, new string('A', 500), "Mira"), new(1, "B", "C")] });
            foreach (var button in new[] { panel.KeepButton, panel.AcceptButton })
            {
                var edge = button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), panel);
                if (!button.IsEnabled || button.ActualHeight < 30 ||
                    edge.X > panel.Editor.TranslatePoint(new Point(panel.Editor.ActualWidth, 0), panel).X ||
                    edge.Y > panel.SaveStatus.TranslatePoint(new Point(), panel).Y)
                    throw new InvalidOperationException($"Pulsante di risoluzione troncato ({tag}, {scale:P0}).");
            }
            panel.ConflictChoice.SelectedIndex = 1;
            if (panel.Mine.Text != "B" || panel.Proposal.Text != "C")
                throw new InvalidOperationException($"Conflitto selezionato errato ({tag}).");
        }
    }

    private static void CheckCampaignGroups(MainWindow window)
    {
        var group = ((ListCollectionView)window.SavesList.ItemsSource).GroupDescriptions.Single();
        var first = new CampaignEntry(Guid.NewGuid(), "high_fantasy", "Le Terre delle Sette Maree", 1,
            "Iria", DateTimeOffset.UtcNow, new("ita"));
        CampaignEntry[] saves =
        [
            first,
            first with { Selection = Guid.NewGuid(), Number = 2, SettingTitle = "The Lands of the Seven Tides", Language = new("eng") },
            first with { Selection = Guid.NewGuid(), Number = 3 }
        ];
        var view = new ListCollectionView(saves);
        view.GroupDescriptions.Add(group);
        var groups = view.Groups!.Cast<CollectionViewGroup>().ToArray();
        if (groups.Length != 2 || groups[0].ItemCount != 2 || !Equals(groups[1].Items.Single(), saves[1]))
            throw new InvalidOperationException("Campagne con titoli in lingue diverse raggruppate sotto lo stesso titolo.");
    }

    private static void CaptureSettings(Window window, string outputDirectory, string tag, int dpi = 96)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        int Pixels(double size) => (int)Math.Ceiling(size * dpi / 96);
        var image = new RenderTargetBitmap(Pixels(content.ActualWidth), Pixels(content.ActualHeight),
            dpi, dpi, PixelFormats.Pbgra32);
        image.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(outputDirectory);
        using var output = File.Create(Path.Combine(outputDirectory, $"settings-{tag}.png"));
        encoder.Save(output);
    }

    private sealed class CreatorClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        internal void Advance(int seconds) => timestamp += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private static async Task CheckCreatorLeaseAsync(string settings, string temp)
    {
        const string setting = "high_fantasy";
        var clock = new CreatorClock();
        var store = new CampaignStore(settings, Path.Combine(temp, "creator-lease", "campagne"));
        var session = new GameSessionManager(store, new DelayedRunner(), clock: clock);
        var remote = Guid.NewGuid();
        CreatorView Read(bool acquire = false) => session.ReadCreator(setting, remote, acquire)!;
        try
        {
            session.SetLanguages("ita", new("ita"));
            await session.RefreshCatalogAsync();
            if ((await session.OpenCreatorAsync(setting)).Outcome != CommandOutcome.Completed)
                throw new InvalidOperationException("Apertura della bozza per la prova dell’esclusiva fallita.");

            Task? modalTick = null;
            CreatorPanel panel = null!;
            panel = new CreatorPanel(key =>
            {
                if (key != "pg.resetConfirm") throw new InvalidOperationException(key);
                clock.Advance(45);
                modalTick = panel.TickAsync();
                clock.Advance(30);
                return false;
            });
            panel.Open(session, setting);
            var editor = panel.Editor;
            TextComposition Start()
            {
                var composition = new TextComposition(InputManager.Current, editor, "", TextCompositionAutoComplete.Off);
                TextCompositionManager.StartComposition(composition);
                return composition;
            }

            var first = Start();
            editor.Text = "Provvisorio";
            clock.Advance(45);
            await panel.TickAsync();
            clock.Advance(30);
            if (Read(true) is not { Editing: false, Revision: 0, Text: "" } || editor.Text != "Provvisorio")
                throw new InvalidOperationException("Esclusiva persa o testo provvisorio salvato durante la composizione.");
            TextCompositionManager.CompleteComposition(first);
            editor.Text = "Ada";
            await panel.TickAsync();
            if (Read().Text != "Ada") throw new InvalidOperationException("Salvataggio fermo dopo la composizione.");

            editor.Text = "Ada da Roma";
            Click(panel.ResetButton);
            if (modalTick is not { IsCompletedSuccessfully: true } || Read(true) is not { Editing: false, Text: "Ada" })
                throw new InvalidOperationException("Esclusiva persa o bozza modificata durante la conferma del reset.");
            await panel.TickAsync();
            if (Read().Text != "Ada da Roma") throw new InvalidOperationException("Modifiche perse annullando il reset.");

            var interrupted = Start();
            editor.Text = "Mira";
            editor.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, editor, panel.Message)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            await panel.TickAsync();
            if (Read().Text != "Mira") throw new InvalidOperationException("Salvataggio fermo dopo la perdita del focus.");
            TextCompositionManager.CompleteComposition(interrupted);

            // Without a renewal the second editor must still be able to acquire the draft.
            clock.Advance(60);
            if (!Read(true).Editing) throw new InvalidOperationException("Esclusiva della bozza non scaduta.");
            await panel.CloseAsync();
            Console.WriteLine("OK esclusiva della bozza durante composizione e conferma del reset.");
        }
        finally { await session.ShutdownAsync(); }
    }

    private static async Task CheckCreatorAsync(MainWindow window, IGameSession session, DelayedRunner runner)
    {
        await UntilAsync(() => session.Current.CanCreate);
        window.SettingsList.SelectedItem = window.SettingsList.Items.OfType<SettingEntry>().Single(x => x.Id == "high_fantasy");
        window.Custom.IsChecked = true;
        Click(window.CreateButton);
        await UntilAsync(() => window.CreatorArea.IsVisible && window.BusyBar.Visibility == Visibility.Collapsed);
        var panel = window.CreatorArea;
        if (panel.Editor.IsReadOnly || !panel.SendButton.IsEnabled && panel.Message.IsReadOnly)
            throw new InvalidOperationException("Editor della bozza non disponibile.");
        panel.Editor.Text = "Una maga nata a Nord.";
        panel.Editor.Select(4, 4);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.UpdateLayout();
        if (panel.Editor.ActualWidth < 100 || panel.CreateButton.TranslatePoint(new Point(0, panel.CreateButton.ActualHeight), window).Y > window.ActualHeight)
            throw new InvalidOperationException("Pagina del personaggio non adattata alla finestra minima.");
        var output = Environment.GetEnvironmentVariable("VERBAFABULA_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(output)) CaptureSettings(window, output, "creator-small");
        Click(panel.BackButton);
        await UntilAsync(() => !panel.IsVisible && session.Current.InMenu);
        Click(window.CreateButton);
        await UntilAsync(() => panel.IsVisible);
        if (panel.Editor.Text != "Una maga nata a Nord.") throw new InvalidOperationException("Bozza non ripristinata.");
        var pause = runner.Pause(AgentRole.PgCreator);
        panel.Message.Text = "Aggiungi il nome.";
        Click(panel.SendButton);
        await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (panel.Editor.IsReadOnly) throw new InvalidOperationException("L’agente blocca la scrittura.");
        panel.Editor.Text = "Una maga nata a Nord. Occhi verdi.";
        panel.Editor.Select(panel.Editor.Text.IndexOf("verdi", StringComparison.Ordinal), 5);
        pause.Resume.SetResult();
        await UntilAsync(() => panel.Editor.Text == "Mira, una maga nata a Nord. Occhi verdi.");
        if (panel.Editor.SelectedText != "verdi" || !panel.UndoButton.IsEnabled)
            throw new InvalidOperationException("Selezione persa durante la risposta di pgCreator.");
        Click(panel.UndoButton);
        await UntilAsync(() => panel.Editor.Text == "Una maga nata a Nord. Occhi verdi.");
        window.Width = 1280;
        window.Height = 820;
        panel.Apply(new CreatorView(Guid.NewGuid(), "high_fantasy", "Le Terre delle Sette Maree", "Una terra di porti, isole e antichi misteri.", 1,
            "Mira è una giovane maga cresciuta tra i fari del Nord. Cerca il fratello scomparso e porta con sé una mappa incompleta.\n\nÈ curiosa e prudente, ma davanti a un mistero dimentica ogni cautela.",
            [new ChatLine("player", "Quali luoghi potrebbe conoscere Mira?"), new ChatLine("pgCreator", "Potrebbe conoscere i porti del Nord e i racconti dei marinai. Vuoi aggiungere un ricordo legato al mare?")], true, null, false,
            [new CreatorConflict(12, "Nord", "Sud")], false, null), false);
        if (!panel.Conflicts.IsVisible || panel.Mine.Text != "Nord" || panel.Proposal.Text != "Sud" || panel.CreateButton.IsEnabled)
            throw new InvalidOperationException("Conflitto non mostrato o creazione ancora abilitata.");
        if (!string.IsNullOrWhiteSpace(output))
        {
            panel.Apply(new CreatorView(Guid.NewGuid(), "high_fantasy", "Le Terre delle Sette Maree", "Una terra di porti, isole e antichi misteri.", 1,
                "Mira è una giovane maga cresciuta tra i fari del Nord. Cerca il fratello scomparso e porta con sé una mappa incompleta.\n\nÈ curiosa e prudente, ma davanti a un mistero dimentica ogni cautela.",
                [new ChatLine("player", "Quali luoghi potrebbe conoscere Mira?"), new ChatLine("pgCreator", "Potrebbe conoscere i porti del Nord e i racconti dei marinai.")], true, null, false, [], false, null), true);
            CaptureSettings(window, output, "creator");
            panel.Apply(new CreatorView(Guid.NewGuid(), "high_fantasy", "Le Terre delle Sette Maree", "Una terra di porti, isole e antichi misteri.", 1, panel.Editor.Text,
                [new ChatLine("player", "Quali luoghi potrebbe conoscere Mira?"), new ChatLine("pgCreator", "Potrebbe conoscere i porti del Nord e i racconti dei marinai.")], true, null, false,
                [new CreatorConflict(12, "Nord", "Sud")], false, null), false);
            CaptureSettings(window, output, "creator-conflict");
        }
        panel.Refresh(false);
        Click(panel.BackButton);
        await UntilAsync(() => !panel.IsVisible && session.Current.InMenu);
        window.Preset.IsChecked = true;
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
        list.SelectedItem = list.Items.OfType<SettingEntry>().Single(x => x.Id == "high_fantasy");
        Click(Find<Button>("CreateButton"));
        await UntilAsync(() => session.Current.CanPrepare && window.RetryButton.IsVisible);
        if (!window.AgentBanner.IsVisible || !window.BannerTitle.Text.Contains("interrotta") || !window.BannerText.Text.Contains("Partita salvata"))
            throw new InvalidOperationException("Errore di preparazione non visibile.");
        Click(window.RetryButton);
        await UntilAsync(() => session.Current.CanAct && !draft.IsReadOnly);
        var id = session.Current.Campaign!.SessionId;
        await CheckIncrementalRenderingAsync(window, session, id);
        draft.Text = "مرحبا";
        if (draft.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("Direzione della bozza in arabo.");
        draft.Text = "Bozza da conservare";
        sidebar.DraftBox.Text = "Domanda da conservare";
        tabs.SelectedIndex = 1;
        await UntilAsync(() => notes.IsVisible && !notes.IsReadOnly);
        var notesDocument = notes.Document;
        var chatSource = history.ItemsSource;
        Click(window.SettingsButton);
        window.SettingsArea.LanguageChoice.SelectedValue = "spa";
        Click(window.SettingsArea.SaveLanguage);
        Click(window.SettingsArea.Back);
        if (!notes.IsVisible || notes.IsReadOnly || notes.Document != notesDocument ||
            draft.Text != "Bozza da conservare" || sidebar.DraftBox.Text != "Domanda da conservare" ||
            chatSource != history.ItemsSource || session.Current.Campaign?.SessionId != id ||
            session.Current.Campaign?.Language.Code != "ita" || session.Current.CampaignLanguage.Code != "spa" ||
            !window.TurnHeader.Text.StartsWith("Campaña", StringComparison.Ordinal))
            throw new InvalidOperationException("Vista, note o bozze perse cambiando lingua.");
        Click(journal);
        Click(window.SettingsButton);
        window.SettingsArea.LanguageChoice.SelectedValue = "ita";
        Click(window.SettingsArea.SaveLanguage);
        Click(window.SettingsArea.Back);
        if (!window.JournalArea.IsVisible || !window.TurnHeader.Text.StartsWith("Campagna", StringComparison.Ordinal))
            throw new InvalidOperationException("Il cambio della lingua non deve ricreare la vista del diario.");
        Click(play);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        tabs.SelectedIndex = 0;
        draft.Text = "城に向かう";
        sidebar.DraftBox.Text = "前往城堡";
        foreach (var tag in Loc.Languages.OrderBy(code => code == "ita"))
        {
            Click(window.SettingsButton);
            window.SettingsArea.LanguageChoice.SelectedValue = tag;
            Click(window.SettingsArea.SaveLanguage);
            Click(window.SettingsArea.Back);
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (gm.History.ActualHeight < 48 || sidebar.History.ActualHeight < 48)
                throw new InvalidOperationException($"Storico non leggibile ({tag}) GM {gm.History.ActualHeight}, consulente {sidebar.History.ActualHeight}.");
            if (Loc.Language != tag || !gm.IsVisible || !sidebar.IsVisible ||
                draft.Text != "城に向かう" || sidebar.DraftBox.Text != "前往城堡" ||
                session.Current.Campaign?.SessionId != id || session.Current.Campaign?.Language.Code != "ita")
                throw new InvalidOperationException($"Bozze o campagna alterate dopo il cambio lingua ({tag}).");
            if (Environment.GetEnvironmentVariable("VERBAFABULA_SCREENSHOTS") is { Length: > 0 } output)
                CaptureSettings(window, output, tag + "-play");
        }
        window.Width = 1180;
        window.Height = 790;
        draft.Clear();
        sidebar.ClearDraft();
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
                    await InputAsync("impostazioni durante il turno", () => Click(window.SettingsButton),
                        () => window.SettingsArea.LanguagePane.IsVisible && !window.SettingsArea.AiSection.IsEnabled);
                    await InputAsync("ritorno al turno", () => Click(window.SettingsArea.Back),
                        () => gm.IsVisible && draft.IsReadOnly);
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
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        foreach (var tag in Loc.Languages.OrderBy(code => code == "ita"))
        {
            Click(window.SettingsButton);
            window.SettingsArea.LanguageChoice.SelectedValue = tag;
            Click(window.SettingsArea.SaveLanguage);
            Click(window.SettingsArea.Back);
            await Dispatcher.Yield(DispatcherPriority.Background);
            window.UpdateLayout();
            var delete = FindDeleteButton(window.SavesList) ?? throw new InvalidOperationException("Pulsante di eliminazione assente.");
            Click(delete);
            if (!window.DeleteOverlay.IsVisible || window.MenuArea.IsEnabled ||
                window.DeleteHeading.Text != Loc.T("desktop.delete.title") ||
                !Equals(window.CancelDeleteButton.Content, Loc.T("common.cancel")))
                throw new InvalidOperationException($"Dialogo di eliminazione errato ({tag}).");
            if (Environment.GetEnvironmentVariable("VERBAFABULA_SCREENSHOTS") is { Length: > 0 } output)
                CaptureSettings(window, output, tag + "-delete");
            Click(window.CancelDeleteButton);
        }
        window.Width = 1180;
        window.Height = 790;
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

    private static Button? FindDeleteButton(DependencyObject root)
    {
        if (root is Button { Name: "DeleteCampaignButton" } button) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindDeleteButton(VisualTreeHelper.GetChild(root, i)) is { } result) return result;
        return null;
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
            if (result.Outcome != CommandOutcome.Completed) throw new InvalidOperationException(Loc.Text(result.Message));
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
        private readonly ScriptedRunner scripted = new() { FailAuthorOnce = true };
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
            if (request.Role == AgentRole.PgCreator)
                return new("""{"message":"Fatto","description":"Mira, una maga nata a Nord."}""", new("wpf-creator"));
            return await scripted.RunAsync(request, ct);
        }
    }
}
