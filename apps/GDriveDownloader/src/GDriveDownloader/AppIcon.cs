namespace GDriveDownloader;

/// <summary>
/// The application icon, embedded as a resource by CI from
/// assets/GDriveDownloader.svg. Null in local builds that have no generated ICO.
/// </summary>
internal static class AppIcon
{
    private static readonly Lazy<Icon?> Cached = new(() =>
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("GDriveDownloader.ico");
        return stream is null ? null : new Icon(stream);
    });

    public static Icon? Value => Cached.Value;

    public static void Apply(Form form)
    {
        if (Value != null)
        {
            form.Icon = Value;
        }
    }

    public static Bitmap? CreateBitmap(int size)
    {
        return Value is null ? null : new Icon(Value, size, size).ToBitmap();
    }
}
