using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

internal static class ThemeChecks
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly Regex HexColor = new(@"(?<!\w)#(?:[\da-f]{8}|[\da-f]{6}|[\da-f]{4}|[\da-f]{3})(?!\w)", RegexOptions.IgnoreCase);
    private static readonly Regex CodeColor = new(
        """
        \b(?:Brushes|Colors|SystemColors)\s*\.\s*(?!Transparent\b)\w+
        | \b(?i:\w*(?:background|foreground|color))\s*=\s*0[xX](?:[\da-fA-F]{6}|[\da-fA-F]{8})\b
        | \bColor\s*\.\s*From(?:Argb|Rgb|ScRgb)\s*\(
        | \b(?:Color|Brush)Converter\s*(?:\(\s*\)\s*)?\.\s*ConvertFrom(?:Invariant)?String\s*\(\s*"(?!Transparent")\w+"
        """, RegexOptions.IgnorePatternWhitespace);

    internal static async Task RunAsync(string repo)
    {
        var desktop = Path.Combine(repo, "src", "VerbaFabula.Desktop");
        var project = XDocument.Load(Path.Combine(desktop, "VerbaFabula.Desktop.csproj"));
        const string selectionSwitch = "Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering";
        if (!project.Descendants("RuntimeHostConfigurationOption").Any(option =>
            (string?)option.Attribute("Include") == selectionSwitch && (string?)option.Attribute("Value") == "false"))
            throw new InvalidDataException("I TextBox devono disegnare la selezione dietro le lettere.");
        var palettePath = Path.Combine(desktop, "Theme", "Palette.xaml");
        foreach (var path in Directory.EnumerateFiles(desktop, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(desktop, path);
            if (relativePath.Split(Path.DirectorySeparatorChar).Any(part =>
                part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                continue;

            if (Path.GetExtension(path) is ".cs")
            {
                var source = await File.ReadAllTextAsync(path);
                var match = HexColor.Match(source);
                if (!match.Success)
                    match = CodeColor.Match(source);
                if (match.Success)
                    throw new InvalidDataException($"{relativePath}: colore fuori dalla palette ({match.Value}).");
            }
            else if (Path.GetExtension(path) is ".xaml" && path != palettePath)
            {
                var document = XDocument.Parse(await File.ReadAllTextAsync(path), LoadOptions.SetLineInfo);
                foreach (var element in document.Descendants())
                {
                    foreach (var attribute in element.Attributes())
                        CheckXamlValue(relativePath, attribute, attribute.Value, IsColorProperty(attribute.Name.LocalName)
                            || (attribute.Name.LocalName == "Value" && IsColorProperty((string?)element.Attribute("Property") ?? "")));
                    foreach (var content in element.Nodes().OfType<XText>())
                        CheckXamlValue(relativePath, content, content.Value, IsColorProperty(element.Name.LocalName)
                            || (element.Name.LocalName == "Setter.Value" && IsColorProperty((string?)element.Parent?.Attribute("Property") ?? "")));
                }
            }
        }

        var brushes = ReadPalette(XDocument.Parse(await File.ReadAllTextAsync(palettePath)));
        foreach (var key in new[] { "Ground", "Inset", "Surface", "Raised", "Ink", "Muted", "DisabledInk", "Rule",
            "ControlBorder", "FocusBorder", "Accent", "Cool", "Selected", "TextSelection", "TextSelectionInk", "RichTextSelection",
            "ScrollThumbBrush", "DangerBackground", "DangerInk", "DangerBorder", "Overlay", "Hover", "Pressed",
            "ChartContours", "ChartRoute", "ChartMarker", "CompassLines", "CompassShadow", "CompassLight", "CompassCenter" })
        {
            if (!brushes.ContainsKey(key))
                throw new InvalidDataException($"Palette.xaml: pennello mancante ({key}).");
        }

        Check("Ink", "Surface", 14);
        Check("Ink", "Inset", 14);
        foreach (var background in new[] { "Inset", "Surface", "Raised" })
        {
            Check("Muted", background, 7);
            Check("ControlBorder", background, 3);
            Check("FocusBorder", background, 3);
        }
        Check("Ink", "Selected", 4.5);
        Check("Muted", "Selected", 4.5);
        Check("Cool", "Selected", 4.5);
        Check("FocusBorder", "Selected", 3);
        foreach (var background in new[] { "Surface", "Inset", "Raised" })
        {
            Check("TextSelection", background, 3);
            Check("TextSelectionInk", background, 7, "TextSelection");
            // RichTextBox sovrappone il colore sia alle lettere sia al fondo.
            var selection = brushes["RichTextSelection"];
            Check("RichTextSelection", background, 2);
            foreach (var ink in new[] { "Ink", "Accent", "Cool", "Muted" })
            {
                var minimum = ink == "Ink" && background != "Raised" ? 7 : 4.5;
                CheckContrast(selection.Over(brushes[ink]), selection.Over(brushes[background]), minimum,
                    $"{ink} sotto la selezione su {background}");
            }
        }
        Check("Accent", "Surface", 4.5);
        Check("Cool", "Surface", 4.5);
        Check("ScrollThumbBrush", "Inset", 3);
        Check("DangerBorder", "DangerBackground", 3);
        foreach (var (foreground, background) in new[] { ("Ink", "Raised"), ("Ink", "Inset"), ("Ink", "Selected"),
            ("DangerInk", "DangerBackground"), ("Ground", "Accent") })
        {
            Check(foreground, background, 4.5);
            Check(foreground, background, 4.5, "Hover");
            Check(foreground, background, 4.5, "Pressed");
        }
        Console.WriteLine("OK palette centralizzata e contrasto del tema WPF.");

        void Check(string foreground, string background, double minimum, string? overlay = null)
        {
            var behind = brushes[background].Over(brushes["Ground"]);
            if (overlay is not null)
                behind = brushes[overlay].Over(behind);
            CheckContrast(brushes[foreground].Over(behind), behind, minimum, $"{foreground}/{background} {overlay}".TrimEnd());
        }
    }

    private static void CheckContrast(Rgba foreground, Rgba background, double minimum, string description)
    {
        var front = foreground.Luminance;
        var back = background.Luminance;
        var contrast = (Math.Max(front, back) + 0.05) / (Math.Min(front, back) + 0.05);
        if (contrast < minimum)
            throw new InvalidDataException($"Palette.xaml: contrasto {description} inferiore a {minimum} ({contrast:F2}).");
    }

    private static bool IsColorProperty(string name)
    {
        var property = name[(name.LastIndexOf('.') + 1)..];
        return property is "Color" or "Foreground" or "Background" or "Fill" or "Stroke" or "OpacityMask"
            || property.EndsWith("Brush", StringComparison.Ordinal) || property.EndsWith("Color", StringComparison.Ordinal);
    }

    private static void CheckXamlValue(string path, XObject location, string value, bool colorProperty)
    {
        var literal = value.Trim();
        if (HexColor.IsMatch(literal) || CodeColor.IsMatch(literal) || (colorProperty && literal.Length > 0 && !literal.StartsWith('{')
            && !literal.Equals("Transparent", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"{path}:{((IXmlLineInfo)location).LineNumber}: colore fuori dalla palette ({literal}).");
    }

    private static Dictionary<string, Rgba> ReadPalette(XDocument document)
    {
        var colors = new Dictionary<string, Rgba>();
        var brushes = new Dictionary<string, Rgba>();
        var keys = new HashSet<string>();
        foreach (var resource in document.Root!.Elements())
        {
            var key = (string?)resource.Attribute(Xaml + "Key");
            if (string.IsNullOrWhiteSpace(key) || !keys.Add(key))
                throw new InvalidDataException($"Palette.xaml: chiave assente o duplicata ({key}).");

            switch (resource.Name.LocalName)
            {
                case "Color":
                    colors.Add(key, ParseColor(key, resource.Value.Trim()));
                    break;
                case "SolidColorBrush":
                    var value = ((string?)resource.Attribute("Color") ?? "").Trim();
                    var reference = Regex.Match(value, @"^\{StaticResource\s+(\S+)\}$");
                    if (reference.Success && colors.TryGetValue(reference.Groups[1].Value, out var color))
                        brushes.Add(key, color);
                    else
                        brushes.Add(key, ParseColor(key, value));
                    break;
            }
        }
        return brushes;
    }

    private static Rgba ParseColor(string key, string value)
    {
        if (value.Length is not (7 or 9) || !value.StartsWith('#')
            || !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var packed))
            throw new InvalidDataException($"Palette.xaml: colore non valido per {key} ({value}).");

        return new Rgba(((packed >> 16) & 255) / 255.0, ((packed >> 8) & 255) / 255.0, (packed & 255) / 255.0,
            value.Length == 7 ? 1 : (packed >> 24) / 255.0);
    }

    private readonly record struct Rgba(double Red, double Green, double Blue, double Alpha)
    {
        internal double Luminance => 0.2126 * Linear(Red) + 0.7152 * Linear(Green) + 0.0722 * Linear(Blue);

        private static double Linear(double channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

        internal Rgba Over(Rgba background)
        {
            var remaining = background.Alpha * (1 - Alpha);
            var opacity = Alpha + remaining;
            return opacity == 0 ? default : new Rgba((Red * Alpha + background.Red * remaining) / opacity,
                (Green * Alpha + background.Green * remaining) / opacity,
                (Blue * Alpha + background.Blue * remaining) / opacity, opacity);
        }
    }
}
