using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VerbaFabula.Application;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class CharacterSheetPanel : UserControl
{
    private static readonly CharacterSection Overview = new(ProtagonistWiki.Index, "Scheda completa", "", false);
    private ObservableCollection<CharacterSection> choices = [];
    private IReadOnlyList<CharacterSection> pages = [];
    private CharacterMarkdown? rendered;
    private bool updating;

    public CharacterSheetPanel()
    {
        InitializeComponent();
        RichTextSelection.Attach(Page);
    }

    internal void Show(PlayingCampaign campaign, SessionUpdate update, bool changing)
    {
        if (update.Changed(SessionField.CharacterName))
            CharacterName.Text = string.IsNullOrWhiteSpace(campaign.CharacterName) ? "Protagonista" : campaign.CharacterName;
        if (!update.SectionsChanged) return;

        var previous = changing ? null : Sections.SelectedItem as CharacterSection;
        bool samePaths = !update.ReplaceSections && update.ChangedSections.All(i =>
            pages[i].Path == campaign.CharacterSections[i].Path);
        pages = campaign.CharacterSections;
        updating = true;
        CharacterSection selected;
        try
        {
            // The overview is a UI entry before the actual pages.
            if (update.ReplaceSections)
            {
                choices = [Overview, .. pages];
                Sections.ItemsSource = choices;
            }
            else
            {
                foreach (int index in update.ChangedSections) choices[index + 1] = pages[index];
            }
            selected = choices.FirstOrDefault(section => SamePath(section.Path, previous?.Path)) ?? Overview;
            Sections.SelectedItem = selected;
        }
        finally { updating = false; }
        if (update.ReplaceSections) Sections.ScrollIntoView(selected);
        if (previous == selected && !IsOverview(selected.Path) && rendered?.LinkTargetsChanged() == false) return;
        if (samePaths && IsOverview(selected.Path) && rendered is not null)
        {
            foreach (int index in update.ChangedSections) rendered.ReplaceSection(pages[index]);
            return;
        }
        ShowSelection(keepScroll: SamePath(previous?.Path, selected.Path));
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating) ShowSelection(keepScroll: false);
    }

    private void SectionsResized(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged && Sections.SelectedItem is { } selected)
            Sections.ScrollIntoView(selected);
    }

    private void ShowSelection(bool keepScroll)
    {
        if (Sections.SelectedItem is not CharacterSection selected) return;

        double offset = keepScroll ? Page.VerticalOffset : 0;
        var renderer = new CharacterMarkdown(this, ResolveLink, Navigate);
        var shown = IsOverview(selected.Path) ? pages.Where(section => !IsOverview(section.Path)).ToArray() : [selected];
        foreach (var section in shown)
            renderer.AddSection(section);
        if (shown.Length == 0)
            renderer.AddEmptyMessage("La scheda si compila man mano che il protagonista prende forma.");

        rendered = renderer;
        Page.Document = renderer.Document;
        Page.ScrollToVerticalOffset(offset);
    }

    private (string Path, string Fragment)? ResolveLink(string source, string destination)
    {
        var url = System.Net.WebUtility.HtmlDecode(destination).Trim();
        int hash = url.IndexOf('#');
        var fragment = hash < 0 ? "" : Uri.UnescapeDataString(url[(hash + 1)..]);
        var relative = Uri.UnescapeDataString(url.Split(['#', '?'], 2)[0]);
        if (relative.StartsWith('/') || relative.Any(c => c is '\\' or ':' || char.IsControl(c)))
            return null;
        if (relative.Length == 0) return (source, fragment);

        var parts = source.Split('/').SkipLast(1).ToList();
        foreach (var part in relative.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else
                parts.Add(part);
        }

        var path = string.Join('/', parts);
        if (!path.StartsWith(ProtagonistWiki.Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        if (IsOverview(path)) return (ProtagonistWiki.Index, fragment);
        var target = pages.FirstOrDefault(section => SamePath(section.Path, path));
        return target is null ? null : (target.Path, fragment);
    }

    private void Navigate(string path, string fragment)
    {
        var target = Sections.Items.OfType<CharacterSection>().FirstOrDefault(section => SamePath(section.Path, path));
        if (target is null) return;

        Sections.SelectedItem = target;
        Sections.ScrollIntoView(target);
        var document = rendered;
        var heading = document?.FindHeading(target.Path, fragment);
        if (heading is null)
            Page.ScrollToHome();
        else
            Dispatcher.InvokeAsync(() =>
            {
                if (rendered == document) heading.BringIntoView();
            }, DispatcherPriority.Loaded);
    }

    private static bool IsOverview(string path) => SamePath(path, ProtagonistWiki.Index);

    private static bool SamePath(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
