using System.Globalization;

namespace DiscShelf;

// Local suffixes are display hints only. Publisher patterns, download URLs,
// checksum lookups and comparisons still use the original filenames and data.
internal static class IsoNames
{
    static readonly Product[] BuiltIn = Catalog.BuiltIn.Where(p => p.FixedIso).ToArray();
    static readonly Regex Suffix = new(
        @"-(?<source>file-|saved-)?(?<day>[0-9]{4}-[0-9]{2}-[0-9]{2})(?:_(?<time>[0-9]{6}(?:[0-9]{2})?)Z|-(?<hash>[0-9a-f]{10}))\.iso\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static Product? FixedProduct(string name) =>
        name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)
            ? (Catalog.Active?.Fixed ?? BuiltIn).FirstOrDefault(p => p.Matcher.IsMatch(name)) : null;

    static (string original, string? date) Parse(string name)
    {
        if (!name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return (name, null);
        var suffix = Suffix.Match(name);
        if (!suffix.Success) return (name, null);
        string original = name[..suffix.Index] + ".iso";
        if (FixedProduct(original) == null) return (name, null);
        string day = suffix.Groups["day"].Value;
        string time = suffix.Groups["time"].Value;
        string source = suffix.Groups["source"].Value.ToLowerInvariant();
        if (source == "file-" && time == "" || source == "saved-" && time != "") return (name, null);
        string format = time.Length switch { 6 => "yyyy-MM-ddHHmmss", 8 => "yyyy-MM-ddHHmmssff", _ => "yyyy-MM-dd" };
        if (!DateTime.TryParseExact(day + time, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return (name, null);
        return (original, day);
    }

    internal static string PublisherName(string name) => Parse(name).original;
    internal static string? DisplayDate(string name) => Parse(name).date;

    static string Timed(string name, DateTime utc, bool fileDate)
    {
        string stamp = utc.ToString(utc.Millisecond < 10 ? "yyyy-MM-dd_HHmmss" : "yyyy-MM-dd_HHmmssff", CultureInfo.InvariantCulture);
        return name[..^4] + (fileDate ? "-file-" : "-") + stamp + "Z.iso";
    }

    internal static string OnDrive(Release release)
    {
        var product = FixedProduct(release.Name);
        if (product == null) return release.CacheName;
        if (product.Bazzite && release.BazziteBuild is { } build)
            return Timed(release.Name, build.UtcDateTime, false);
        if (!Regex.IsMatch(release.Hash, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z")) return release.Name;
        // Two snapshots on one date can differ. A short publisher checksum
        // distinguishes them without treating the name as verification.
        string stamp = release.FileDate is { } date
            ? date.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "saved-" + release.CheckedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return release.Name[..^4] + "-" + stamp + "-" + release.Hash[..10].ToLowerInvariant() + ".iso";
    }

    internal static string Local(FileInfo source)
    {
        if (FixedProduct(source.Name) is not { } product) return source.Name;
        if (product.Bazzite && !source.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            BazziteIso.ReadLocal(source.FullName) is { } build)
            return Timed(source.Name, build.UtcDateTime, false);
        return Timed(source.Name, source.LastWriteTimeUtc, true);
    }
}
