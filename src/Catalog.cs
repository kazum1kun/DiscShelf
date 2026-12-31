global using System.IO;
global using System.Net.Http;
global using System.Text.RegularExpressions;
using System.Globalization;

namespace DiscShelf;

public sealed record Product(string Id, string Title, string Edition, string Pattern, string Site, string Icon = "", bool Check = true)
{
    // Only the embedded catalog supplies native feed names and directory keys.
    internal IsoDefinition? Definition { get; init; }
    internal IndexedIso? Indexed { get; init; }
    internal string Scope { get; init; } = "";
    internal bool LocalOnly => Format=="local";
    internal string Feed { get; init; } = Id;
    internal string Variant { get; init; } = "";
    internal IReadOnlyDictionary<string,string> Sources { get; init; } = new Dictionary<string,string>();
    internal CatalogBuild? Fallback { get; init; }
    internal string Seed { get; init; } = "";
    internal string Format { get; init; } = "iso";
    internal string Versioning { get; init; } = "version";
    internal bool Archive => Format == "archiveVhd";
    internal bool Bazzite => Feed is "baz" or "baznv" or "bazdeck";
    internal bool FixedIso => Definition?.Fixed ?? Versioning == "fixed";
    internal bool CompareContent => FixedIso || Versioning == "content";
    public Regex Matcher { get; } = new(@"^(?:" + Pattern + @")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    public string VersionOf(string name)
    {
        if (Indexed is { } iso)
            return name.Equals(iso.File,StringComparison.OrdinalIgnoreCase) ? iso.Version :
                name.Equals(iso.Previous,StringComparison.OrdinalIgnoreCase) ? iso.PreviousVersion : "";
        if (Definition?.Original is { } original && original.Matcher.IsMatch(IsoNames.PublisherName(name)))
            return original.VersionOf(name);
        var m = Matcher.Match(FixedIso ? IsoNames.PublisherName(name) : name);
        if (!m.Success) return "";
        string v = m.Groups["v"].Value, build = m.Groups["b"].Value;
        if (CompareContent) return "Stable";
        if (Id is "macrium") return v.Replace('_', '.');
        // A revision of 18.0 (18-r3) predates 18.1.
        if (Feed == "zorin" && !v.Contains('.') && build.Length>0) v += ".0";
        if (Feed == "gentoo") return v[..8] + "." + v[9..15];
        if (Icon == "windows") return WindowsMedia.Parse(this, name).Version;
        return build.Length > 0 ? v + "-" + build : v;
    }
}

public static class Catalog
{
    // Swap fully validated catalogs between scans. A failed download or parse
    // never changes the set the library and Explore are using.
    internal static DefinitionSet? Active { get; set; }
    internal static DefinitionSet Current => Active ?? FullCatalog.Bundled.Set;
    public static Product[] Known => Current.Known;
    internal static Product[] BuiltIn => FullCatalog.Bundled.Set.Known;
    internal static Product BuiltInEdition(string id) => FullCatalog.Bundled.ById[id];

    public static Product Identify(string name)
    {
        string original = IsoNames.PublisherName(name);
        return Current.Identify(original) ??
            new Product("other", Path.GetFileNameWithoutExtension(name), Path.GetExtension(name).TrimStart('.').ToUpperInvariant() + " image", @"[^\\]+", "", "", false);
    }

    public static int Compare(string left, string right)
    {
        static long[] Parts(string s) => Regex.Matches(s, @"\d+").Select(x => long.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
        var a = Parts(left);
        var b = Parts(right);
        if (a.Length == 0 || b.Length == 0) throw new InvalidDataException("No comparable release number was found.");
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int diff = a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i));
            if (diff != 0) return diff;
        }
        return 0;
    }

    public static string Pretty(Product p, string v) => p.Feed switch
    {
        _ when p.Icon == "windows" => WindowsMedia.Display(v),
        "mem" or "mem-vhd" when v.Count(ch => ch == '.') == 2 => v[..v.LastIndexOf('.')] + " b" + v[(v.LastIndexOf('.') + 1)..],
        "gentoo" when v.Length >= 8 => v[..4] + "." + v[4..6] + "." + v[6..8],
        "tw" or "artix" or "void" or "calculate" or "oi" when v.Length == 8 => v[..4] + "." + v[4..6] + "." + v[6..],
        "cach" or "garuda" when v.Length == 6 => "20" + v[..2] + "." + v[2..4] + "." + v[4..],
        _ => v == "" ? "—" : v
    };
}
