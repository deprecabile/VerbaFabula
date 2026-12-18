using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public sealed partial class ChatMessageView : RichTextBox
{
    // Alcuni modelli restituiscono i delimitatori con gli asterischi già sottoposti a escape.
    [GeneratedRegex(@"(?<marker>\*\*|\\\*\\\*)(?<text>.+?)\k<marker>" +
                    @"|(?<!\*)(?<single>\\?\*)(?!\s)(?<text>[^*]+?)(?<!\s)\k<single>(?!\*)")]
    private static partial Regex BoldSpans();

    public ChatMessageView()
    {
        Document.PagePadding = new Thickness(0);
        RichTextSelection.Attach(this);
        DataContextChanged += (_, e) => ShowMessage(e.NewValue as ChatLine);
    }

    private void ShowMessage(ChatLine? message)
    {
        Document.Blocks.Clear();
        if (message is null) return;

        if (message.Speaker == "player")
        {
            Document.Blocks.Add(new Paragraph(new Run(message.Text))
            {
                Margin = new Thickness(0), FlowDirection = NarrativeText.Direction(message.Text)
            });
            return;
        }

        List? list = null;
        foreach (var line in message.Text.ReplaceLineEndings("\n").Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.Length >= 2 && trimmed[0] is '-' or '*' or '+' or '•' && char.IsWhiteSpace(trimmed[1]))
            {
                var paragraph = FormatLine(trimmed[1..].TrimStart());
                if (list is null)
                {
                    list = new List
                    {
                        MarkerStyle = TextMarkerStyle.Disc,
                        Margin = new Thickness(0),
                        Padding = new Thickness(26, 0, 0, 0),
                        FlowDirection = paragraph.FlowDirection
                    };
                    Document.Blocks.Add(list);
                }
                list.ListItems.Add(new ListItem(paragraph));
            }
            else
            {
                list = null;
                Document.Blocks.Add(FormatLine(line));
            }
        }
    }

    private static Paragraph FormatLine(string text)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0), FlowDirection = NarrativeText.Direction(text) };
        int position = 0;
        foreach (Match match in BoldSpans().Matches(text))
        {
            if (match.Index > position) paragraph.Inlines.Add(new Run(text[position..match.Index]));
            paragraph.Inlines.Add(new Bold(new Run(match.Groups["text"].Value)));
            position = match.Index + match.Length;
        }
        if (position < text.Length) paragraph.Inlines.Add(new Run(text[position..]));
        return paragraph;
    }
}
