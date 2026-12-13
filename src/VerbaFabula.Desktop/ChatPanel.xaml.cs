using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class ChatPanel : UserControl
{
    private bool canSend;
    private ObservableCollection<ChatLine> lines = [];
    private ScrollViewer? scrolling;
    private string emptyHint = "";
    public event EventHandler? Submitted;
    public string Draft => DraftBox.Text.Trim();

    public ChatPanel()
    {
        InitializeComponent();
        History.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is ScrollViewer viewer && viewer.TemplatedParent == History) scrolling = viewer;
        }));
    }

    public void Configure(string title, string purpose, string empty, string action, string inputName)
    {
        TitleBlock.Text = title;
        PurposeBlock.Text = purpose;
        emptyHint = EmptyBlock.Text = empty;
        SendButton.Content = action;
        AutomationProperties.SetName(DraftBox, inputName);
    }

    public void ShowHistory(IReadOnlyList<ChatLine> history, int? appendFrom = null, bool changing = false)
    {
        bool follow = string.IsNullOrWhiteSpace(SearchBox.Text) &&
            (scrolling is null || scrolling.VerticalOffset >= scrolling.ScrollableHeight - 1);
        if (appendFrom != lines.Count || History.ItemsSource is null)
        {
            double? offset = !changing && !follow ? scrolling?.VerticalOffset : null;
            lines = new ObservableCollection<ChatLine>(history);
            History.ItemsSource = new ListCollectionView(lines);
            RefreshHistory(offset);
            return;
        }

        // ListCollectionView applies the active filter to each new row only.
        for (int i = lines.Count; i < history.Count; i++) lines.Add(history[i]);
        EmptyBlock.Visibility = History.HasItems ? Visibility.Collapsed : Visibility.Visible;
        if (follow && History.HasItems) ScrollToLast();
    }

    public void ClearSearch() => SearchBox.Clear();
    private void SearchChanged(object sender, TextChangedEventArgs e) => RefreshHistory();

    private void RefreshHistory(double? savedOffset = null)
    {
        var term = SearchBox.Text.Trim();
        if (History.ItemsSource is not ListCollectionView view) return;
        view.Filter = term.Length == 0 ? null :
            item => ((ChatLine)item).Text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        EmptyBlock.Text = term.Length == 0 ? emptyHint : "Nessun messaggio trovato.";
        EmptyBlock.Visibility = History.HasItems ? Visibility.Collapsed : Visibility.Visible;
        if (!History.HasItems) return;
        if (savedOffset.HasValue) scrolling?.ScrollToVerticalOffset(savedOffset.Value);
        else if (term.Length == 0) ScrollToLast();
        else History.ScrollIntoView(History.Items[0]);
    }

    private void ScrollToLast()
    {
        if (scrolling is not null) scrolling.ScrollToBottom();
        else History.ScrollIntoView(History.Items[^1]);
    }

    public void AllowSending(bool enabled)
    {
        canSend = enabled;
        DraftBox.IsReadOnly = !enabled;
        RefreshSendButton();
    }

    public void ClearDraft() => DraftBox.Clear();
    public void FocusDraft() => DraftBox.Focus();
    private void DraftChanged(object sender, TextChangedEventArgs e) => RefreshSendButton();

    private void RefreshSendButton()
    {
        if (SendButton is not null)
            SendButton.IsEnabled = canSend && !string.IsNullOrWhiteSpace(DraftBox.Text);
    }

    private void DraftKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        if (SendButton.IsEnabled) Submitted?.Invoke(this, EventArgs.Empty);
    }

    private void SendClick(object sender, RoutedEventArgs e) => Submitted?.Invoke(this, EventArgs.Empty);
}
