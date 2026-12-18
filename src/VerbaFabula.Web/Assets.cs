using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using VerbaFabula.Core;
using VerbaFabula.Localization;

namespace VerbaFabula.Web;

public sealed partial class RemoteServer
{
    private sealed record Asset(byte[] Bytes, string Type);
    private static readonly Lazy<Dictionary<string, Asset>> Assets = new(ReadAssets);
    private WebLocalization Localization => WebLocalization.For(session.Current.UiLanguage);

    private IResult LocalizedAsset(string path)
    {
        var localization = Localization;
        var asset = Assets.Value[path];
        var content = localization.Render(Encoding.UTF8.GetString(asset.Bytes));
        return Results.Text(content, asset.Type, Encoding.UTF8);
    }

    public static void VerifyAssets()
    {
        string[] paths = ["/", "/app.css", "/web.js", "/updates.js", "/reading.js", "/notes.js", "/creator.js",
            "/palette.css", "/manifest.webmanifest", "/app-192.png", "/app-512.png",
            "/setup.html", "/setup.css", "/setup.js", "/locale.js"];
        foreach (var path in paths)
            if (!Assets.Value.TryGetValue(path, out var asset) || asset.Bytes.Length == 0)
                throw new AppException(new AppMessage("web.server.assetMissing", ("path", path)));
        _ = WebLocalization.For("eng");
        _ = NarrativePresentation.NativeName("eng");
    }

    private static Dictionary<string, Asset> ReadAssets()
    {
        var assembly = typeof(RemoteServer).Assembly;
        var assets = new Dictionary<string, Asset>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("web/", StringComparison.Ordinal)))
        {
            var type = Path.GetExtension(name) switch
            {
                ".html" => "text/html; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".webmanifest" => "application/manifest+json",
                ".png" => "image/png",
                ".svg" => "image/svg+xml",
                _ => throw new AppException(new AppMessage("web.server.assetType"))
            };
            using var input = assembly.GetManifestResourceStream(name)!;
            using var output = new MemoryStream();
            input.CopyTo(output);
            assets.Add(name[3..], new(output.ToArray(), type));
        }
        assets["/"] = assets["/index.html"];
        using var palette = assembly.GetManifestResourceStream("palette");
        var css = new StringBuilder(":root {\n");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var item in XDocument.Load(palette!).Root!.Elements())
        {
            var key = item.Attribute(x + "Key")!.Value;
            string value = item.Attribute("Color")?.Value ?? item.Value.Trim();
            if (value.StartsWith("{StaticResource ", StringComparison.Ordinal)) value = $"var(--{value[16..^1]})";
            else if (value.Length == 9) value = "#" + value[3..] + value[1..3]; // ARGB to RGBA
            css.AppendLine($"  --{key}: {value};");
        }
        assets["/palette.css"] = new(Encoding.UTF8.GetBytes(css.AppendLine("}").ToString()), "text/css; charset=utf-8");
        return assets;
    }
}
