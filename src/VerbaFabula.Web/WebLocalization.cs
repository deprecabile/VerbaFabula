using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Localization;

namespace VerbaFabula.Web;

internal sealed partial class WebLocalization(
    string code, IReadOnlyDictionary<string, string> text, IReadOnlyDictionary<string, string> fallback)
{
    private static readonly Lazy<Dictionary<string, WebLocalization>> Catalogs = new(ReadCatalogs);

    public string Code => code;
    public string Locale => Culture.Name;
    internal CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(LanguageCode.Locale(code));
    public static WebLocalization For(string code) =>
        Catalogs.Value.GetValueOrDefault(code) ?? Catalogs.Value["eng"];

    internal SettingEntry Preview(SettingEntry entry) => NarrativePresentation.Preview(entry, text);

    public string Text(string key) => text.GetValueOrDefault(key) ?? fallback.GetValueOrDefault(key) ?? key;

    public string Render(string template, string? httpsAddress = null) =>
        TemplateMarker().Replace(template, match => WebUtility.HtmlEncode(match.Groups[1].Value switch
        {
            "LANGUAGE" => Locale,
            "HTTPS_ADDRESS" => httpsAddress,
            var key => Text(key)
        }) ?? "");

    public object BrowserText(string? since, bool setup = false) => new
    {
        UiLanguage = Locale,
        Text = since == Locale ? null : text.Concat(fallback).DistinctBy(entry => entry.Key).Where(entry => setup
            ? HasPrefix(entry.Key, "web.setup.")
            : entry.Key != "web.ui.noscript" && (entry.Key == "remote.copy" || HasPrefix(entry.Key, "web.ui.") ||
                HasPrefix(entry.Key, "web.client.") || HasPrefix(entry.Key, "pg.") || HasPrefix(entry.Key, "web.error.") ||
                HasPrefix(entry.Key, "web.command.") || StateUpdates.IsPublicNoteStatus(entry.Key)))
            .ToDictionary()
    };

    private static bool HasPrefix(string key, string prefix) => key.StartsWith(prefix, StringComparison.Ordinal);

    private static Dictionary<string, WebLocalization> ReadCatalogs()
    {
        var assembly = typeof(WebLocalization).Assembly;
        using var languages = assembly.GetManifestResourceStream("localization/languages.json")!;
        var fallback = Read("eng");
        return JsonSerializer.Deserialize<string[]>(languages)!.ToDictionary(code => code,
            code => new WebLocalization(code, code == "eng" ? fallback : Read(code), fallback), StringComparer.OrdinalIgnoreCase);

        Dictionary<string, string> Read(string code)
        {
            using var catalog = assembly.GetManifestResourceStream($"localization/{code}.json")!;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(catalog)!;
        }
    }

    [GeneratedRegex(@"\{\{([a-zA-Z0-9._]+)\}\}")]
    private static partial Regex TemplateMarker();
}
