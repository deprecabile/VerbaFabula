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
    private readonly IGameSession session;
    private readonly AgentPreferencesStore preferences;
    private readonly string settingsRoot;
    private GameSessionState rendered = new();
    private bool initialized;
    private bool closing;
    private bool canClose;

    public MainWindow(string settingsRoot, IGameSession session, AgentPreferencesStore preferences)
    {
        InitializeComponent();
        this.settingsRoot = settingsRoot;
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
        Render(session.Current);
        if (rendered.InMenu) await session.RefreshCatalogAsync();
    }

    private void SessionStateChanged(GameSessionState state) => Dispatcher.InvokeAsync(() => Render(state));

    private void Render(GameSessionState next)
    {
        if (canClose || next.Version <= rendered.Version) return;
        var previous = rendered;
        rendered = next;
        if (previous.Catalog != next.Catalog) ShowCatalog(next.Catalog, next.Operation == GameOperation.Delete);
        if (previous.Campaign?.SessionId != next.Campaign?.SessionId)
        {
            ResetNotes();
            GameMaster.ClearDraft();
            Advisor.ClearDraft();
            SideTabs.SelectedIndex = 0;
        }
        if (next.Campaign is { } campaign)
        {
            if (previous.Campaign != campaign)
                ShowCampaign(campaign, previous.Campaign?.SessionId != campaign.SessionId);
            if (Notes.IsVisible && access == NotesAccess.ReadOnly && next.Notes is { } notes &&
                (previous.Notes?.Revision != notes.Revision || !notes.InUse))
                _ = OpenNotesAsync();
            ShowNotesStatus(next.Notes);
        }
        else
        {
            Title = "VerbaFabula";
            GameNav.Visibility = SessionArea.Visibility = Visibility.Collapsed;
            MenuArea.Visibility = Visibility.Visible;
        }
        SetStatus(next.Status);
        UpdateControls();
    }

    private async void MenuNavClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is not { } campaign) return;
        var result = await session.LeaveCampaignAsync(campaign.SessionId);
        Render(session.Current);
        if (result.Outcome == CommandOutcome.Cancelled) FocusNotes();
    }

    protected override void OnClosed(EventArgs e)
    {
        preferences.Restored -= PreferencesRestored;
        session.StateChanged -= SessionStateChanged;
        base.OnClosed(e);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await session.RefreshCatalogAsync();

    private void PreferencesRestored(CliProvider provider, string backup)
    {
        Dispatcher.Invoke(() =>
        {
            var message = $"Le impostazioni IA non erano valide. Ho ripristinato i valori predefiniti.\n" +
                $"CLI attiva: {provider}\nCopia delle impostazioni precedenti: {backup}";
            var current = session.Current;
            if (!current.Cancellable)
                MessageBox.Show(this, message, "Impostazioni IA ripristinate", MessageBoxButton.OK, MessageBoxImage.Information);
            else if (MessageBox.Show(this, message + $"\n\nInviare la richiesta a {provider}?",
                "Impostazioni IA ripristinate", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                session.CancelCurrentOperation(current.OperationId);
        });
    }

    private void AgentSettingsClick(object sender, RoutedEventArgs e)
    {
        if (!session.Current.Idle) return;
        try { new AgentSettingsWindow(preferences) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void ShowCatalog(GameCatalog catalog, bool clearSelection)
    {
        var previousSetting = (SettingsList.SelectedItem as SettingEntry)?.Id;
        SettingsList.ItemsSource = catalog.Settings;
        SettingsList.SelectedItem = catalog.Settings.FirstOrDefault(x => x.Id == previousSetting) ?? catalog.Settings.FirstOrDefault();
        UpdateSetting();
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
        await session.CreateCampaignAsync(setting.Id, character);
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
            await session.LoadCampaignAsync(selected.Selection);
    }

    private void ShowCampaign(PlayingCampaign next, bool changing)
    {
        Title = $"{next.SettingTitle} • Campagna {next.Number} | VerbaFabula";
        CampaignHeader.Text = $"{next.CharacterName}  ·  {next.SettingTitle}";
        TurnHeader.Text = $"Campagna {next.Number}  ·  Turno {next.Turn}";
        SceneHeader.Text = next.Scene is { } scene
            ? $"{scene.LocationName} · {scene.Day} {scene.Month} {scene.Year}, {scene.Time} · {scene.TemperatureC}°C {scene.Weather}"
            : next.Phase == CampaignPhase.AwaitingAnswer ? "Il Game Master attende un chiarimento sul personaggio."
            : next.Phase == CampaignPhase.Character ? "Il Game Master sta preparando il personaggio."
            : "La scena iniziale è in preparazione.";
        if (changing)
        {
            GameMaster.ClearSearch();
            Advisor.ClearSearch();
        }
        GameMaster.ShowHistory(next.GameChat);
        Advisor.ShowHistory(next.AdvisorChat);
        CharacterSheet.Show(next.CharacterName, next.CharacterSections, changing);
        JournalText.Text = string.IsNullOrWhiteSpace(next.Journal) ? "Qui troverai le tue scoperte e le missioni emerse durante la storia." : next.Journal;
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
        if (rendered.Campaign is { } campaign) await session.RetryPreparationAsync(campaign.SessionId);
    }

    private async void ClearAdvisorClick(object sender, RoutedEventArgs e)
    {
        if (rendered.Campaign is not { } campaign) return;
        var result = await session.ClearAdvisorChatAsync(campaign.SessionId);
        Render(session.Current);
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
            ? await session.ActAsync(campaign.SessionId, message)
            : await session.AdviseAsync(campaign.SessionId, message);
        Render(session.Current);
        if (rendered.Campaign?.SessionId != campaign.SessionId) return;
        if (result.MessageRecorded && panel.Draft == message) panel.ClearDraft();
        if (CanFocusChat(panel)) panel.FocusDraft();
    }

    private bool CanFocusChat(ChatPanel panel) => !closing && rendered.Idle && panel.IsVisible && !NotesTab.IsSelected;

    private void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusArea.Visibility = string.IsNullOrWhiteSpace(text) && rendered.Idle && !rendered.CanPrepare
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateControls()
    {
        if (!initialized) return;
        MenuArea.IsEnabled = rendered.InMenu && !IsDeleteDialogOpen;
        AgentSettingsButton.IsEnabled = rendered.Idle && !IsDeleteDialogOpen;
        SessionArea.IsEnabled = GameNav.IsEnabled = !rendered.Stopping && rendered.Operation != GameOperation.Leave;
        MenuNav.IsEnabled = rendered.CanLeave;
        CreateButton.IsEnabled = rendered.CanCreate && SettingsList.SelectedItem is SettingEntry
            && (Custom.IsChecked != true || !string.IsNullOrWhiteSpace(CharacterBox.Text));
        LoadButton.IsEnabled = rendered.CanLoad && SavesList.SelectedItem is CampaignEntry;
        GameMaster.AllowSending(rendered.CanAct);
        Advisor.AllowSending(rendered.CanAdvise);
        Advisor.ClearChatButton.IsEnabled = rendered.CanClearAdvisor;
        RetryButton.Visibility = rendered.CanPrepare ? Visibility.Visible : Visibility.Collapsed;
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
        // Close must run after WPF has returned from the initial Closing event.
        await Task.Yield();
        var result = await session.ShutdownAsync();
        canClose = result.Outcome == CommandOutcome.Completed;
        if (canClose) Close();
        else
        {
            closing = false;
            Render(session.Current);
            if (result.Outcome == CommandOutcome.Cancelled) FocusNotes();
        }
    }
}
