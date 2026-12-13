using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VerbaFabula.Agents;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class AgentSettingsWindow : Window
{
    private sealed record Choice(string? Id, string Name, IReadOnlyList<string> Efforts);
    private sealed record Row(AgentRole Role, ComboBox Model, ComboBox Effort);
    private const string DefaultName = "Predefinito della CLI";
    private readonly List<Row> rows = [];
    private readonly AgentPreferencesStore store;
    private AgentPreferences draft;
    private CancellationTokenSource? loading;
    private bool populating;
    private CliProvider Active => (CliProvider)Provider.SelectedValue;

    public AgentSettingsWindow(AgentPreferencesStore store, CliSelection selection)
    {
        this.store = store;
        draft = selection.Preferences;
        InitializeComponent();
        if (selection.Available.Count == 0)
        {
            ProviderControls.Visibility = RolesGrid.Visibility = Status.Visibility = Save.Visibility = Visibility.Collapsed;
            NoProviders.Visibility = Visibility.Visible;
            SupportedProviders.Text = string.Join(Environment.NewLine, CliRegistry.All.Select(c => $"•  {c.Name} ({c.Executable})"));
            Save.IsDefault = false;
            Cancel.Content = "Chiudi";
            return;
        }
        if (selection.Notice != null)
        {
            SelectionNotice.Text = selection.Notice;
            SelectionNotice.Visibility = Visibility.Visible;
        }
        foreach (var (role, label) in new[]
        {
            (AgentRole.GameMaster, "Game Master"),
            (AgentRole.Advisor, "Consulente"),
            (AgentRole.Author, "Autore"),
            (AgentRole.WikiCurator, "Curatore")
        })
        {
            var model = Selector("Modello del ruolo " + label);
            var effort = Selector("Ragionamento del ruolo " + label);
            var row = new Row(role, model, effort);
            rows.Add(row);
            void Place(UIElement control, int column)
            {
                Grid.SetRow(control, rows.Count);
                Grid.SetColumn(control, column);
                RolesGrid.Children.Add(control);
            }
            Place(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, 0);
            Place(model, 1);
            Place(effort, 2);
            model.SelectionChanged += (_, _) => ModelChanged(row);
            effort.SelectionChanged += (_, _) => StoreRow(row);
        }
        Provider.ItemsSource = selection.Available;
        Provider.SelectedValue = draft.Active;
        Loaded += async (_, _) => await RefreshAsync();
        Closed += (_, _) => loading?.Cancel();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
    }

    private static ComboBox Selector(string name)
    {
        var box = new ComboBox { Margin = new Thickness(0, 5, 6, 5), DisplayMemberPath = "Name", SelectedValuePath = "Id" };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private async void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) await RefreshAsync();
    }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        var provider = Active;
        var profile = draft.Profile(provider);
        Status.Text = "Lettura dei modelli disponibili…";
        RolesGrid.IsEnabled = false;
        foreach (var row in rows) Populate(row, profile.Roles[row.Role], []);
        try
        {
            var models = await store.ReadModelsAsync(provider, request.Token);
            if (request.IsCancellationRequested) return;
            foreach (var row in rows) Populate(row, profile.Roles[row.Role], models);
            Status.Text = "";
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested) Status.Text = $"Catalogo dei modelli non disponibile. {ex.Message}";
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

    private void Populate(Row row, RoleOptions saved, IReadOnlyList<CliModel> catalog)
    {
        populating = true;
        try
        {
            var choices = catalog.Select(m => new Choice(m.Id, m.Name, m.Efforts)).ToList();
            if (saved.Model != null && choices.All(m => m.Id != saved.Model))
                choices.Add(new(saved.Model, saved.Model + " (configurato)", []));
            choices.Insert(0, new(null, DefaultName, []));
            row.Model.ItemsSource = choices;
            row.Model.SelectedItem = choices.First(m => m.Id == saved.Model);
            SetEfforts(row, saved.ReasoningEffort);
        }
        finally { populating = false; }
    }

    private static void SetEfforts(Row row, string? selected)
    {
        var model = (Choice)row.Model.SelectedItem;
        var choices = model.Efforts.Select(value => new Choice(value, value, [])).ToList();
        if (selected != null && choices.All(x => x.Id != selected))
            choices.Add(new(selected, selected + " (configurato)", []));
        choices.Insert(0, new(null, DefaultName, []));
        row.Effort.ItemsSource = choices;
        row.Effort.SelectedItem = choices.First(x => x.Id == selected);
        row.Effort.IsEnabled = choices.Count > 1;
    }

    private void ModelChanged(Row row)
    {
        if (populating || row.Model.SelectedItem is not Choice model) return;
        var effort = (row.Effort.SelectedItem as Choice)?.Id;
        populating = true;
        try { SetEfforts(row, effort != null && model.Efforts.Contains(effort) ? effort : null); }
        finally { populating = false; }
        StoreRow(row);
    }

    private void StoreRow(Row row)
    {
        if (populating || row.Model.SelectedItem is not Choice model || row.Effort.SelectedItem is not Choice effort) return;
        var profile = draft.Profile(Active);
        var options = new RoleOptions(model.Id, effort.Id);
        draft = draft.WithProfile(Active, profile with { Roles = profile.Roles.SetItem(row.Role, options) });
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            store.Save(draft with { Active = Active });
            DialogResult = true;
        }
        catch (Exception ex) { Status.Text = $"Impossibile salvare le impostazioni IA. {ex.Message}"; }
    }
}
