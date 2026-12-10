using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VerbaFabula.Desktop;

internal static class NativeTitleBar
{
    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    internal static void Apply(Window window)
    {
        if (SystemParameters.HighContrast) return;

        var handle = new WindowInteropHelper(window).Handle;
        int dark = 1;
        int background = ToColorRef(((SolidColorBrush)window.FindResource("Inset")).Color);
        int foreground = ToColorRef(((SolidColorBrush)window.FindResource("Ink")).Color);
        DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
        DwmSetWindowAttribute(handle, CaptionColor, ref background, sizeof(int));
        DwmSetWindowAttribute(handle, TextColor, ref foreground, sizeof(int));
    }

    private static int ToColorRef(Color color) => (color.B << 16) | (color.G << 8) | color.R;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
