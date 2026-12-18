using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using VerbaFabula.Agents;
using VerbaFabula.Core;
using VerbaFabula.Localization;

namespace VerbaFabula.Desktop;

public partial class SettingsPanel : UserControl
{
    private sealed record LanguageOption(string Tag, string Name);
    private sealed record CampaignLanguageOption(string Tag, string Name, string NativeName, string Label);
    private sealed record ModelOption(CliModelChoice Choice, string Name);
    private sealed record EffortOption(string? Id, string Name);
    private sealed record Row(AgentRole Role, string Label, string ToolTipKey, TextBlock Title, ComboBox Model, ComboBox Effort);
    private readonly List<Row> rows = [];
    private AgentPreferencesStore? store;
    private AgentPreferences? draft;
    private CancellationTokenSource? loading;
    private bool populating;
    private bool selectingProvider;
    private bool aiLoaded;
    private AppMessage? notice;
    private AppMessage? modelStatus;
    private IReadOnlyList<CliModel> catalog = [];
    private CampaignLanguageOption[] campaignLanguages = [];
    private string? selectedCampaignTag;

    internal event Action? OpenAi;
    internal event Action? CloseRequested;
    internal event Action<string, CampaignLanguage?>? LanguageSaved;
    internal event Action? AiSaved;

    public SettingsPanel()
    {
        InitializeComponent();
        LanguageChoice.SelectionChanged += (_, _) => LanguageStatus.Text = "";
        LanguageChoice.ItemsSource = Loc.Languages.Select(tag =>
        {
            var culture = CultureInfo.GetCultureInfo(LanguageCode.Locale(tag));
            return new LanguageOption(tag, culture.TextInfo.ToTitleCase(culture.NativeName));
        }).ToArray();
        foreach (var (role, label, toolTipKey) in new[]
        {
            (AgentRole.GameMaster, "speaker.gm", "settings.ai.tooltip.gm"),
            (AgentRole.Advisor, "speaker.advisor", "settings.ai.tooltip.advisor"),
            (AgentRole.Author, "settings.ai.author", "settings.ai.tooltip.author"),
            (AgentRole.WikiCurator, "settings.ai.curator", "settings.ai.tooltip.curator"),
            (AgentRole.Translator, "settings.ai.translator", "settings.ai.tooltip.translator"),
            (AgentRole.PgCreator, "pg.role", "pg.roleHint")
        })
        {
            var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            ToolTipService.SetShowOnDisabled(title, true);
            var row = new Row(role, label, toolTipKey, title, Selector(), Selector());
            rows.Add(row);
            void Place(UIElement control, int column)
            {
                Grid.SetRow(control, rows.Count);
                Grid.SetColumn(control, column);
                RolesGrid.Children.Add(control);
            }
            Place(title, 0);
            Place(row.Model, 1);
            Place(row.Effort, 2);
            row.Model.SelectionChanged += (_, _) => ModelChanged(row);
            row.Effort.SelectionChanged += (_, _) => StoreRow(row);
        }
        RefreshLanguage();
    }

    internal void Open(bool ai)
    {
        if (Sections.SelectedIndex == -1)
        {
            LanguageChoice.SelectedValue = Loc.Language;
            ShowCampaignLanguagePreference();
            LanguageStatus.Text = "";
        }
        Sections.SelectedIndex = ai ? 1 : 0;
        Sections.Focus();
    }

    internal void Close()
    {
        loading?.Cancel();
        aiLoaded = false;
        Sections.SelectedIndex = -1;
    }

    internal void SetAi(AgentPreferencesStore preferences, CliSelection? selection, bool loadModels = true)
    {
        loading?.Cancel();
        aiLoaded = true;
        store = preferences;
        draft = selection?.Preferences;
        notice = selection?.Notice;
        catalog = [];
        CatalogSource.Visibility = Visibility.Collapsed;
        modelStatus = selection is null ? new("settings.ai.unreadable") : null;
        bool available = selection is { Available.Count: > 0 };
        ProviderControls.Visibility = RolesGrid.Visibility = SaveAi.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        NoProviders.Visibility = selection is { Available.Count: 0 } ? Visibility.Visible : Visibility.Collapsed;
        SupportedProviders.Text = string.Join(Environment.NewLine, CliRegistry.All.Select(c => $"•  {c.Name} ({c.Executable})"));
        selectingProvider = true;
        try
        {
            Provider.ItemsSource = selection?.Available;
            Provider.SelectedValue = available ? draft?.Active : null;
        }
        finally { selectingProvider = false; }
        RefreshLanguage();
        if (available && loadModels) _ = RefreshAsync();
    }

