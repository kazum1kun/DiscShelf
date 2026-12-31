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

    internal static bool Repository(string value) =>
        Regex.IsMatch(value, @"\A[a-zA-Z0-9_-]{1,80}/[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}\z");

    internal Product Build(Product[] products, ExploreEntry[] projects)
    {
        Require(Regex.IsMatch(Id, @"\A[a-z0-9][a-z0-9_.-]{0,63}\z") && !Id.Contains("..") && Id != "other", "Invalid edition ID.");
        Original = products.SingleOrDefault(p=>p.Id == Id);
        var group = projects.FirstOrDefault(e=>e.Editions.Contains(Original!) || e.Title == Title);
        if (Original != null)
        {
            Require(group != null && !Original.Archive && !Original.LocalOnly && Original.Indexed==null && !group.MemTest && Original.Icon != "windows" &&
                Original.CompareContent == Fixed, "Only ordinary ISO editions with the same version scheme can be replaced.");
            Require((Title == "" || Title == Original.Title) && (Edition == "" || Edition == Original.Edition),
                "Keep the identity of an existing edition.");
        }
        else
        {
            Require(Title != "" && Edition != "" && group?.Archive != true && group?.MemTest != true &&
                (group != null || !products.Any(p=>p.Title.Equals(Title, StringComparison.OrdinalIgnoreCase))),
                "Specify a project title and edition. Reserved projects cannot be extended.");
            if (group == null)
                Require(projects.Any(e=>e.Category == Category) && Family != "" && Family != "All families" &&
                    Summary != "" && Site != "", "New projects require a category, family, summary and website.");
        }
        Require(Text(Title, 50) && Text(Edition, 70) && Text(Family, 32) && Text(Summary, 90) &&
            Text(Category, 20) && Aliases.Length <= 8 && Bits is 256 or 512, "Check display fields, aliases and checksum type.");
        if (Site != "") Address(Site);
        CurrentPattern = Pattern(File);
        string detection = string.Join("|", new[]{ CurrentPattern }.Concat(Aliases.Select(Pattern)));
        if (Original != null) detection = Original.Pattern + "|" + detection;
        if (GitHub != "")
            Require(Current == "" && Repository(GitHub) &&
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
    public bool Full { get; }
    internal CommunitySnapshot Community { get; }
    public string Summary => $"Revision {Revision}   ·   {Index.Entries.Length} projects   ·   {Known.Count(p=>!p.LocalOnly)} images";
    readonly Product[] originals;
    readonly Dictionary<string,Product> indexed = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,Product> Replacements { get; } = new();
    public Product[] Known { get; }
    public Product[] Fixed { get; }
    public ExploreIndex Index { get; }
    internal IEnumerable<Product> ChangedFrom(DefinitionSet previous)
    {
        var before = previous.Known.ToDictionary(p=>p.Id);
        return Known.Where(p=>!before.TryGetValue(p.Id, out var old) ||
            p.Site!=old.Site || p.Fallback!=old.Fallback || p.Indexed!=old.Indexed || p.Scope!=old.Scope || p.Sources.Count!=old.Sources.Count ||
            p.Sources.Any(s=>old.Sources.GetValueOrDefault(s.Key)!=s.Value) ||
            JsonSerializer.Serialize(p.Definition,Options)!=JsonSerializer.Serialize(old.Definition,Options));
    }

    internal IEnumerable<string> ProjectChanges(DefinitionSet previous)
    {
        var before = previous.Index.Entries.ToDictionary(e=>e.Title);
        foreach (var entry in Index.Entries)
            if (before.TryGetValue(entry.Title,out var old) && (entry.Stats!=old.Stats || entry.Summary!=old.Summary || entry.Family!=old.Family ||
                entry.Category!=old.Category || entry.NewToExplore!=old.NewToExplore ||
                !entry.Editions.Select(p=>p.Id).SequenceEqual(old.Editions.Select(p=>p.Id))))
                yield return entry.Title;
    }

    public static DefinitionSet Parse(string json)
    {
        using var header = JsonDocument.Parse(json, new() { MaxDepth=12, AllowDuplicateProperties=false });
        if (header.RootElement.ValueKind==JsonValueKind.Object && header.RootElement.TryGetProperty("schema", out var schema)
            && schema.ValueKind==JsonValueKind.Number && schema.TryGetInt32(out var version) && version==2)
            return FullCatalog.Parse(json);
        var doc = JsonSerializer.Deserialize<Document>(json, Options);
        if (doc is not { Schema:1, Revision:>0, Editions.Length:>0 and <=512 } || doc.Editions.Any(d=>d == null))
            throw new InvalidDataException("Expected a schema 1 or 2 catalog with a positive revision.");
        return new DefinitionSet(doc.Revision,doc.Editions,Catalog.BuiltIn,ExploreCatalog.BuiltIn,FullCatalog.Bundled.Set.Community,full:false);
    }

    internal DefinitionSet(int revision, IsoDefinition[] rules, Product[] products, ExploreEntry[] projects,
        CommunitySnapshot community, bool full)
    {
        Revision = revision;
        Full = full;
        Community = community;
        originals = products.Where(p=>p.Indexed==null && !p.LocalOnly).ToArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in rules)
        {
            var product = definition.Build(products,projects);
            if (!Replacements.TryAdd(product.Id, product)) throw new InvalidDataException("Duplicate edition ID: " + product.Id);
            foreach (string name in definition.Aliases.Prepend(definition.File))
            {
                string sample = name.Replace("{version}", "1.2").Replace("{build}", "1");
                if (!names.Add(name) || originals.Any(p=>p.Id != product.Id && p.Matcher.IsMatch(sample)))
                    throw new InvalidDataException("Conflicting filename: " + name);
            }
        }
        var added = Replacements.Values.Where(p=>p.Definition!.Original == null).ToArray();
        // Existing user rules can already cover a newly indexed file (e.g. Debian Edu).
        // Preserve those rules. An overlapping snapshot must never compete for replacement.
        var active=new Dictionary<string,Product>(Replacements);
        foreach(var p in products)
        {
            if (p.Indexed is not { } image) continue;
            if (Replacements.Values.Any(rule=>rule.Matcher.IsMatch(image.File) ||
                image.Previous!="" && rule.Matcher.IsMatch(image.Previous)))
            {
                active.Add(p.Id,new Product(p.Id,p.Title,p.Edition,"(?!)",p.Site,p.Icon,false){Format="local",Scope=p.Scope});
                continue;
            }
            indexed.Add(image.File,p);
            if (image.Previous!="") indexed.Add(image.Previous,p);
        }
        Known = [..products.Select(p=>active.GetValueOrDefault(p.Id,p)), ..added];
        Fixed = Known.Where(p=>p.FixedIso).ToArray();
        var entries=new List<ExploreEntry>();
        foreach (var project in projects)
        {
            var choices=project.Editions.Select(p=>active.GetValueOrDefault(p.Id,p))
                .Concat(added.Where(p=>p.Title==project.Title)).ToArray();
            if (choices.Any(p=>!p.LocalOnly)) choices=choices.Where(p=>!p.LocalOnly).ToArray();
            entries.Add(new(project.Category,project.Family,project.Summary,choices,project.NewToExplore,community.For(project.Title)));
        }
        foreach (var group in added.GroupBy(p=>p.Title).Where(g=>!entries.Any(e=>e.Title==g.Key)))
        {
            var first = group.First();
            var d = first.Definition!;
            if (group.Any(p=>p.Definition!.Category!=d.Category || p.Definition.Family!=d.Family || p.Definition.Summary!=d.Summary))
                throw new InvalidDataException("Use consistent project details for " + group.Key + ".");
            entries.Add(new(d.Category,d.Family,d.Summary,group.ToArray(),Added:true,stats:community.For(group.Key)));
        }
        if (entries.Select(e=>e.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Count ||
            entries.Any(e=>e.Editions.Select(p=>p.Edition).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=e.Editions.Length && e.Editions.Any(p=>p.Definition!=null)))
            throw new InvalidDataException("Duplicate project or edition name.");
        if (community.Titles.Except(entries.Select(e=>e.Title)).Any())
            throw new InvalidDataException("A community rating references a missing Explore project.");
        Index = new(entries.ToArray());
        foreach (var local in Known.Where(p=>p.LocalOnly)) Index.Products.TryAdd(local.Id,local);
    }

    // An ambiguous filename must never become an automatic replacement.
    internal Product? Identify(string name)
    {
        if (indexed.TryGetValue(name,out var exact)) return exact;
        var native = originals.FirstOrDefault(p=>p.Matcher.IsMatch(name));
        if (native != null) return Replacements.GetValueOrDefault(native.Id, native);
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
