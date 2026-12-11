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
        NotesTab.Header = "Note";
    }

    private async void NotesVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true) await OpenNotesAsync();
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
        Notes.SetStatus("Apertura delle note…");
        Notes.SetReadOnly(true);
        var result = await notes.OpenAsync(Notes);
        if (displayedNotes != notes || !Notes.IsVisible) return;
        access = result;
        ShowNotesStatus(session.Current.Notes);
    }

    private void ShowNotesStatus(NotesState? state)
    {
        if (state is null) return;
        NotesTab.Header = state.Error ? "Note ⚠" : "Note";
        if (access is null) return;
        if (access == NotesAccess.ReadOnly)
            Notes.SetStatus("Sola lettura · Note aperte in un’altra interfaccia");
        else if (access == NotesAccess.Unavailable && Notes.IsVisible)
            Notes.SetStatus("Impossibile aprire note.rtf. Il file è rimasto intatto.", true);
        else
            Notes.SetStatus(state.Status, state.Error);
    }

    private async void SavePendingNotes(object? sender, EventArgs args)
    {
        if (displayedNotes is { } notes) await notes.FlushAsync(Notes);
    }

    private void FocusNotes()
    {
        SelectPage(showJournal: false);
        NotesTab.IsSelected = true;
        Notes.UpdateLayout();
        Notes.FocusEditor();
    }
}
