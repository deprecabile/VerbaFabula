using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class ChatPanel : UserControl
{
    private bool canSend;
    private IReadOnlyList<ChatLine> lines = [];
    private string emptyHint = "";
    public event EventHandler? Submitted;
    public string Draft => DraftBox.Text.Trim();

    public ChatPanel() => InitializeComponent();

    public void Configure(string title, string purpose, string empty, string action, string inputName)
    {
        TitleBlock.Text = title;
        PurposeBlock.Text = purpose;
        emptyHint = EmptyBlock.Text = empty;
        SendButton.Content = action;
        AutomationProperties.SetName(DraftBox, inputName);
    }

    public void ShowHistory(IReadOnlyList<ChatLine> history)
    {
        if (lines.SequenceEqual(history)) return;
        lines = history;
        RefreshHistory();
    }

    public void ClearSearch() => SearchBox.Clear();
    private void SearchChanged(object sender, TextChangedEventArgs e) => RefreshHistory();

    private void RefreshHistory()
    {
        var term = SearchBox.Text.Trim();
        var matches = term.Length == 0 ? lines
            : lines.Where(line => line.Text.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
        History.ItemsSource = matches;
        EmptyBlock.Text = term.Length == 0 ? emptyHint : "Nessun messaggio trovato.";
        EmptyBlock.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (matches.Count > 0) History.ScrollIntoView(term.Length == 0 ? matches[^1] : matches[0]);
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
