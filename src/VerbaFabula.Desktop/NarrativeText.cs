using System.Text;
using System.Windows;

namespace VerbaFabula.Desktop;

internal static class NarrativeText
{
    // Let user text determine its base direction independently of the desktop controls.
    internal static FlowDirection Direction(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is 0x061C or 0x200F) return FlowDirection.RightToLeft;
            if (rune.Value == 0x200E) return FlowDirection.LeftToRight;
            if (!Rune.IsLetter(rune)) continue;
            return rune.Value is (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or
                (>= 0xFE70 and <= 0xFEFC) or (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EEFF)
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        return FlowDirection.LeftToRight;
    }
}
