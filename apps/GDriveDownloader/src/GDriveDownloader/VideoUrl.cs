using System.Security.Cryptography;

namespace GDriveDownloader;

internal static class VideoUrl
{
    private const string PlayerClientVersion = "1.20261201.11.00";
    private const string CpnAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    /// <summary>
    /// Turns a playback-API videoplayback URL into the request the Drive player
    /// itself sends (the URL the user copies from DevTools). With these unsigned
    /// player parameters Google answers with a short text body holding a
    /// redirected URL (cms_redirect, often a nearby cache server); without them it
    /// serves from the origin server, which paced downloads to ~2x the bitrate.
    /// </summary>
    public static string AsPlayerRequest(string url)
    {
        if (!url.Contains("videoplayback", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("&alr=", StringComparison.Ordinal))
        {
            return url;
        }

        var cpn = string.Create(16, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = CpnAlphabet[RandomNumberGenerator.GetInt32(CpnAlphabet.Length)];
            }
        });

        var separator = url.Contains('?') ? "&" : "?";
        return $"{url}{separator}alr=yes&cpn={cpn}&c=WEB_EMBEDDED_PLAYER&cver={PlayerClientVersion}&rn=1&rbuf=0&srfvp=1";
    }

    /// <summary>The media duration Google puts in the URL ("dur=7415.800"), if present.</summary>
    public static double? DurationSeconds(string url)
    {
        var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]dur=([0-9]+(?:\.[0-9]+)?)");
        return match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? seconds
            : null;
    }

    /// <summary>
    /// Strips only the "range" and "ump" query parameters (the user's manual
    /// step); every other parameter, including rn/rbuf, is kept verbatim.
    /// </summary>
    public static string Clean(string url)
    {
        var separatorIndex = url.IndexOf('?');
        if (separatorIndex < 0)
        {
            return url;
        }

        var baseUrl = url[..separatorIndex];
        var query = url[(separatorIndex + 1)..];
        var keptParams = new List<string>();

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = pair.Split('=', 2)[0];
            if (name is "range" or "ump")
            {
                continue;
            }

            keptParams.Add(pair);
        }

        return keptParams.Count > 0 ? $"{baseUrl}?{string.Join('&', keptParams)}" : baseUrl;
    }
}
