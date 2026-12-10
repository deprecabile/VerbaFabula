using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class CharacterSheetPanel : UserControl
{
    private static readonly CharacterSection Overview = new(ProtagonistWiki.Index, "Scheda completa", "", false);
    private IReadOnlyList<CharacterSection> pages = [];
    private CharacterMarkdown? rendered;
    private bool updating;

    public CharacterSheetPanel()
    {
        InitializeComponent();
        RichTextSelection.Attach(Page);
    }

    internal void Show(string name, IReadOnlyList<CharacterSection> sections, bool changing)
    {
        CharacterName.Text = string.IsNullOrWhiteSpace(name) ? "Protagonista" : name;
        if (!changing && pages.SequenceEqual(sections)) return;

        var previous = changing ? null : Sections.SelectedItem as CharacterSection;
        pages = sections.ToArray();
        var choices = new[] { Overview }.Concat(pages.Where(section => !IsOverview(section.Path))).ToArray();
        var selected = choices.FirstOrDefault(section => SamePath(section.Path, previous?.Path)) ?? Overview;
        updating = true;
        Sections.ItemsSource = choices;
        Sections.SelectedItem = selected;
        updating = false;
        Sections.ScrollIntoView(selected);
        if (previous == selected && !IsOverview(selected.Path) && rendered?.LinkTargetsChanged() == false) return;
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
