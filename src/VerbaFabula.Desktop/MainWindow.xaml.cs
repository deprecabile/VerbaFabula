using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using VerbaFabula.Core;
using VerbaFabula.Application;
using VerbaFabula.Agents;
using VerbaFabula.Localization;

namespace VerbaFabula.Desktop;

public partial class MainWindow : Window
{
    private readonly IGameSessionHost session;
    private readonly AgentPreferencesStore preferences;
    private readonly string settingsRoot;
    private readonly string userDirectory;
    private RemoteAccess? remote;
    private bool editingSettings;
    private bool editingCreator;
    private AppMessage? dismissedAgentNotice;
    private AppMessage? displayedStatus;
    private GameSessionState rendered = new();
    private Guid? cursor;
    private int renderQueued;
    private bool initialized;
    private bool closing;
    private bool canClose;

    public MainWindow(string settingsRoot, IGameSessionHost session, AgentPreferencesStore preferences, string? userDirectory = null)
    {
        InitializeComponent();
        this.settingsRoot = settingsRoot;
        this.userDirectory = userDirectory ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VerbaFabula");
        this.session = session;
        this.preferences = preferences;
        preferences.Restored += PreferencesRestored;
        SettingsArea.OpenAi += DiscoverSettingsAgents;
        SettingsArea.CloseRequested += CloseSettings;
        SettingsArea.LanguageSaved += SaveLanguage;
        SettingsArea.AiSaved += () => session.SetAgentAvailability(true);
        CreatorArea.Closed += () => { editingCreator = false; ShowCentralArea(); UpdateControls(); };
        Loc.Changed += LanguageChanged;
        Language = XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag);
        session.SetLanguages(Loc.Language, Loc.PreferredCampaignLanguage);
        GameMaster.Configure("gm");
        Advisor.Configure("advisor");
        GameMaster.Submitted += async (_, _) => await SendAsync(GameMaster);
        Advisor.Submitted += async (_, _) => await SendAsync(Advisor);
        Advisor.ClearChatButton.Visibility = Visibility.Visible;
        Advisor.ClearChatButton.Click += ClearAdvisorClick;
        Notes.EditorLostFocus += SavePendingNotes;
        Notes.IsVisibleChanged += NotesVisibilityChanged;
        Deactivated += SavePendingNotes;
        initialized = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        session.StateChanged += SessionStateChanged;
        DiscoverAgents();
        Render();
        if (rendered.InMenu) await session.RefreshCatalogAsync();
    }

    // A slow dispatcher only needs one pending notification. Read from the last
    // applied cursor so a direct render after a command cannot be rolled back.
    private void SessionStateChanged(GameSessionState state)
    {
        if (Interlocked.Exchange(ref renderQueued, 1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref renderQueued, 0);
            Render();
        });
    }

    private void Render()
    {
        if (canClose) return;
        var update = session.ReadUpdate(cursor);
        var next = update.State;
        if (cursor.HasValue && next.Version <= rendered.Version) return;
        var previous = rendered;
        cursor = update.Cursor;
        rendered = next;
        if (editingCreator && next.Campaign is not null) CreatorArea.CampaignOpened();
        if (update.SettingsChanged) ShowSettings(next.Catalog);
        else if (update.Changed(SessionField.UiLanguage)) UpdateSetting();
        else if (update.Changed(SessionField.CampaignLanguage)) ShowNewCampaignLanguage();
        if (update.CampaignsChanged)
            ShowSaves(next.Catalog, next.Operation == GameOperation.Delete ||
                next.Catalog.Campaigns.Length < previous.Catalog.Campaigns.Length);
        bool changing = previous.Campaign?.SessionId != next.Campaign?.SessionId;
        if (changing)
        {
            ResetNotes();
            GameMaster.ClearDraft();
            Advisor.ClearDraft();
            SideTabs.SelectedIndex = 0;
        }
        if (next.Campaign is { } campaign)
        {
            if (update.IsFull || !ReferenceEquals(previous.Campaign, campaign))
                ShowCampaign(update, campaign, previous.Campaign, changing);
            if (Notes.IsVisible && access == NotesAccess.ReadOnly && next.Notes is { } notes &&
                (previous.Notes?.Revision != notes.Revision || !notes.InUse))
                _ = OpenNotesAsync();
            if (update.IsFull || previous.Notes != next.Notes) ShowNotesStatus(next.Notes);
        }
        else
        {
            Title = "VerbaFabula";
            GameNav.Visibility = Visibility.Collapsed;
        }
        ShowCentralArea();
        ShowAgentBanner(next);
        if (update.IsFull || previous.Idle != next.Idle || previous.CanPrepare != next.CanPrepare ||
            !Equals(previous.Status, next.Status) || !Equals(previous.PreparationNotice, next.PreparationNotice))
            ShowStatus(next);
        UpdateControls();
    }

    private async void MenuNavClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is not { } campaign) return;
        CloseSettings();
        var result = await session.LeaveCampaignAsync(campaign.SessionId, rendered.OperationId);
        Render();
        if (result.Outcome == CommandOutcome.Cancelled) FocusNotes();
    }

    protected override void OnClosed(EventArgs e)
    {
        preferences.Restored -= PreferencesRestored;
        session.StateChanged -= SessionStateChanged;
        Loc.Changed -= LanguageChanged;
        UpdatesPanel.Stop();
        base.OnClosed(e);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await session.RefreshCatalogAsync(rendered.OperationId);

    private void PreferencesRestored(CliProvider provider, string backup)
    {
        Dispatcher.Invoke(() =>
        {
            var providerName = CliRegistry.Get(provider).Name;
            var message = Loc.T("settings.ai.restored", ("provider", providerName), ("backup", backup));
            string title = Loc.T("settings.ai.restoredTitle");
            var current = session.Current;
            if (!current.Cancellable)
                MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
            else if (MessageBox.Show(this, message + "\n\n" + Loc.T("settings.ai.sendConfirm", ("provider", providerName)),
                title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                session.CancelCurrentOperation(current.OperationId);
        });
    }

    private CliSelection? DiscoverAgents()
    {
        if (!session.Current.Idle) return null;
        CliSelection selection;
        try
        {
            selection = preferences.Discover();
        }
        catch (Exception ex) when (ex is AppException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (SetAgentAvailability(false, new("settings.ai.unreadable")))
                MessageBox.Show(this, Loc.Text(AppMessage.FromException(ex)), Loc.T("settings.ai"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        bool available = selection.Available.Count > 0;
        return SetAgentAvailability(available, available ? selection.Notice :
            new AppMessage("desktop.banner.needCli", ("providers", string.Join(", ", CliRegistry.All.Select(cli => cli.Name)))))
            ? selection : null;
    }

    private bool SetAgentAvailability(bool available, AppMessage? notice)
    {
        try { session.SetAgentAvailability(available, notice); }
        catch (AppException ex) when (ex.Error.Code == "session.agentsBusy") { return false; }
        return true;
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        if (sender == BannerSettings)
        {
            if (editingSettings && SettingsArea.Sections.SelectedIndex == 1) SettingsArea.Sections.Focus();
            else OpenSettings(ai: true);
        }
        else if (editingSettings) CloseSettings();
        else OpenSettings(ai: false);
    }

    private void OpenSettings(bool ai)
    {
        editingSettings = true;
        ShowCentralArea();
        UpdateControls();
        SettingsArea.Open(ai);
    }

    private void CloseSettings()
    {
        if (!editingSettings) return;
        SettingsArea.Close();
        editingSettings = false;
        ShowCentralArea();
        UpdateControls();
        SettingsButton.Focus();
    }

    private void ShowCentralArea()
    {
        var settings = editingSettings ? Visibility.Visible : Visibility.Collapsed;
        var menu = !editingSettings && !editingCreator && rendered.Campaign is null ? Visibility.Visible : Visibility.Collapsed;
        var campaign = !editingSettings && !editingCreator && rendered.Campaign is not null ? Visibility.Visible : Visibility.Collapsed;
        SettingsArea.Visibility = settings;
        MenuArea.Visibility = menu;
        SessionArea.Visibility = campaign;
        CreatorArea.Visibility = !editingSettings && editingCreator ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DiscoverSettingsAgents()
    {
        if (!editingSettings || !session.Current.Idle) return;
        SettingsArea.SetAi(preferences, DiscoverAgents());
        Render();
    }

    private void SaveLanguage(string tag, CampaignLanguage? campaign) => Loc.Save(userDirectory, tag, campaign);

    private void LanguageChanged(object? sender, EventArgs e)
    {
        Language = XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag);
        session.SetLanguages(Loc.Language, Loc.PreferredCampaignLanguage);
        SettingsArea.RefreshLanguage();
        UpdatesPanel.RefreshLanguage();
        GameMaster.RefreshLanguage();
        Advisor.RefreshLanguage();
        Render();
        if (rendered.Campaign is { } campaign)
        {
            ShowCampaignTitle(campaign);
            ShowTurnHeader(campaign);
            ShowSceneHeader(campaign);
            if (string.IsNullOrWhiteSpace(campaign.Journal)) ShowEmptyJournal();
            CharacterSheet.RefreshLanguage(campaign);
        }
        ShowNotesStatus(rendered.Notes);
        ShowAgentBanner(rendered);
        SetStatus(displayedStatus);
        if (remote is not null) RemoteChanged();
    }

    private void RemoteAccessClick(object sender, RoutedEventArgs e)
    {
        if (closing || IsDeleteDialogOpen) return;
        try
        {
            if (remote is null)
            {
                remote = new RemoteAccess(session, userDirectory, Dispatcher);
                remote.Changed += RemoteChanged;
            }
            new RemoteAccessWindow(remote) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { SetStatus(AppMessage.Join(new AppMessage("desktop.remote.unavailable"), AppMessage.FromException(ex))); }
    }

    private void RemoteChanged()
    {
        RemoteAccessButton.Foreground = (Brush)FindResource(remote!.Running ? "Cool" : "Ink");
        RemoteAccessButton.ToolTip = remote.Status;
        System.Windows.Automation.AutomationProperties.SetHelpText(RemoteAccessButton, remote.Status);
    }

    private void CatalogSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Height < 425;
        CatalogHeader.Height = compact ? 48 : 102;
        CatalogTitle.FontSize = compact ? 30 : 44;
        EmptyLibraryIcon.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        foreach (var heading in new[] { NewHeading, LoadHeading })
        {
            heading.FontSize = compact || e.NewSize.Width < 850 ? 22 : 29;
            heading.Margin = new Thickness(0, 0, 0, compact ? 8 : 20);
            ((Grid)heading.Parent).Margin = compact ? new Thickness(14, 12, 14, 12) : new Thickness(24, 20, 24, 20);
        }
    }

    private void ShowSettings(GameCatalog catalog)
    {
        var previousSetting = (SettingsList.SelectedItem as SettingEntry)?.Id;
        var settings = catalog.Settings;
        SettingsList.ItemsSource = settings;
        SettingsList.SelectedItem = settings.FirstOrDefault(x => x.Id == previousSetting) ?? settings.FirstOrDefault();
        UpdateSetting();
    }

    private sealed class CampaignGroup : GroupDescription
    {
        public override object GroupNameFromItem(object item, int level, System.Globalization.CultureInfo culture)
        {
            var campaign = (CampaignEntry)item;
            return (campaign.SettingId, campaign.SettingTitle);
        }
    }

    private void ShowSaves(GameCatalog catalog, bool clearSelection)
    {
        var previousSave = (SavesList.SelectedItem as CampaignEntry)?.Selection;
        var saves = catalog.Campaigns.Select(info => info with { UpdatedAt = info.UpdatedAt.ToLocalTime() }).ToList();
        var view = new ListCollectionView(saves);
        view.GroupDescriptions.Add(new CampaignGroup());
        SavesList.ItemsSource = view;
        SavesList.SelectedItem = clearSelection ? null :
            saves.FirstOrDefault(x => x.Selection == previousSave) ?? saves.FirstOrDefault();
        NoSaves.Visibility = saves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SavesList.Visibility = saves.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) UpdateSetting();
    }

    private void UpdateSetting()
    {
        CreateButton.Content = Loc.T(Custom.IsChecked == true ? "pg.open" : "desktop.catalog.create");
        var setting = SettingsList.SelectedItem as SettingEntry;
        SettingDescription.Text = setting?.Description ?? Loc.T("desktop.catalog.noSettings", ("path", settingsRoot));
        SettingDescription.FlowDirection = NarrativeText.Direction(SettingDescription.Text);
        PresetName.Text = setting?.DefaultCharacter ?? "";
        PresetName.FlowDirection = NarrativeText.Direction(PresetName.Text);
        ShowNewCampaignLanguage();
        UpdateControls();
    }

    private void ShowNewCampaignLanguage()
    {
        var target = session.Current.CampaignLanguage;
        NewCampaignLanguage.Text = Loc.T("desktop.catalog.narrativeLanguage", ("language", NarrativePresentation.Name(target, Loc.Language)));
        TranslationWarning.Visibility = SettingsList.SelectedItem is SettingEntry { TranslationNeeded: true }
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateControls();
    }
    private void CharacterChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (!initialized) return;
        bool custom = Custom.IsChecked == true;
        PresetName.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        CreateButton.Content = Loc.T(custom ? "pg.open" : "desktop.catalog.create");
        UpdateControls();
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        if (SettingsList.SelectedItem is not SettingEntry setting) return;
        if (Custom.IsChecked == true)
        {
            var language = session.Current.CampaignLanguage;
            var result = await session.OpenCreatorAsync(setting.Id, rendered.OperationId);
            Render();
            if (result.Outcome == CommandOutcome.Completed && Equals(language, session.Current.CampaignLanguage) &&
                (SettingsList.SelectedItem as SettingEntry)?.Id == setting.Id)
            {
                editingCreator = true;
                CreatorArea.Open(session, setting.Id);
                ShowCentralArea();
            }
            else if (result.Message?.Code == "pg.cacheFailed")
            {
                CreateButton.Content = Loc.T("pg.retryCache");
                SetStatus(result.Message);
            }
        }
        else await session.CreateCampaignAsync(setting.Id, null, rendered.OperationId);
    }

    private async void LoadClick(object sender, RoutedEventArgs e) => await LoadSelectionAsync();
    private async void SaveDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && !IsDeleteButtonSource(source) &&
            ItemsControl.ContainerFromElement(SavesList, source) is ListBoxItem)
            await LoadSelectionAsync();
    }

    private async Task LoadSelectionAsync()
    {
        if (!IsDeleteDialogOpen && SavesList.SelectedItem is CampaignEntry selected)
            await session.LoadCampaignAsync(selected.Selection, rendered.OperationId);
    }

    private void ShowCampaign(SessionUpdate update, PlayingCampaign next, PlayingCampaign? previous, bool changing)
    {
        if (update.Changed(SessionField.SettingTitle) || update.Changed(SessionField.Number))
            ShowCampaignTitle(next);
        if (update.Changed(SessionField.CharacterName) || update.Changed(SessionField.SettingTitle))
        {
            CampaignHeader.Text = $"{next.CharacterName}  ·  {next.SettingTitle}";
            CampaignHeader.FlowDirection = NarrativeText.Direction(CampaignHeader.Text);
        }
        if (update.Changed(SessionField.Number) || update.Changed(SessionField.Turn))
            ShowTurnHeader(next);
        if (update.Changed(SessionField.Phase) || previous?.Scene != next.Scene)
            ShowSceneHeader(next);
        if (changing)
        {
            GameMaster.ClearSearch();
            Advisor.ClearSearch();
        }
        if (update.GameChat.Changed) GameMaster.ShowHistory(next.GameChat, update.GameChat.AppendFrom, changing);
        if (update.AdvisorChat.Changed) Advisor.ShowHistory(next.AdvisorChat, update.AdvisorChat.AppendFrom, changing);
        if (update.SectionsChanged || update.Changed(SessionField.CharacterName))
            CharacterSheet.Show(next, update, changing);
        if (update.Journal.Changed)
        {
            // The first entry replaces the empty journal's hint.
            if (update.Journal.AppendFrom is int from && !string.IsNullOrWhiteSpace(previous?.Journal))
                JournalText.AppendText(next.Journal[from..]);
            else if (string.IsNullOrWhiteSpace(next.Journal)) ShowEmptyJournal();
            else JournalText.Text = next.Journal;
            if (!string.IsNullOrWhiteSpace(next.Journal))
                JournalText.FlowDirection = NarrativeText.Direction(next.Journal);
        }
        GameNav.Visibility = Visibility.Visible;
        if (changing) SelectPage(showJournal: false);
    }

    private void ShowCampaignTitle(PlayingCampaign campaign) =>
        Title = Loc.T("desktop.campaign.title", ("title", campaign.SettingTitle), ("number", campaign.Number));

    private void ShowTurnHeader(PlayingCampaign campaign) =>
        TurnHeader.Text = Loc.T("desktop.campaign.turn", ("number", campaign.Number), ("turn", campaign.Turn));

    private void ShowSceneHeader(PlayingCampaign campaign)
    {
        SceneHeader.Text = campaign.Scene is { } scene
            ? Loc.T("desktop.campaign.scene", ("location", scene.LocationName), ("day", scene.Day),
                ("month", NarrativePresentation.Month(scene.Month, campaign.Gregorian, Loc.Culture)), ("year", scene.Year), ("time", scene.Time),
                ("temperature", scene.TemperatureC), ("weather", scene.Weather))
            : Loc.T(campaign.Phase switch
            {
                CampaignPhase.AwaitingAnswer => "desktop.campaign.awaitingAnswer",
                CampaignPhase.Character => "desktop.campaign.characterPending",
                _ => "desktop.campaign.openingPending"
            });
    }

    private void ShowEmptyJournal()
    {
        JournalText.Text = Loc.T("desktop.campaign.emptyJournal");
        JournalText.FlowDirection = NarrativeText.Direction(JournalText.Text);
    }

    private void PlayNavClick(object sender, RoutedEventArgs e)
    {
        CloseSettings();
        SelectPage(showJournal: false);
    }

    private void JournalNavClick(object sender, RoutedEventArgs e)
    {
        CloseSettings();
        SelectPage(showJournal: true);
    }

    private void SelectPage(bool showJournal)
    {
        JournalArea.Visibility = showJournal ? Visibility.Visible : Visibility.Collapsed;
        PlayArea.Visibility = showJournal ? Visibility.Collapsed : Visibility.Visible;
        var selected = (Brush)FindResource("Selected");
        var border = (Brush)FindResource("Cool");
        JournalNav.Background = showJournal ? selected : Brushes.Transparent;
        PlayNav.Background = showJournal ? Brushes.Transparent : selected;
        JournalNav.BorderBrush = showJournal ? border : Brushes.Transparent;
        PlayNav.BorderBrush = showJournal ? Brushes.Transparent : border;
    }

    private async void RetryClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is { } campaign) await session.RetryPreparationAsync(campaign.SessionId, rendered.OperationId);
    }

    private async void ClearAdvisorClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is not { } campaign) return;
        var result = await session.ClearAdvisorChatAsync(campaign.SessionId, rendered.OperationId);
        Render();
        if (result.Outcome == CommandOutcome.Completed && rendered.Campaign?.SessionId == campaign.SessionId)
        {
            Advisor.ClearSearch();
            if (CanFocusChat(Advisor)) Advisor.FocusDraft();
        }
    }

    private async Task SendAsync(ChatPanel panel)
    {
        if (rendered.Campaign is not { } campaign) return;
        var message = panel.Draft;
        var result = panel == GameMaster
            ? await session.ActAsync(campaign.SessionId, message, rendered.OperationId)
            : await session.AdviseAsync(campaign.SessionId, message, rendered.OperationId);
        Render();
        if (rendered.Campaign?.SessionId != campaign.SessionId) return;
        if (result.MessageRecorded && panel.Draft == message) panel.ClearDraft();
        if (CanFocusChat(panel)) panel.FocusDraft();
    }

    private bool CanFocusChat(ChatPanel panel) => !closing && rendered.Idle && panel.IsVisible && !NotesTab.IsSelected;

    private void DismissAgentNoticeClick(object sender, RoutedEventArgs e)
    {
        dismissedAgentNotice = rendered.AgentNotice;
        ShowAgentBanner(rendered);
    }

    private void ShowAgentBanner(GameSessionState state)
    {
        bool missing = !state.AgentsAvailable;
        bool retry = state.CanPrepare;
        if (!Equals(state.AgentNotice, dismissedAgentNotice)) dismissedAgentNotice = null;
        bool changed = !missing && state.Campaign is null && state.AgentNotice != null && dismissedAgentNotice == null;
        DismissAgentNotice.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        AgentBanner.Visibility = missing || retry || changed ? Visibility.Visible : Visibility.Collapsed;
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        BannerSettings.Visibility = missing || changed ? Visibility.Visible : Visibility.Collapsed;
        BannerTitle.Text = Loc.T(missing ? "desktop.banner.noCli" :
            retry ? "desktop.banner.preparation" :
            state.AgentNotice?.Code == "agents.initialSaveFailed" ? "desktop.banner.unsaved" : "desktop.banner.changed");
        BannerText.Text = retry
            ? Loc.Text(state.PreparationNotice ?? new AppMessage("desktop.banner.resume"))
            : Loc.Text(state.AgentNotice ?? new AppMessage("desktop.banner.openSettings"));
    }

    private void ShowStatus(GameSessionState state) =>
        SetStatus(state.CanPrepare && Equals(state.Status, state.PreparationNotice) ? null : state.Status);

    private void SetStatus(AppMessage? message)
    {
        displayedStatus = message;
        StatusText.Text = Loc.Text(message);
        StatusArea.Visibility = message is null && rendered.Idle
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateControls()
    {
        if (!initialized) return;
        MenuArea.IsEnabled = rendered.InMenu && !IsDeleteDialogOpen;
        RemoteAccessButton.IsEnabled = !closing && !rendered.Stopping && !IsDeleteDialogOpen;
        UpdatesPanel.IsEnabled = RemoteAccessButton.IsEnabled;
        if (remote is not null) remote.Server.Paused = closing || editingSettings || IsDeleteDialogOpen;
        SettingsButton.IsEnabled = !closing && !rendered.Stopping && !IsDeleteDialogOpen && !editingCreator;
        BannerSettings.IsEnabled = SettingsButton.IsEnabled && rendered.Idle;
        SettingsArea.AiSection.IsEnabled = SettingsArea.AiPane.IsEnabled = rendered.Idle;
        SessionArea.IsEnabled = GameNav.IsEnabled = !rendered.Stopping && rendered.Operation != GameOperation.Leave;
        MenuNav.IsEnabled = rendered.CanLeave;
        ModelCheckHint.Visibility = rendered.AgentsAvailable ? Visibility.Visible : Visibility.Collapsed;
        CreateButton.IsEnabled = (Custom.IsChecked == true ? rendered.InMenu : rendered.CanCreate) && SettingsList.SelectedItem is SettingEntry;
        LoadButton.IsEnabled = rendered.CanLoad && SavesList.SelectedItem is CampaignEntry;
        GameMaster.AllowSending(rendered.CanAct);
        Advisor.AllowSending(rendered.CanAdvise);
        Advisor.ClearChatButton.IsEnabled = rendered.CanClearAdvisor;
        BusyBar.Visibility = rendered.Idle ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = rendered.Cancellable ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = rendered.CanCancel;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => session.CancelCurrentOperation(rendered.OperationId);

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (canClose) return;
        e.Cancel = true;
        if (IsDeleteDialogOpen)
        {
            CancelDelete();
            return;
        }
        if (closing) return;
        if (editingCreator && !await CreatorArea.CloseAsync()) return;
        closing = true;
        UpdateControls();
        // Close must run after WPF has returned from the initial Closing event.
        await Task.Yield();
        var result = await session.ShutdownAsync();
        if (result.Outcome == CommandOutcome.Completed)
        {
            if (remote is not null)
            {
                remote.Changed -= RemoteChanged;
                try { await remote.DisposeAsync(); }
                catch (Exception ex) { MessageBox.Show(this, Loc.Text(AppMessage.FromException(ex)), Loc.T("desktop.remote.closing")); }
            }
            canClose = true;
            Close();
        }
        else
        {
            closing = false;
            Render();
            UpdateControls();
            if (result.Outcome == CommandOutcome.Cancelled) FocusNotes();
        }
    }
}