    internal void RefreshLanguage()
    {
        SelectionNotice.Text = Loc.Text(notice);
        SelectionNotice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = Loc.Text(modelStatus);
        foreach (var row in rows)
        {
            string label = Loc.T(row.Label);
            string hint = Loc.T(row.ToolTipKey);
            row.Title.Text = label;
            row.Title.ToolTip = new TextBlock
            {
                Text = hint,
                MaxWidth = 360,
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetHelpText(row.Title, hint);
            AutomationProperties.SetHelpText(row.Model, hint);
            AutomationProperties.SetHelpText(row.Effort, hint);
            AutomationProperties.SetName(row.Model, Loc.T("settings.ai.roleModel", ("role", label)));
            AutomationProperties.SetName(row.Effort, Loc.T("settings.ai.roleReasoning", ("role", label)));
        }
        if (draft is not null && Provider.SelectedValue is CliProvider active) PopulateAll(active);
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = Sections.SelectedIndex;
        LanguagePane.Visibility = index != 1 ? Visibility.Visible : Visibility.Collapsed;
        AiPane.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 1 && !aiLoaded) OpenAi?.Invoke();
    }

    private void BackClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void SaveLanguageClick(object sender, RoutedEventArgs e)
    {
        if (LanguageChoice.SelectedValue is not string tag) return;
        if (CampaignLanguageChoice.SelectedValue is not string campaignTag)
        {
            LanguageStatus.Text = Loc.T("settings.campaignLanguage.choose");
            CampaignLanguageChoice.Focus();
            return;
        }
        CampaignLanguage? campaign = campaignTag switch
        {
            "" => null,
            "und" => new("und", CustomLanguage.Text.Trim()),
            _ => new(campaignTag)
        };
        if (campaign is { IsValid: false })
        {
            LanguageStatus.Text = Loc.T("settings.campaignLanguage.invalid");
            CustomLanguage.Focus();
            return;
        }
        try
        {
            LanguageSaved?.Invoke(tag, campaign);
            ShowCampaignLanguagePreference();
            LanguageStatus.Text = Loc.T("settings.language.saved");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LanguageStatus.Text = Loc.T("settings.language.failed");
        }
    }

    private void ShowCampaignLanguagePreference()
    {
        var saved = Loc.PreferredCampaignLanguage;
        var codes = NarrativePresentation.Codes.Where(code => code != "und");
        if (saved is { Code: not "und" }) codes = codes.Append(saved.Code).Distinct(StringComparer.OrdinalIgnoreCase);
        campaignLanguages = codes.Select(code =>
        {
            var name = NarrativePresentation.Name(new(code), Loc.Language);
            var native = NarrativePresentation.NativeName(code);
            var label = string.Equals(name, native, StringComparison.OrdinalIgnoreCase)
                ? name : $"{name} · {native}";
            return new CampaignLanguageOption(code, name, native, label);
        }).OrderBy(choice => choice.Name, StringComparer.Create(Loc.Culture, true)).ToArray();
        CampaignLanguageSearch.Clear();
        FilterCampaignLanguages(saved?.Code ?? "");
        CustomLanguage.Text = saved?.Name ?? "";
    }

    private void FilterCampaignLanguages(string? selectedTag)
    {
        var query = CampaignLanguageSearch.Text.Trim();
        var tagQuery = LanguageCode.Normalize(query);
        var compare = Loc.Culture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var matches = query.Length == 0 ? campaignLanguages : campaignLanguages.Where(option =>
            option.Tag.Contains(tagQuery, StringComparison.OrdinalIgnoreCase) ||
            compare.IndexOf(option.Name, query, options) >= 0 ||
            compare.IndexOf(option.NativeName, query, options) >= 0);
        var follow = Loc.T("settings.campaignLanguage.follow");
        var custom = Loc.T("settings.campaignLanguage.custom");
        CampaignLanguageChoice.ItemsSource = new[] { new CampaignLanguageOption("", follow, "", follow) }
            .Concat(matches).Append(new("und", custom, "", custom)).ToArray();
        selectedCampaignTag = campaignLanguages.FirstOrDefault(option =>
            string.Equals(option.Tag, selectedTag, StringComparison.OrdinalIgnoreCase))?.Tag ?? selectedTag;
        CampaignLanguageChoice.SelectedValue = selectedCampaignTag;
    }

    private void CampaignLanguageSearchChanged(object sender, TextChangedEventArgs e)
    {
        CampaignLanguageSearch.FlowDirection = NarrativeText.Direction(CampaignLanguageSearch.Text);
        FilterCampaignLanguages(selectedCampaignTag);
    }

