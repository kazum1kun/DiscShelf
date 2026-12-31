using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscShelf;

// Only literal text and bounded numeric fields are allowed. No downloaded
// expressions, executable code, destination paths or custom regular expressions.
internal sealed class IsoDefinition
{
    public required string Id { get; init; }
    public string Title { get; init; } = "";
    public string Edition { get; init; } = "";
    public string Category { get; init; } = "";
    public string Family { get; init; } = "";
    public string Summary { get; init; } = "";
    public string Site { get; init; } = "";
    public required string File { get; init; }
    public string[] Aliases { get; init; } = [];
    public string Folders { get; init; } = "";
    public string Current { get; init; } = "";
    public string Listing { get; init; } = "";
    public string Download { get; init; } = "";
    public string Checksum { get; init; } = "";
    public int Bits { get; init; } = 256;
    public string GitHub { get; init; } = "";

    internal Product? Original { get; private set; }
    internal bool Fixed => !File.Contains("{version}");
    internal string CurrentPattern { get; private set; } = "";
    internal const string Number = @"[0-9]{1,14}(?:[._-][0-9]{1,14}){0,5}";

    static bool Text(string s, int length) => s.Length <= length && s.Trim() == s && !s.Any(char.IsControl);
    void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException($"Edition {Id}: {message}");
    }

    string Pattern(string template)
    {
        Require(template != null && template.Length <= 125 &&
            Regex.IsMatch(template, @"\A[A-Za-z0-9][A-Za-z0-9._+-]+(?:\{version\}[A-Za-z0-9._+-]*(?:\{build\}[A-Za-z0-9._+-]*)?)?\.iso\z") &&
            !template.Contains("..") && template.Contains("{version}") != Fixed &&
            !Regex.IsMatch(template, @"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])\.",RegexOptions.IgnoreCase) &&
            !template.Contains("{version}{build}"), "Use a literal ISO name or a filename with {version} and optional {build}.");
        return Regex.Escape(template!).Replace(@"\{version}", "(?<v>" + Number + ")")
            .Replace(@"\{build}", @"(?<b>[0-9]{1,14})");
    }

    internal static Uri Address(string url)
    {
        var uri = Web.Https(url);
        if (uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') || uri.Host.EndsWith(".local") ||
            uri.Host.EndsWith(".localhost") || uri.Fragment.Length != 0 ||
            url.Length > 1024 || url.Any(c=>c <= ' ' || c is '\\' or '{' or '}'))
            throw new InvalidDataException("Use a public HTTPS URL with no credentials or fragment.");
        return uri;
    }

    void CheckTemplate(string url, bool file)
    {
        if (url == "") return;
        Require(url.StartsWith("https://", StringComparison.Ordinal) &&
            !url.Split('/')[2].Contains('{'), "Placeholders can only appear in the URL path.");
        if (Folders != "") url = url.Replace("{folder}", "1");
        if (file) url = url.Replace("{file}", "test.iso");
        if (file && !Fixed) url = url.Replace("{version}", "1");
        Address(url);
    }

    internal Product Build()
    {
        Require(Regex.IsMatch(Id, @"\A[a-z0-9][a-z0-9_-]{0,63}\z") && Id != "other", "Invalid edition ID.");
        Original = Catalog.BuiltIn.SingleOrDefault(p=>p.Id == Id);
        var group = ExploreCatalog.BuiltIn.FirstOrDefault(e=>e.Editions.Contains(Original!) || e.Title == Title);
        if (Original != null)
        {
            Require(group != null && !Original.Archive && !group.MemTest && Original.Icon != "windows" &&
                Original.CompareContent == Fixed, "Only ordinary ISO editions with the same version scheme can be replaced.");
            Require((Title == "" || Title == Original.Title) && (Edition == "" || Edition == Original.Edition),
                "Keep the identity of an existing edition.");
        }
        else
        {
            Require(Title != "" && Edition != "" && group?.Archive != true && group?.MemTest != true &&
                (group != null || !Catalog.BuiltIn.Any(p=>p.Title.Equals(Title, StringComparison.OrdinalIgnoreCase))),
                "Specify a project title and edition. Reserved projects cannot be extended.");
            if (group == null)
                Require(ExploreCatalog.BuiltIn.Any(e=>e.Category == Category) && Family != "" && Family != "All families" &&
                    Summary != "" && Site != "", "New projects require a category, family, summary and website.");
        }
        Require(Text(Title, 50) && Text(Edition, 70) && Text(Family, 32) && Text(Summary, 90) &&
            Text(Category, 20) && Aliases.Length <= 8 && Bits is 256 or 512, "Check display fields, aliases and checksum type.");
        if (Site != "") Address(Site);
        CurrentPattern = Pattern(File);
        string detection = string.Join("|", new[]{ CurrentPattern }.Concat(Aliases.Select(Pattern)));
        if (Original != null) detection = Original.Pattern + "|" + detection;
        if (GitHub != "")
            Require(Current == "" && Regex.IsMatch(GitHub, @"\A[a-zA-Z0-9_-]{1,80}/[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}\z") &&
                Folders == "" && Listing == "" && Download == "" && Checksum == "" && Bits == 256,
                "GitHub releases use owner/repository and the asset’s SHA-256 digest.");
        else
        {
            Require(Regex.IsMatch(Download, @"/\{file\}(?:/download)?(?:\?[^#]+)?\z") && Checksum != "",
                "The download URL must contain /{file} or /{file}/download. Supply a checksum URL too.");
            Require(Current == "" || (!Fixed && Listing == "" && Current.Length<=194 &&
                Regex.IsMatch(Current, @"\A" + CurrentPattern + @"\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
                "The current ISO must match the filename template. Use either a current file or a listing.");
            Require(!Fixed || Listing == "", "A fixed filename needs no listing.");
            if (Folders != "") Address(Folders);
            CheckTemplate(Listing, false);
            CheckTemplate(Download, true);
            CheckTemplate(Checksum, true);
            if (!Fixed && Current == "" && Listing == "") CheckTemplate(Checksum, false);
        }
        return new Product(Id, Original?.Title ?? Title, Original?.Edition ?? Edition, detection,
            Site != "" ? Site : Original?.Site ?? group!.Editions[0].Site, group?.Icon ?? "catalog")
        {
            Feed = Original?.Bazzite == true ? Original.Feed : "catalog", Definition = this
        };
    }
}

internal sealed class DefinitionSet
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false, MaxDepth = 12
    };
    sealed record Document(int Schema, int Revision, IsoDefinition[] Editions);
    public int Revision { get; }
    public Dictionary<string,Product> Replacements { get; } = new();
    public Product[] Known { get; }
    public Product[] Fixed { get; }
    public ExploreIndex Index { get; }
    public static DefinitionSet Parse(string json)
    {
        var doc = JsonSerializer.Deserialize<Document>(json, Options);
        if (doc is not { Schema:1, Revision:>0, Editions.Length:>0 and <=512 } || doc.Editions.Any(d=>d == null))
            throw new InvalidDataException("Expected catalog schema 1, a positive revision and 1–512 editions.");
        return new DefinitionSet(doc);
    }

    DefinitionSet(Document doc)
    {
        Revision = doc.Revision;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in doc.Editions)
        {
            var product = definition.Build();
            if (!Replacements.TryAdd(product.Id, product)) throw new InvalidDataException("Duplicate edition ID: " + product.Id);
            foreach (string name in definition.Aliases.Prepend(definition.File))
            {
                string sample = name.Replace("{version}", "1.2").Replace("{build}", "1");
                if (!names.Add(name) || Catalog.BuiltIn.Any(p=>p.Id != product.Id && p.Matcher.IsMatch(sample)))
                    throw new InvalidDataException("Conflicting filename: " + name);
            }
        }
        var added = Replacements.Values.Where(p=>p.Definition!.Original == null).ToArray();
        Known = [..Catalog.BuiltIn.Select(p=>Replacements.GetValueOrDefault(p.Id,p)), ..added];
        Fixed = Known.Where(p=>p.FixedIso).ToArray();
        var entries = ExploreCatalog.BuiltIn.Select(e=>new ExploreEntry(e.Category, e.Family, e.Editions[0].Id,
            e.Summary, e.NewToExplore, e.NewlyDirect,
            [..e.Editions.Select(p=>Replacements.GetValueOrDefault(p.Id,p)), ..added.Where(p=>p.Title==e.Title)])).ToList();
        foreach (var group in added.GroupBy(p=>p.Title).Where(g=>!entries.Any(e=>e.Title==g.Key)))
        {
            var first = group.First();
            var d = first.Definition!;
            if (group.Any(p=>p.Definition!.Category!=d.Category || p.Definition.Family!=d.Family || p.Definition.Summary!=d.Summary))
                throw new InvalidDataException("Use consistent project details for " + group.Key + ".");
            entries.Add(new(d.Category,d.Family,d.Id,d.Summary,Added:true,products:group.ToArray()));
        }
        if (entries.Select(e=>e.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Count ||
            entries.Any(e=>e.Editions.Select(p=>p.Edition).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=e.Editions.Length && e.Editions.Any(p=>p.Definition!=null)))
            throw new InvalidDataException("Duplicate project or edition name.");
        Index = new(entries.ToArray());
    }

    // An ambiguous filename must never become an automatic replacement.
    internal Product? Identify(string name)
    {
        Product? found = null;
        foreach (var product in Replacements.Values)
            if (product.Matcher.IsMatch(name))
            {
                if (found != null) return null;
                found = product;
            }
        return found;
    }
}
