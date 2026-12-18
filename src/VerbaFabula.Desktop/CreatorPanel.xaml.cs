using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VerbaFabula.Application;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class CreatorPanel : UserControl
{
    private readonly Guid editorId = Guid.NewGuid();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Func<string, bool> showConfirmation;
    private IGameSession? session;
    private CreatorView? view;
    private string? settingId;
    private bool updating, dirty, confirmation, leaving, composing, localConflict;
    public event Action? Closed;

    public CreatorPanel() : this(null) { }

    internal CreatorPanel(Func<string, bool>? showConfirmation)
    {
        InitializeComponent();
        this.showConfirmation = showConfirmation ?? (key => MessageBox.Show(Window.GetWindow(this),
            Loc.T(key), Loc.T("pg.title"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
        SizeChanged += (_, _) =>
        {
            bool compact = ActualHeight < 520;
            EditorPanel.Padding = compact ? new Thickness(12, 8, 12, 8) : new Thickness(18);
            SettingDescription.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            EditorHint.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ConflictScroll.MaxHeight = compact ? 42 : 120;
            Message.MaxHeight = compact ? 86 : 144;
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(Editor, (_, _) => composing = true);
        Editor.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((_, _) => composing = false), handledEventsToo: true);
        Editor.LostKeyboardFocus += (_, _) => composing = false;
        Editor.TextChanged += (_, _) => { if (!updating) { dirty = true; SaveStatus.Text = Loc.T("pg.saving"); UpdateButtons(); } };
        Message.TextChanged += (_, _) => UpdateButtons();
        BackButton.Click += async (_, _) => await CloseAsync();
        ResetButton.Click += async (_, _) => { if (Confirm("pg.resetConfirm")) await EditAsync(CreatorAction.Reset, replace: true); };
        SendButton.Click += async (_, _) => { var message = Message.Text; if (await EditAsync(CreatorAction.Send, message) && Message.Text == message) Message.Clear(); };
        CancelButton.Click += async (_, _) => await EditAsync(CreatorAction.Cancel);
        UndoButton.Click += async (_, _) => await EditAsync(CreatorAction.Undo, replace: true);
        ConflictChoice.SelectionChanged += (_, _) => ShowConflict();
        KeepButton.Click += async (_, _) => await ResolveAsync(CreatorAction.Keep);
        AcceptButton.Click += async (_, _) => await ResolveAsync(CreatorAction.Accept);
        TakeButton.Click += (_, _) => Refresh(true);
        CreateButton.Click += async (_, _) => await CreateAsync();
        timer.Tick += async (_, _) => await TickAsync();
    }

    public void Open(IGameSession gameSession, string id)
    {
        session = gameSession;
        settingId = id;
        leaving = false;
        composing = false;
        localConflict = false;
        dirty = false;
        var initial = session.ReadCreator(id, editorId, true);
        if (initial is null) { Closed?.Invoke(); return; }
        view = null;
        Apply(initial, true);
        Message.Clear();
        timer.Start();
        Editor.Focus();
    }

    private bool Confirm(string key)
    {
        confirmation = true;
        try { return showConfirmation(key); }
        finally { confirmation = false; }
    }

    internal async Task TickAsync()
    {
        if (session is null || view is null || leaving || localConflict) return;
        // A modal confirmation can run a nested dispatcher while the command holds the gate.
        // Keep ownership alive without saving provisional text or applying a proposal.
        if (confirmation || composing)
        {
            if (view.Editing && session.ReadCreator(view.SettingId, editorId) is { Editing: false })
                Apply(view with { Editing = false }, replace: false);
            return;
        }
        if (!await gate.WaitAsync(0)) return;
        try
        {
            if (dirty && view.Editing && !await EditLockedAsync(CreatorAction.Save))
            {
                var error = SaveStatus.Text;
                Refresh(false);
                if (!localConflict && view.Editing) SaveStatus.Text = error;
                return;
            }
            Refresh(false);
            if (view is { Editing: true, Ready: true, RequestId: not null } && !dirty && !confirmation && !composing)
                await EditLockedAsync(CreatorAction.Sync, replace: true);
        }
        finally { gate.Release(); }
    }

    internal void Refresh(bool acquire)
    {
        if (session is null || settingId is null || localConflict) return;
        var next = session.ReadCreator(settingId, editorId, acquire);
        if (next is null) return;
        if (dirty && view is not null && (next.DraftId != view.DraftId || next.Revision != view.Revision))
        {
            if (next.Editing) session.ReleaseCreator(editorId);
            localConflict = true;
            Editor.IsReadOnly = true;
            SaveStatus.Text = Loc.T("pg.localChanges");
            UpdateButtons();
            return;
        }
        bool gained = view is not null && !view.Editing && next.Editing;
        Apply(next, !dirty && (!next.Editing || gained));
    }

    private async Task<bool> EditAsync(CreatorAction action, string? message = null, bool replace = false, int index = -1)
    {
        await gate.WaitAsync();
        try { return await EditLockedAsync(action, message, replace, index); }
        finally { gate.Release(); }
    }

    private async Task<bool> EditLockedAsync(CreatorAction action, string? message = null, bool replace = false, int index = -1)
    {
        if (session is null || view is null || !view.Editing || localConflict) return false;
        var text = Editor.Text.Replace("\r\n", "\n");
        if (text.Length > 64000) { SaveStatus.Text = Loc.T("pg.tooLong"); return false; }
        if (replace) Editor.IsReadOnly = true;
        var result = await session.EditCreatorAsync(new CreatorEdit(editorId, view.DraftId, view.Revision, text, action, message, index, view.RequestId));
        if (replace) Editor.IsReadOnly = false;
        if (result.Error is not null) { SaveStatus.Text = Loc.Text(result.Error); return false; }
        if (result.View is null) return false;
        bool unchanged = Editor.Text.Replace("\r\n", "\n") == text;
        if (unchanged) dirty = false;
        Apply(result.View, replace && unchanged);
        if (dirty) SaveStatus.Text = Loc.T("pg.saving");
        return true;
    }

    internal void Apply(CreatorView next, bool replace)
    {
        var previous = view;
        view = next;
        SettingTitle.Text = next.Title;
        SettingDescription.Text = next.Description;
        if (replace && Editor.Text.Replace("\r\n", "\n") != next.Text)
        {
            string before = Editor.Text;
            int start = Editor.SelectionStart, end = start + Editor.SelectionLength;
            double scroll = Editor.VerticalOffset;
            updating = true;
            // Track the surrounding text when an earlier paragraph grows, including CRLF offsets.
            string after = next.Text.ReplaceLineEndings("\r\n");
            int prefix = 0, suffix = 0;
            int limit = Math.Min(before.Length, after.Length);
            while (prefix < limit && before[prefix] == after[prefix]) prefix++;
            while (suffix < limit - prefix && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
            int Offset(int index) => index <= prefix ? index :
                index >= before.Length - suffix ? index + after.Length - before.Length :
                Math.Min(index, after.Length - suffix);
            if (previous?.DraftId == next.DraftId && next.Editing)
            {
                Editor.SelectAll();
                Editor.SelectedText = after;
                Editor.Select(Offset(start), Offset(end) - Offset(start));
            }
            else
            {
                Editor.Text = after;
                Editor.Select(0, 0);
                scroll = 0;
            }
            Editor.ScrollToVerticalOffset(scroll);
            updating = false;
        }
        Editor.IsReadOnly = !next.Editing || leaving || localConflict;
        SaveStatus.Text = next.Error is not null ? Loc.Text(next.Error) :
            Loc.T(!next.Editing ? "pg.readOnly" : next.RequestId.HasValue ? "pg.busy" : "pg.saved");
        if (previous is null || !previous.Chat.SequenceEqual(next.Chat))
        {
            int shown = previous != null && next.Chat.AsSpan().StartsWith(previous.Chat) ? previous.Chat.Length : 0;
            if (shown == 0) History.Items.Clear();
            foreach (var line in next.Chat.Skip(shown))
                History.Items.Add(new TextBlock
                {
                    Text = Loc.T(line.Speaker == "player" ? "pg.you" : "pg.role") + ":\n" + line.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 12)
                });
            if (History.Items.Count != 0) History.ScrollIntoView(History.Items[^1]);
        }
        if (previous is null || previous.DraftId != next.DraftId || !previous.Conflicts.SequenceEqual(next.Conflicts))
        {
            int count = next.Conflicts.Length;
            Conflicts.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ConflictChoice.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (previous?.DraftId != next.DraftId || ConflictChoice.Items.Count != count)
            {
                int index = previous?.DraftId == next.DraftId ? Math.Max(0, ConflictChoice.SelectedIndex) : 0;
                ConflictChoice.ItemsSource = Enumerable.Range(1, count).Select(i => $"{i} / {count}").ToArray();
                ConflictChoice.SelectedIndex = Math.Min(index, count - 1);
            }
            ShowConflict();
        }
        UpdateButtons();
    }

    private void ShowConflict()
    {
        int index = ConflictChoice.SelectedIndex;
        if (view is null || (uint)index >= (uint)view.Conflicts.Length) return;
        var conflict = view.Conflicts[index];
        Mine.Text = conflict.Current;
        Proposal.Text = conflict.Proposed;
        ConflictScroll.ScrollToTop();
    }

    private async Task ResolveAsync(CreatorAction action)
    {
        int index = ConflictChoice.SelectedIndex;
        if (index < 0 || !await gate.WaitAsync(0)) return;
        try
        {
            KeepButton.IsEnabled = AcceptButton.IsEnabled = ConflictChoice.IsEnabled = false;
            await EditLockedAsync(action, replace: true, index: index);
        }
        finally
        {
            ConflictChoice.IsEnabled = true;
            gate.Release();
            UpdateButtons();
        }
    }

    public void CampaignOpened()
    {
        if (view is null || leaving) return;
        timer.Stop();
        view = view with { Editing = false };
        if (dirty) localConflict = true;
        Editor.IsReadOnly = true;
        SaveStatus.Text = Loc.T(dirty ? "pg.localChanges" : "pg.readOnly");
        UpdateButtons();
        if (!dirty) _ = CloseAsync();
    }

    private void UpdateButtons()
    {
        if (view is null) return;
        bool editable = view.Editing && !leaving && !localConflict;
        SendButton.IsEnabled = editable && session?.Current.AgentsAvailable == true && view.RequestId is null && view.Conflicts.Length == 0 && !string.IsNullOrWhiteSpace(Message.Text);
        Message.IsReadOnly = !editable;
        CreateButton.IsEnabled = editable && session?.Current.AgentsAvailable == true && view.Conflicts.Length == 0 && !string.IsNullOrWhiteSpace(Editor.Text) && Editor.Text.Length <= 64000;
        ResetButton.IsEnabled = editable;
        UndoButton.IsEnabled = editable && view.CanUndo;
        UndoButton.Visibility = UndoButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        KeepButton.IsEnabled = AcceptButton.IsEnabled = editable && view.Conflicts.Length > 0;
        CancelButton.IsEnabled = editable && view.RequestId is not null;
        TakeButton.Visibility = !leaving && !view.Editing && !localConflict ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = !leaving;
    }

    private async Task CreateAsync()
    {
        if (session is null || view is null || leaving) return;
        await gate.WaitAsync();
        try
        {
            if (view is null || session is null || leaving || localConflict || !view.Editing) return;
            if (view.RequestId is not null && !Confirm("pg.createConfirm")) return;
            leaving = true; UpdateButtons();
            Editor.IsReadOnly = true;
            var current = view;
            var result = await session.CreateFromCreatorAsync(new CreatorEdit(editorId, current.DraftId, current.Revision, Editor.Text.Replace("\r\n", "\n"), RequestId: current.RequestId), session.Current.OperationId);
            if (result.Outcome == CommandOutcome.Completed || session.Current.Campaign is not null)
            {
                timer.Stop(); session.ReleaseCreator(editorId); Closed?.Invoke();
            }
            else
            {
                var latest = session.ReadCreator(settingId!, editorId);
                if (latest is not null && latest.DraftId == current.DraftId && latest.Text == Editor.Text.Replace("\r\n", "\n"))
                {
                    dirty = false;
                    Apply(latest, false);
                }
                if (result.Message is not null) SaveStatus.Text = Loc.Text(result.Message);
            }
        }
        finally { leaving = false; if (view is not null) Editor.IsReadOnly = !view.Editing; gate.Release(); UpdateButtons(); }
    }

    public async Task<bool> CloseAsync()
    {
        if (session is null || view is null) return true;
        leaving = true;
        Editor.IsReadOnly = true;
        UpdateButtons();
        await gate.WaitAsync();
        try
        {
            if (view is null || session is null) return true;
            if (dirty && (!view.Editing || localConflict))
            {
                SaveStatus.Text = Loc.T("pg.localChanges");
                if (!Confirm("pg.leaveConfirm")) { leaving = false; UpdateButtons(); return false; }
            }
            else if (dirty && view.Editing && !await EditLockedAsync(CreatorAction.Save)) { leaving = false; Editor.IsReadOnly = false; UpdateButtons(); return false; }
            timer.Stop();
            session.ReleaseCreator(editorId);
            session = null;
            view = null;
            Closed?.Invoke();
            return true;
        }
        finally { gate.Release(); }
    }
}