    private void CampaignLanguageSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down) return;
        CampaignLanguageChoice.Focus();
        CampaignLanguageChoice.IsDropDownOpen = true;
        e.Handled = true;
    }

    private void CampaignLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CampaignLanguageChoice.SelectedValue is string tag) selectedCampaignTag = tag;
        LanguageStatus.Text = "";
        if (CustomLanguagePane is not null)
            CustomLanguagePane.Visibility = Equals(CampaignLanguageChoice.SelectedValue, "und") ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomLanguageChanged(object sender, TextChangedEventArgs e)
    {
        LanguageStatus.Text = "";
        CustomLanguage.FlowDirection = NarrativeText.Direction(CustomLanguage.Text);
    }

    private static ComboBox Selector() => new()
    {
        Margin = new Thickness(0, 5, 6, 5), DisplayMemberPath = "Name"
    };

    private async void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!selectingProvider) await RefreshAsync();
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (store is null || draft is null || Provider.SelectedValue is not CliProvider provider) return;
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        catalog = [];
        SetStatus(new("settings.ai.loading"));
        RolesGrid.IsEnabled = false;
        PopulateAll(provider);
        try
        {
            var models = await store.ReadModelsAsync(provider, request.Token);
            if (request.IsCancellationRequested) return;
            catalog = models;
            PopulateAll(provider);
            SetStatus(null);
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
                SetStatus(AppMessage.Join(new AppMessage("settings.ai.modelsFailed"), AppMessage.FromException(ex)));
        }
        finally
        {
            if (loading == request)
            {
                loading = null;
                RolesGrid.IsEnabled = true;
            }
        }
    }

    private void SetStatus(AppMessage? message)
    {
        modelStatus = message;
        Status.Text = Loc.Text(message);
    }

    private void UpdateCatalogNotice(CliProvider provider, CliProfile profile)
    {
        CatalogSource.Visibility = catalog.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CatalogSource.Text = profile.Roles.Values.Any(o => ModelSelection.IsUnavailable(o, catalog))
            ? Loc.T("agents.modelUnavailable", ("provider", CliRegistry.Get(provider).Name))
            : Loc.T("settings.ai.catalogCli");
    }

    private void PopulateAll(CliProvider provider)
    {
        if (draft is null) return;
        var profile = draft.Profile(provider);
        UpdateCatalogNotice(provider, profile);
        populating = true;
        try
        {
            foreach (var row in rows)
            {
                var saved = profile.Roles[row.Role];
                var choices = ModelSelection.Models(catalog, saved.Model)
                    .Select(choice => new ModelOption(choice, ModelLabel(choice))).ToArray();
                row.Model.ItemsSource = choices;
                row.Model.SelectedItem = choices.First(m => m.Choice.Id == saved.Model);
                SetEfforts(row, saved.ReasoningEffort);
            }
        }
        finally { populating = false; }
    }

    private string ModelLabel(CliModelChoice choice) => choice.Model switch
    {
        { Kind: CliModelKind.Alias } model => Loc.T("settings.ai.modelAlias", ("value", model.Name)),
        { Kind: CliModelKind.Version } model => Loc.T("settings.ai.modelVersion", ("value", model.Name)),
        { } model => model.Name,
        _ when choice.Id is { } id => ConfiguredLabel(id, catalog.Count > 0),
        _ => Loc.T("settings.ai.default")
    };

    private static string ConfiguredLabel(string value, bool unavailable) =>
        Loc.T(unavailable ? "settings.ai.missing" : "settings.ai.configured", ("value", value));

    private static void SetEfforts(Row row, string? selected)
    {
        var model = ((ModelOption)row.Model.SelectedItem).Choice;
        var choices = ModelSelection.Efforts(model, selected).Select(effort => new EffortOption(effort.Id, effort switch
        {
            { Id: null } => Loc.T("settings.ai.default"),
            { Id: { } id, Configured: true } => ConfiguredLabel(EffortLabel(id), model.Model != null),
            { Id: { } id } => EffortLabel(id)
        })).ToArray();
        row.Effort.ItemsSource = choices;
        row.Effort.SelectedItem = choices.First(x => x.Id == selected);
        row.Effort.IsEnabled = choices.Length > 1;
    }

    private static string EffortLabel(string value)
    {
        var key = "settings.ai.effort." + value;
        var label = Loc.T(key);
        return label == key ? value : label;
    }

    private void ModelChanged(Row row)
    {
        if (populating || row.Model.SelectedItem is not ModelOption model) return;
        var effort = (row.Effort.SelectedItem as EffortOption)?.Id;
        populating = true;
        try { SetEfforts(row, effort != null && model.Choice.Model?.Efforts.Contains(effort) == true ? effort : null); }
        finally { populating = false; }
        StoreRow(row);
    }

    private void StoreRow(Row row)
    {
        if (populating || draft is null || Provider.SelectedValue is not CliProvider active ||
            row.Model.SelectedItem is not ModelOption model || row.Effort.SelectedItem is not EffortOption effort) return;
        var profile = draft.Profile(active);
        var options = new RoleOptions(model.Choice.Id, effort.Id);
        draft = draft.WithProfile(active, profile with { Roles = profile.Roles.SetItem(row.Role, options) });
        UpdateCatalogNotice(active, draft.Profile(active));
    }

    private void SaveAiClick(object sender, RoutedEventArgs e)
    {
        if (store is null || draft is null || Provider.SelectedValue is not CliProvider active) return;
        try
        {
            store.Save(draft with { Active = active });
            notice = null;
            SetStatus(new("settings.ai.saved"));
            RefreshLanguage();
            AiSaved?.Invoke();
        }
        catch (Exception ex)
        {
            SetStatus(AppMessage.Join(new AppMessage("settings.ai.saveFailed"), AppMessage.FromException(ex)));
        }
    }
}
