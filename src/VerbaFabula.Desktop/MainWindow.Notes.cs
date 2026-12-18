using System.Windows;
using VerbaFabula.Application;

namespace VerbaFabula.Desktop;

public partial class MainWindow
{
    private SessionNotes? displayedNotes;
    private NotesAccess? access;

    private void ResetNotes()
    {
        displayedNotes = null;
        access = null;
        Notes.LoadDocument(null);
        Notes.SetReadOnly(true);
        NotesTab.Header = Loc.T("notes.title");
    }

    private async void NotesVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (editingSettings) return;
        if (args.NewValue is true)
        {
            if (displayedNotes is null || access is NotesAccess.ReadOnly or NotesAccess.Unavailable)
                await OpenNotesAsync();
        }
        else if (displayedNotes is { } previous)
        {
            displayedNotes = null;
            await previous.ReleaseAsync(Notes);
        }
    }

    private async Task OpenNotesAsync()
    {
        if (session.Notes is not { } notes) return;
        displayedNotes = notes;
        access = null;
        Notes.SetStatus(Loc.T("desktop.notes.opening"));
        Notes.SetReadOnly(true);
        var result = await notes.OpenAsync(Notes);
        if (displayedNotes != notes || (!Notes.IsVisible && !editingSettings)) return;
        access = result;
        ShowNotesStatus(session.Current.Notes);
    }

    private void ShowNotesStatus(NotesState? state)
    {
        if (state is null) return;
        NotesTab.Header = Loc.T(state.Error || access == NotesAccess.Unavailable ? "desktop.notes.warning" : "notes.title");
        if (access is null)
        {
            if (displayedNotes is not null) Notes.SetStatus(Loc.T("desktop.notes.opening"));
            return;
        }
        if (access == NotesAccess.ReadOnly)
            Notes.SetStatus(Loc.T("desktop.notes.readOnly"));
        else if (access == NotesAccess.Unavailable)
            Notes.SetStatus(Loc.T("notes.openFailed"), true);
        else
            Notes.SetStatus(Loc.Text(state.Status), state.Error);
    }

    private async void SavePendingNotes(object? sender, EventArgs args)
    {
        if (displayedNotes is { } notes) await notes.FlushAsync(Notes);
    }

    private void FocusNotes()
    {
        CloseSettings();
        SelectPage(showJournal: false);
        NotesTab.IsSelected = true;
        Notes.UpdateLayout();
        Notes.FocusEditor();
    }
}
