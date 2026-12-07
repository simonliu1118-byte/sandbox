using System.Reflection;

namespace GDriveDownloader;

/// <summary>The program's VERSION and BUILD, embedded from the project files at build time.</summary>
internal static class AppVersionInfo
{
    private static readonly Lazy<(string Version, int Build)> Current = new(Load);

    public static string Version => Current.Value.Version;
    public static int Build => Current.Value.Build;
    public static string Display => Build > 0 ? $"V{Version} Build {Build}" : $"V{Version}";

    private static (string, int) Load()
    {
        var version = ReadResource("GDriveDownloader.VERSION").Trim();
        var buildText = ReadResource("GDriveDownloader.BUILD").Trim();
        if (!System.Version.TryParse(version, out _))
        {
            throw new InvalidOperationException("Embedded VERSION is invalid.");
        }

        if (!int.TryParse(buildText, out var build) || build < 0)
        {
            throw new InvalidOperationException("Embedded BUILD is invalid.");
        }

        return (version, build);
    }

    private static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded version resource: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
