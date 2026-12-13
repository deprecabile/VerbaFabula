using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VerbaFabula.Core;
using VerbaFabula.Application;
using VerbaFabula.Agents;

namespace VerbaFabula.Desktop;

public partial class MainWindow : Window
{
    private readonly IGameSessionHost session;
    private readonly AgentPreferencesStore preferences;
    private readonly string settingsRoot;
    private readonly string? userDirectory;
    private RemoteAccess? remote;
    private bool editingSettings;
    private string? dismissedAgentNotice;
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
        this.userDirectory = userDirectory;
        this.session = session;
        this.preferences = preferences;
        preferences.Restored += PreferencesRestored;
        GameMaster.Configure("Game Master", "Le tue azioni fanno avanzare la storia.",
            "La scena iniziale comparirà qui.", "Invia azione", "Azione per il Game Master");
        Advisor.Configure("Consulente", "Ragiona sugli indizi a tempo fermo.",
            "Puoi chiedere consiglio sugli eventi o sul tuo equipaggiamento.", "Chiedi consiglio", "Domanda per il Consulente");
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
        if (update.SettingsChanged) ShowSettings(next.Catalog);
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
            GameNav.Visibility = SessionArea.Visibility = Visibility.Collapsed;
            MenuArea.Visibility = Visibility.Visible;
        }
        ShowAgentBanner(next);
        SetStatus(next.CanPrepare && next.Status == next.PreparationNotice ? null : next.Status);
        UpdateControls();
    }

    private async void MenuNavClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is not { } campaign) return;
        var result = await session.LeaveCampaignAsync(campaign.SessionId, rendered.OperationId);
        Render();
        if (result.Outcome == CommandOutcome.Cancelled) FocusNotes();
    }

    protected override void OnClosed(EventArgs e)
    {
        preferences.Restored -= PreferencesRestored;
        session.StateChanged -= SessionStateChanged;
        base.OnClosed(e);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await session.RefreshCatalogAsync(rendered.OperationId);

    private void PreferencesRestored(CliProvider provider, string backup)
    {
        Dispatcher.Invoke(() =>
        {
            var providerName = CliRegistry.Get(provider).Name;
            var message = $"Le impostazioni IA non erano valide. Ho ripristinato i valori predefiniti.\n" +
                $"CLI attiva: {providerName}\nCopia delle impostazioni precedenti: {backup}";
            var current = session.Current;
            if (!current.Cancellable)
                MessageBox.Show(this, message, "Impostazioni IA ripristinate", MessageBoxButton.OK, MessageBoxImage.Information);
            else if (MessageBox.Show(this, message + $"\n\nInviare la richiesta a {providerName}?",
                "Impostazioni IA ripristinate", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                session.CancelCurrentOperation(current.OperationId);
        });
    }

    private CliSelection? DiscoverAgents()
    {
        try
        {
            var selection = preferences.Discover();
            bool available = selection.Available.Count > 0;
            session.SetAgentAvailability(available, available ? selection.Notice :
                $"VerbaFabula ha bisogno di una CLI IA per funzionare. Installa {CliRegistry.Names} oppure verifica il PATH di Windows.");
            return selection;
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            session.SetAgentAvailability(false, "Impossibile leggere le impostazioni IA. Controlla la configurazione sul PC.");
            MessageBox.Show(this, ex.Message, "Impostazioni IA", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private void AgentSettingsClick(object sender, RoutedEventArgs e)
    {
        editingSettings = true;
        UpdateControls();
        try
        {
            if (session.Current.Idle && DiscoverAgents() is { } selection)
            {
                Render();
                if (new AgentSettingsWindow(preferences, selection) { Owner = this }.ShowDialog() == true)
                    session.SetAgentAvailability(true);
            }
        }
        catch (Exception ex) { SetStatus(ex.Message); }
        finally
        {
            editingSettings = false;
            Render();
            UpdateControls();
        }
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
        catch (Exception ex) { SetStatus($"Accesso remoto non disponibile. {ex.Message}"); }
    }

    private void RemoteChanged()
    {
        RemoteAccessButton.Foreground = (Brush)FindResource(remote!.Running ? "Cool" : "Ink");
        RemoteAccessButton.ToolTip = remote.Status;
        System.Windows.Automation.AutomationProperties.SetHelpText(RemoteAccessButton, remote.Status);
    }

    private void ShowSettings(GameCatalog catalog)
    {
        var previousSetting = (SettingsList.SelectedItem as SettingEntry)?.Id;
        SettingsList.ItemsSource = catalog.Settings;
        SettingsList.SelectedItem = catalog.Settings.FirstOrDefault(x => x.Id == previousSetting) ?? catalog.Settings.FirstOrDefault();
        UpdateSetting();
    }

    private void ShowSaves(GameCatalog catalog, bool clearSelection)
    {
        var previousSave = (SavesList.SelectedItem as CampaignEntry)?.Selection;
        var saves = catalog.Campaigns.Select(info => info with { UpdatedAt = info.UpdatedAt.ToLocalTime() }).ToList();
        var view = new ListCollectionView(saves);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CampaignEntry.SettingId)));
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
        var setting = SettingsList.SelectedItem as SettingEntry;
        SettingDescription.Text = setting?.Description ?? $"Nessuna ambientazione disponibile. Aggiungi un pacchetto in {settingsRoot} e aggiorna l’elenco.";
        PresetName.Text = setting?.DefaultCharacter ?? "";
        UpdateControls();
    }

    private void SaveChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateControls();
    }
    private void CharacterTextChanged(object sender, TextChangedEventArgs e) => UpdateControls();

    private void CharacterChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (!initialized) return;
        bool custom = Custom.IsChecked == true;
        CharacterBox.Visibility = CharacterHint.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        PresetName.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        if (custom) CharacterBox.Focus();
        UpdateControls();
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        if (SettingsList.SelectedItem is not SettingEntry setting) return;
        string? character = Custom.IsChecked == true ? CharacterBox.Text : null;
        await session.CreateCampaignAsync(setting.Id, character, rendered.OperationId);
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
            Title = $"{next.SettingTitle} • Campagna {next.Number} | VerbaFabula";
        if (update.Changed(SessionField.CharacterName) || update.Changed(SessionField.SettingTitle))
            CampaignHeader.Text = $"{next.CharacterName}  ·  {next.SettingTitle}";
        if (update.Changed(SessionField.Number) || update.Changed(SessionField.Turn))
            TurnHeader.Text = $"Campagna {next.Number}  ·  Turno {next.Turn}";
        if (update.Changed(SessionField.Phase) || previous?.Scene != next.Scene)
            SceneHeader.Text = next.Scene is { } scene
                ? $"{scene.LocationName} · {scene.Day} {scene.Month} {scene.Year}, {scene.Time} · {scene.TemperatureC}°C {scene.Weather}"
                : next.Phase == CampaignPhase.AwaitingAnswer ? "Il Game Master attende un chiarimento sul personaggio."
                : next.Phase == CampaignPhase.Character ? "Personaggio da completare."
                : "Scena iniziale da completare.";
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
            else
                JournalText.Text = string.IsNullOrWhiteSpace(next.Journal)
                    ? "Qui troverai le tue scoperte e le missioni emerse durante la storia." : next.Journal;
        }
        MenuArea.Visibility = Visibility.Collapsed;
        GameNav.Visibility = SessionArea.Visibility = Visibility.Visible;
        if (changing) SelectPage(showJournal: false);
    }

    private void PlayNavClick(object sender, RoutedEventArgs e) => SelectPage(showJournal: false);
    private void JournalNavClick(object sender, RoutedEventArgs e) => SelectPage(showJournal: true);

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
        if (state.AgentNotice != dismissedAgentNotice) dismissedAgentNotice = null;
        bool changed = !missing && state.Campaign is null && state.AgentNotice != null && dismissedAgentNotice == null;
        DismissAgentNotice.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        AgentBanner.Visibility = missing || retry || changed ? Visibility.Visible : Visibility.Collapsed;
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        BannerSettings.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
        BannerTitle.Text = missing ? "Nessuna CLI IA disponibile" :
            retry ? "Preparazione interrotta" : "CLI attiva modificata";
        BannerText.Text = retry ? state.PreparationNotice ?? "Riprendi la preparazione dallo stato salvato." :
            state.AgentNotice ?? "Apri Impostazioni IA per verificare le CLI disponibili.";
    }

    private void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusArea.Visibility = string.IsNullOrWhiteSpace(text) && rendered.Idle
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateControls()
    {
        if (!initialized) return;
        MenuArea.IsEnabled = rendered.InMenu && !IsDeleteDialogOpen;
        RemoteAccessButton.IsEnabled = !closing && !rendered.Stopping && !IsDeleteDialogOpen;
        if (remote is not null) remote.Server.Paused = closing || editingSettings || IsDeleteDialogOpen;
        BannerSettings.IsEnabled = AgentSettingsButton.IsEnabled = rendered.Idle && !IsDeleteDialogOpen;
        SessionArea.IsEnabled = GameNav.IsEnabled = !rendered.Stopping && rendered.Operation != GameOperation.Leave;
        MenuNav.IsEnabled = rendered.CanLeave;
        CreateButton.IsEnabled = rendered.CanCreate && SettingsList.SelectedItem is SettingEntry
            && (Custom.IsChecked != true || !string.IsNullOrWhiteSpace(CharacterBox.Text));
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
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Chiusura accesso remoto"); }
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
