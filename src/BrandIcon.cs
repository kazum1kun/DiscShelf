using System.Diagnostics;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscShelf;

// The icon key comes from the catalog, never from an image filename or a URL.
// Decode each mark once so different editions share the same frozen artwork.
internal sealed record BrandIcon(string Color, Geometry? Shape, BitmapSource? Picture)
{
    sealed record Entry(string Color, string? Path = null, string? File = null);
    static readonly Dictionary<string, BrandIcon> icons = Load();
    public static BrandIcon? Find(string key) => icons.GetValueOrDefault(key);

    static Dictionary<string, BrandIcon> Load()
    {
        var assembly = typeof(BrandIcon).Assembly;
        using var stream = assembly.GetManifestResourceStream("DiscShelf.Icons.json");
        var entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream!)!;
        entries.Add("catalog", new("268779", "M12,1 A11,11 0 1 1 12,23 A11,11 0 1 1 12,1 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 Z"));
        entries.Add("windows", new("1571CC", "M0 0 H11 V11 H0 Z M13 0 H24 V11 H13 Z M0 13 H11 V24 H0 Z M13 13 H24 V24 H13 Z"));
        var result = new Dictionary<string, BrandIcon>();
        foreach (var (key, entry) in entries)
        {
            try
            {
                if (entry.File != null)
                {
                    using var image = assembly.GetManifestResourceStream("DiscShelf.Logos." + entry.File)
                        ?? throw new FileNotFoundException(entry.File);
                    var picture = BitmapFrame.Create(image, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    picture.Freeze();
                    result.Add(key, new(entry.Color, null, picture));
                }
                else if (entry.Path != null)
                {
                    var shape = Geometry.Parse("F1 " + entry.Path);
                    shape.Freeze();
                    result.Add(key, new(entry.Color, shape, null));
                }
            }
            catch (Exception e) when (e is FormatException or IOException or NotSupportedException or ArgumentException)
            {
                // A broken asset must not break scanning or updating the rest of the library.
                Trace.TraceWarning($"DiscShelf could not load logo '{key}': {e.Message}");
            }
        }
        return result;
    }
}
