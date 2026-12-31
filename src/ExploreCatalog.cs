namespace DiscShelf;

// Browse locally. Resolve an exact release only when someone chooses an edition.
internal sealed class ExploreEntry(string category, string family, string summary,
    Product[] products, bool Added=false, ProjectStats? stats=null)
{
    public string Category { get; } = category;
    public string Family { get; } = family;
    public string Summary { get; } = summary;
    public bool NewToExplore { get; } = Added;
    public Product[] Editions { get; } = products;
    public bool LocalOnly => Editions[0].LocalOnly;
    public bool Archive => Editions[0].Archive;
    public bool MemTest => Editions[0].Id is "mem" or "mem-vhd";
    public static bool FixedVhd(Product product) => product.Format is "vhd" or "archiveVhd";

    // A single project can offer both an ISO and a fixed VHD. Keep the card,
    // search, cache badge and drive ownership scoped to the selected format.
    public ExploreEntry? ForFormat(bool vhd)
    {
        if (LocalOnly) return null;
        var choices = Editions.Where(p => FixedVhd(p) == vhd).ToArray();
        if (choices.Length == 0) return null;
        if (choices.Length == Editions.Length) return this;
        return new ExploreEntry(Category, Family, Summary, choices, NewToExplore, Stats);
    }
    public string Title => Editions[0].Title;
    public ProjectStats Stats { get; } = stats ?? Community.Unlisted;
    public string Icon => Editions[0].Icon;
    string Searchable => Title+" "+Category+" "+Family+" "+Summary+" "+Stats.Id+" "+Editions[0].Scope;
    public Product? Match(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Editions[0];
        var terms=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        string project=Searchable;
        return Editions.Where(p=>terms.All(term=>(project+" "+Label(p)).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p=>terms.Count(term=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault();
    }
    public bool IsEditionSearch(string text) =>
        text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(term=>
            !Title.Contains(term,StringComparison.OrdinalIgnoreCase) &&
            Editions.Any(p=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)) &&
            (!MemTest || Editions.Any(p=>!Label(p).Contains(term,StringComparison.OrdinalIgnoreCase))));
    public static string Label(Product p) => p.Id is "ubuntu" or "ubserver" ? "LTS · " + p.Edition : p.Edition;
}

internal static class ExploreCatalog
{
    internal static ExploreEntry[] BuiltIn => FullCatalog.Bundled.Set.Index.Entries;

    public static string PopularSource => $"DistroWatch Top 500  ·  Three-month page hits and reader ratings  ·  {Community.Date}";
    static ExploreIndex Index => Catalog.Current.Index;
    public static ExploreEntry[] Entries => Index.Entries;
    public static readonly string[] Collections = ["All projects","New to Explore","Popular","ISO images","Fixed VHDs"];
    public static IEnumerable<ExploreEntry> Browse(string? collection) => collection switch
    {
        "New to Explore" => Entries.Where(e=>e.NewToExplore),
        "Popular" => Index.Popular,
        "ISO images" => Index.IsoEntries,
        "Fixed VHDs" => Index.VhdEntries,
        _ => Entries
    };

    public static string[] Categories => Index.Categories;
    public static string[] Families => Index.Families;
    static Dictionary<string,Product> Products => Index.Products;
    internal static Product? IsoEdition(string id) =>
        Products.TryGetValue(id, out var product) && !ExploreEntry.FixedVhd(product) ? product : null;
    internal static Product? ImageEdition(string id) => Products.GetValueOrDefault(id);
    public static bool Supports(Product product) => Products.GetValueOrDefault(product.Id) == product;
    public static bool CanAdd(Release release) => release.ExploreId is { } id &&
        Products.TryGetValue(id, out var product) && product.Matcher.IsMatch(release.Name) &&
        !product.LocalOnly && (product.Indexed is not { } image ||
            release.DistroScope==product.Scope && release.Name==image.File && release.Url==image.Url &&
            release.Hash==image.Sha256 && release.Size==image.Bytes) &&
        product.VersionOf(release.Name) == release.Version && release.Available &&
        release.Windows == null && (id is "mem" or "mem-vhd"
            ? release.Package is { } package && !release.AsVhd && package.Vhd == (id == "mem-vhd") && package.Matches(release)
            : release.Package == null && release.ValidImage);
}

internal sealed class ExploreIndex(ExploreEntry[] entries)
{
    public ExploreEntry[] Entries { get; } = entries;
    public string[] Categories { get; } = entries.Select(e=>e.Category).Distinct().Prepend("All").ToArray();
    public string[] Families { get; } = entries.Select(e=>e.Family).Distinct().Order().Prepend("All families").ToArray();
    public ExploreEntry[] IsoEntries { get; } = entries.Select(e=>e.ForFormat(false)).OfType<ExploreEntry>().ToArray();
    public ExploreEntry[] VhdEntries { get; } = entries.Select(e=>e.ForFormat(true)).OfType<ExploreEntry>().ToArray();
    public ExploreEntry[] Popular { get; } = entries.Where(e=>e.Stats.Rank is >0 and <=500 && e.Title==e.Stats.FeaturedTitle)
        .OrderBy(e=>e.Stats.Rank).ToArray();
    public Dictionary<string,Product> Products { get; } = entries.SelectMany(e=>e.Editions).ToDictionary(p=>p.Id);
}
