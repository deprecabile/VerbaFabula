using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VerbaFabula.Core;
using VerbaFabula.Agents;

namespace VerbaFabula.Desktop;

public partial class MainWindow : Window
{
    private readonly CampaignStore store;
    private readonly GameEngine engine;
    private readonly AgentPreferencesStore preferences;
    private readonly string settingsRoot;
    private CancellationTokenSource? activeRequest;
    private CampaignView? campaign;
    private IDisposable? campaignSession;
    private bool deleting;
    private bool initialized;
    private bool closeWhenFinished;
    private string? notesPath;

    public MainWindow(string settingsRoot, CampaignStore store, GameEngine engine, AgentPreferencesStore preferences)
    {
        InitializeComponent();
        this.settingsRoot = settingsRoot;
        this.store = store;
        this.engine = engine;
        this.preferences = preferences;
        preferences.Restored += PreferencesRestored;
        engine.Progress += EngineProgress;
        GameMaster.Configure("Game Master", "Le tue azioni fanno avanzare la storia.",
            "La scena iniziale comparirà qui.", "Invia azione", "Azione per il Game Master");
        Advisor.Configure("Consulente", "Ragiona sugli indizi a tempo fermo.",
            "Puoi chiedere consiglio sugli eventi o sul tuo equipaggiamento.", "Chiedi consiglio", "Domanda per il Consulente");
        GameMaster.Submitted += async (_, _) => await SendAsync(GameMaster);
        Advisor.Submitted += async (_, _) => await SendAsync(Advisor);
        Advisor.ClearChatButton.Visibility = Visibility.Visible;
        Advisor.ClearChatButton.Click += ClearAdvisorClick;
        Notes.Changed += (_, _) => notesAutosave?.MarkChanged();
        Notes.EditorLostFocus += SavePendingNotes;
        Notes.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false) SavePendingNotes(Notes, EventArgs.Empty);
        };
        Deactivated += SavePendingNotes;
        initialized = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
    }

    private void WindowLoaded(object sender, RoutedEventArgs e) => OpenMenu();
    private async void MenuNavClick(object sender, RoutedEventArgs e) => await LeaveCampaignAsync();

    private void OpenMenu()
    {
        ReleaseSession();
        campaign = null;
        Notes.LoadDocument(null);
        GameMaster.ClearDraft();
        Advisor.ClearDraft();
        Title = "VerbaFabula";
        GameNav.Visibility = SessionArea.Visibility = Visibility.Collapsed;
        MenuArea.Visibility = Visibility.Visible;
        SetStatus(null);
        ScanCatalogs();
    }

    private void ReleaseSession()
    {
        notesAutosave?.Dispose();
        notesAutosave = null;
        campaignSession?.Dispose();
        campaignSession = null;
        notesPath = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        preferences.Restored -= PreferencesRestored;
        engine.Progress -= EngineProgress;
        ReleaseSession();
        base.OnClosed(e);
    }

    private void RefreshClick(object sender, RoutedEventArgs e) => ScanCatalogs();

    private void PreferencesRestored(CliProvider provider, string backup)
    {
        Dispatcher.Invoke(() =>
        {
            var message = $"Le impostazioni IA non erano valide. Ho ripristinato i valori predefiniti.\n" +
                $"CLI attiva: {provider}\nCopia delle impostazioni precedenti: {backup}";
            if (activeRequest is null)
                MessageBox.Show(this, message, "Impostazioni IA ripristinate", MessageBoxButton.OK, MessageBoxImage.Information);
            else if (MessageBox.Show(this, message + $"\n\nInviare la richiesta a {provider}?",
                "Impostazioni IA ripristinate", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                activeRequest.Cancel();
        });
    }

    private void AgentSettingsClick(object sender, RoutedEventArgs e)
    {
        if (activeRequest != null) return;
        try { new AgentSettingsWindow(preferences) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void ScanCatalogs()
    {
        var previousSetting = (SettingsList.SelectedItem as SettingInfo)?.Id;
        SetStatus(null);
        try
        {
            var settings = store.ListSettings(message => SetStatus(message));
            SettingsList.ItemsSource = settings;
            SettingsList.SelectedItem = settings.FirstOrDefault(x => x.Id == previousSetting) ?? settings.FirstOrDefault();
            UpdateSetting();
        }
        catch (Exception ex)
        {
            SettingsList.ItemsSource = null;
            UpdateSetting();
            SetStatus($"Impossibile leggere le ambientazioni. {ex.Message}");
        }
        try { ShowSaves(store.ListCampaigns(SetStatus)); }
        catch (Exception ex)
        {
            SavesList.ItemsSource = null;
            NoSaves.Visibility = Visibility.Collapsed;
            SetStatus($"Impossibile leggere le campagne salvate. {ex.Message}");
        }
        UpdateControls();
    }

    private void ShowSaves(IReadOnlyList<CampaignInfo> campaigns, bool clearSelection = false)
    {
        var previousSave = (SavesList.SelectedItem as CampaignInfo)?.Path;
        var saves = campaigns.Select(info => info with { UpdatedAt = info.UpdatedAt.ToLocalTime() }).ToList();
        var view = new ListCollectionView(saves);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CampaignInfo.SettingId)));
        SavesList.ItemsSource = view;
        SavesList.SelectedItem = clearSelection ? null :
            saves.FirstOrDefault(x => x.Path == previousSave) ?? saves.FirstOrDefault();
        NoSaves.Visibility = saves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SavesList.Visibility = saves.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) UpdateSetting();
    }

    private void UpdateSetting()
    {
        var setting = SettingsList.SelectedItem as SettingInfo;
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
        if (SettingsList.SelectedItem is not SettingInfo setting) return;
        string? character = Custom.IsChecked == true ? CharacterBox.Text : null;
        await RunGameRequestAsync("Preparazione della campagna e della scena iniziale…", ct =>
        {
            ct.ThrowIfCancellationRequested();
            var created = store.Create(setting, character, out campaignSession);
            return engine.PrepareAsync(created.Path, ct);
        });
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
        if (activeRequest is not null || SavesList.SelectedItem is not CampaignInfo selected) return;
        await RunGameRequestAsync("Caricamento della campagna…", ct =>
        {
            campaignSession = store.AcquireSession(selected);
            var saved = store.LoadView(selected.Path);
            ct.ThrowIfCancellationRequested();
            return saved.PendingWikiReview ? engine.PrepareAsync(selected.Path, ct) : Task.FromResult(saved);
        });
    }

    private void EngineProgress(string message, CampaignView? view)
    {
        Dispatcher.Invoke(() =>
        {
            if (activeRequest is null) return;
            SetStatus(message);
            if (view is null) return;
            if (notesPath != view.Info.Path) Notes.IsEnabled = false;
            ShowCampaign(view);
        });
    }

    private void ShowCampaign(CampaignView next)
    {
        var changing = campaign?.Info.Path != next.Info.Path;
        campaign = next;
        Title = $"{next.Info.SettingTitle} • Campagna {next.Info.Number} | VerbaFabula";
        CampaignHeader.Text = $"{next.Info.CharacterName}  ·  {next.Info.SettingTitle}";
        TurnHeader.Text = $"Campagna {next.Info.Number}  ·  Turno {next.Turn}";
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
        CharacterSheet.Show(next.Info.CharacterName, next.CharacterSections, changing);
        JournalText.Text = string.IsNullOrWhiteSpace(next.Journal) ? "Qui troverai le tue scoperte e le missioni emerse durante la storia." : next.Journal;
        MenuArea.Visibility = Visibility.Collapsed;
        GameNav.Visibility = SessionArea.Visibility = Visibility.Visible;
        if (changing) SelectPage(showJournal: false);
        UpdateControls();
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
        if (campaign is null) return;
        var path = campaign.Info.Path;
        await RunGameRequestAsync("Preparazione della scena…", ct => engine.PrepareAsync(path, ct));
    }

    private async void ClearAdvisorClick(object sender, RoutedEventArgs e)
    {
        if (activeRequest is not null || campaign is null) return;
        var path = campaign.Info.Path;
        await RunGameRequestAsync("Pulizia della chat del Consulente…",
            ct => Task.FromResult(store.ClearAdvisorChat(path, ct)));
        if (campaign.AdvisorChat.Count == 0)
        {
            Advisor.ClearSearch();
            if (CanFocusChat(Advisor)) Advisor.FocusDraft();
        }
    }

    private async Task SendAsync(ChatPanel panel)
    {
        if (activeRequest is not null || campaign is null || panel.Draft.Length == 0) return;
        bool gm = panel == GameMaster;
        var path = campaign.Info.Path;
        var message = panel.Draft;
        int previousLength = gm ? campaign.GameChat.Count : campaign.AdvisorChat.Count;
        await RunGameRequestAsync(gm ? "Il Game Master sta risolvendo la tua azione…" : "Il Consulente sta rispondendo…",
            ct => gm ? engine.ActAsync(path, message, ct) : engine.AdviseAsync(path, message, ct));
        if (campaign is not null)
        {
            var chat = gm ? campaign.GameChat : campaign.AdvisorChat;
            if (chat.Skip(previousLength).Any(line => line.Speaker == "Giocatore" && line.Text == message))
                panel.ClearDraft();
            if (CanFocusChat(panel)) panel.FocusDraft();
        }
    }

    private async Task RunGameRequestAsync(string activity, Func<CancellationToken, Task<CampaignView>> run)
    {
        if (activeRequest is not null || leavingCampaign || deleting || IsDeleteDialogOpen) return;
        using var request = new CancellationTokenSource();
        activeRequest = request;
        UpdateControls();
        SetStatus(activity);
        try
        {
            // Store operations are synchronous. Disk and CLI activity both stay off the UI thread.
            var result = await Task.Run(() => run(request.Token));
            if (notesPath != result.Info.Path)
            {
                await OpenNotesAsync(result.Info.Path, CancellationToken.None);
                notesPath = result.Info.Path;
            }
            ShowCampaign(result);
            SetStatus(result.Notice ?? (result.NeedsPreparation ? "La preparazione della campagna è in sospeso." : null));
        }
        catch (Exception ex)
        {
            var message = ex is OperationCanceledException ? "Operazione annullata." : ex.Message;
            if (campaign is not null)
            {
                try { ShowCampaign(store.LoadView(campaign.Info.Path)); }
                catch (Exception reloadError) { message += $" Impossibile rileggere il salvataggio. {reloadError.Message}"; }
            }
            else
            {
                ReleaseSession();
                ScanCatalogs();
            }
            SetStatus(message);
        }
        finally
        {
            activeRequest = null;
            UpdateControls();
            if (closeWhenFinished) Close();
        }
    }

    private void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusArea.Visibility = string.IsNullOrWhiteSpace(text) && activeRequest is null && campaign?.NeedsPreparation != true
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateControls()
    {
        if (!initialized) return;
        var idle = activeRequest is null && !leavingCampaign && !deleting && !IsDeleteDialogOpen;
        MenuArea.IsEnabled = MenuNav.IsEnabled = AgentSettingsButton.IsEnabled = idle;
        CreateButton.IsEnabled = SettingsList.SelectedItem is SettingInfo
            && (Custom.IsChecked != true || !string.IsNullOrWhiteSpace(CharacterBox.Text));
        LoadButton.IsEnabled = SavesList.SelectedItem is CampaignInfo;
        GameMaster.AllowSending(idle && campaign is { NeedsPreparation: false });
        Advisor.AllowSending(idle && campaign is { Phase: CampaignPhase.Playing });
        Advisor.ClearChatButton.IsEnabled = idle && campaign is { AdvisorChat.Count: > 0 };
        RetryButton.Visibility = idle && campaign is { NeedsPreparation: true } ? Visibility.Visible : Visibility.Collapsed;
        BusyBar.Visibility = activeRequest is not null || deleting ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = activeRequest is null ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.IsEnabled = activeRequest?.IsCancellationRequested == false;
        SetStatus(StatusText.Text);
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        activeRequest?.Cancel();
        CancelButton.IsEnabled = false;
        SetStatus("Annullamento in corso…");
    }

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (IsDeleteDialogOpen)
        {
            e.Cancel = true;
            CancelDelete();
            return;
        }
        if (deleting || leavingCampaign)
        {
            e.Cancel = true;
            closeWhenFinished = true;
            return;
        }
        if (activeRequest is null)
        {
            if (notesAutosave?.HasPendingChanges != true) return;
            e.Cancel = true;
            closeWhenFinished = true;
            await LeaveCampaignAsync();
            return;
        }
        e.Cancel = true;
        closeWhenFinished = true;
        activeRequest.Cancel();
        SetStatus("Chiusura della campagna in corso…");
    }
}
