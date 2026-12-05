namespace GDriveDownloader;

internal static class VideoUrl
{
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
