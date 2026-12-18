using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Data;
using System.Windows.Markup;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Localization;

namespace VerbaFabula.Desktop;

internal static partial class Loc
{
    private const string Fallback = "eng";
    private const string PreferenceFile = "lingua.json";
    internal static IReadOnlyList<string> Languages { get; } = Read<string[]>("languages");
    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = Languages.ToDictionary(
        tag => tag, Read<Dictionary<string, string>>, StringComparer.OrdinalIgnoreCase);
    internal static TranslationSource Source { get; } = new();
    public static string Language { get; private set; } = Fallback;
    internal static CampaignLanguage? PreferredCampaignLanguage { get; private set; }
    internal static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo(LanguageCode.Locale(Fallback));
    internal static event EventHandler? Changed;

    [GeneratedRegex(@"\{(?<name>[\w-]+)(?::(?<format>[^{}]+))?\}")]
    private static partial Regex Placeholder();

    internal static void Initialize(string userDirectory, CultureInfo? displayCulture = null, bool persist = true)
    {
        LanguagePreference? saved = null;
        try
        {
            saved = JsonSerializer.Deserialize<LanguagePreference>(
                File.ReadAllText(Path.Combine(userDirectory, PreferenceFile)), JsonSerializerOptions.Web);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        var campaign = saved?.CampaignLanguage is { IsValid: true } valid ? valid : null;
        var known = saved?.Language is { } language ? LanguageCode.Normalize(language) : null;
        if (known is not null && Languages.Contains(known))
        {
            Apply(known, campaign);
            return;
        }

        var fallback = Match(displayCulture ?? CultureInfo.CurrentUICulture);
        if (persist)
        {
            try { Save(userDirectory, fallback, campaign); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Apply(fallback, campaign); }
        }
        else Apply(fallback, campaign);
    }

    internal static string Match(CultureInfo displayCulture)
    {
        if (LanguageCode.Normalize(displayCulture.Name) == "zho") return "zho-hans";
        for (var culture = displayCulture; culture != CultureInfo.InvariantCulture; culture = culture.Parent)
        {
            var language = LanguageCode.Normalize(culture.Name);
            if (Languages.Contains(language)) return language;
        }
        return Fallback;
    }

    internal static void Save(string userDirectory, string language, CampaignLanguage? campaign)
    {
        language = LanguageCode.Normalize(language);
        if (!Languages.Contains(language, StringComparer.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(language));
        if (campaign is { IsValid: false })
            throw new ArgumentOutOfRangeException(nameof(campaign));
        Directory.CreateDirectory(userDirectory);
        var path = Path.Combine(userDirectory, PreferenceFile);
        var temp = Path.Combine(userDirectory, $".lingua-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new LanguagePreference(language, campaign), JsonSerializerOptions.Web));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        Apply(language, campaign);
    }

    private static void Apply(string language, CampaignLanguage? campaign)
    {
        bool uiChanged = Language != language;
        if (!uiChanged && PreferredCampaignLanguage == campaign) return;
        PreferredCampaignLanguage = campaign;
        if (uiChanged)
        {
            Language = language;
            Culture = CultureInfo.GetCultureInfo(LanguageCode.Locale(language));
            Source.Refresh();
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    internal static SettingEntry Preview(SettingEntry entry) => NarrativePresentation.Preview(entry, Catalogs[Language]);

    public static string T(string key, params (string Name, object? Value)[] args) =>
        Format(key, args.ToDictionary(arg => arg.Name, arg => arg.Value, StringComparer.Ordinal));

    public static string Text(AppMessage? message)
    {
        if (message is null) return "";
        if (message.Code == "common.multiple") return string.Join(Environment.NewLine, message.Details.Select(Text));
        if (ModelCheckPresentation.Format(message, key => T(key)) is { } check) return check;
        return Format(message.Code, message.Arguments.ToDictionary(arg => arg.Key, arg => (object?)arg.Value));
    }

    private static string Format(string key, IReadOnlyDictionary<string, object?> args)
    {
        var lookup = new[] { Language, Fallback };
        var plural = args.TryGetValue("count", out var count) && count is int number
            ? key + (number == 1 ? ".one" : ".other") : key;
        foreach (var tag in lookup)
        {
            var catalog = Catalogs[tag];
            if (catalog.TryGetValue(plural, out var template) || catalog.TryGetValue(key, out template))
                return args.Count == 0 ? template : Placeholder().Replace(template, match =>
                {
                    if (!args.TryGetValue(match.Groups["name"].Value, out var value)) return match.Value;
                    return value is IFormattable formattable
                        ? formattable.ToString(match.Groups["format"].Value, Culture)
                        : Convert.ToString(value, Culture) ?? "";
                });
        }
        return key;
    }

    private static TResource Read<TResource>(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Localization.{name}.json")
            ?? throw new InvalidDataException($"Localization.{name}.json");
        return JsonSerializer.Deserialize<TResource>(stream)
            ?? throw new InvalidDataException($"Localization.{name}.json");
    }

    private sealed record LanguagePreference(string Language, CampaignLanguage? CampaignLanguage);
}

internal sealed class TranslationSource : INotifyPropertyChanged
{
    public string this[string key] => Loc.T(key);
    public string Tag => Loc.Language;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tag)));
    }
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension(string key) : MarkupExtension
{
    public Binding? Argument { get; set; }
    public string ArgumentName { get; set; } = "value";
    public bool AppendArgumentToKey { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (Argument is null)
            return new Binding($"[{key}]") { Source = Loc.Source, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);

        var binding = new MultiBinding
        {
            Mode = BindingMode.OneWay,
            Converter = new TranslationConverter(key, ArgumentName, AppendArgumentToKey)
        };
        binding.Bindings.Add(new Binding(nameof(TranslationSource.Tag)) { Source = Loc.Source });
        binding.Bindings.Add(Argument);
        return binding.ProvideValue(serviceProvider);
    }

    private sealed class TranslationConverter(string key, string name, bool append) : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values[1] == System.Windows.DependencyProperty.UnsetValue) return "";
            return append ? Loc.T(key + values[1]) : Loc.T(key, (name, values[1] is CampaignLanguage language
                ? NarrativePresentation.Name(language, Loc.Language) : values[1]));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
