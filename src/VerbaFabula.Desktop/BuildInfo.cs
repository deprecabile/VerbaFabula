using System.Reflection;
using VerbaFabula.Updates;

namespace VerbaFabula.Desktop;

internal sealed record BuildInfo(Version? Release, string Display)
{
    internal static BuildInfo Current { get; } = Read();

    private static BuildInfo Read()
    {
        var assembly = typeof(App).Assembly;
        var tag = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "ReleaseVersion")?.Value;
        if (UpdateChecker.ParseVersion(tag) is { } version)
            return new(version, version.ToString());

        var product = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var commit = product?.Split('+', 2).ElementAtOrDefault(1);
        return new(null, commit is { Length: >= 7 } && commit.All(char.IsAsciiHexDigit)
            ? $"DEV · {commit[..7]}" : "DEV");
    }
}
