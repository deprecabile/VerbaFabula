using System.Globalization;
using System.IO;
using System.Text.Json;
using VerbaFabula.Application;
using VerbaFabula.Core;

namespace VerbaFabula.Localization;

internal static class NarrativePresentation
{
    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Catalog = new(ReadNames);

    internal static IEnumerable<string> Codes => Catalog.Value.Keys;

    internal static string Name(CampaignLanguage language, string uiLanguage)
    {
        if (language.Code == "und" && language.Name is { Length: > 0 } custom) return custom;
        var names = Names(language.Code);
        return names.GetValueOrDefault(LanguageCode.Normalize(uiLanguage)) ?? names["eng"];
    }

    internal static string NativeName(string code) => Names(code)["native"];

    private static Dictionary<string, string> Names(string code) => Catalog.Value.GetValueOrDefault(code)
        ?? Catalog.Value.GetValueOrDefault(code.Split('-')[0]) ?? Catalog.Value["und"];

    internal static SettingEntry Preview(SettingEntry setting, IReadOnlyDictionary<string, string> catalog)
    {
        var prefix = $"setting.{setting.Id}.";
        return setting with
        {
            Title = catalog.GetValueOrDefault(prefix + "title", setting.Title),
            Description = catalog.GetValueOrDefault(prefix + "description", setting.Description)
        };
    }

    internal static string Month(string month, bool gregorian, CultureInfo culture)
    {
        if (!gregorian || !int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
            number is < 1 or > 12) return month;
        var format = culture.DateTimeFormat;
        if (format.Calendar is GregorianCalendar) return format.MonthGenitiveNames[number - 1];
        if (culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is not { } calendar)
            return new DateTime(2000, number, 1).ToString("MMMM", CultureInfo.InvariantCulture);
        var gregorianFormat = (DateTimeFormatInfo)format.Clone();
        gregorianFormat.Calendar = calendar;
        return gregorianFormat.MonthGenitiveNames[number - 1];
    }

    private static Dictionary<string, Dictionary<string, string>> ReadNames()
    {
        using var stream = typeof(NarrativePresentation).Assembly.GetManifestResourceStream("languages/names.json")
            ?? throw new InvalidDataException("languages/names.json");
        var names = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)
            ?? throw new InvalidDataException("languages/names.json");
        return new(names, StringComparer.OrdinalIgnoreCase);
    }
}
