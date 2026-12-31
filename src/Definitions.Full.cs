using System.Text.Json;

namespace DiscShelf;

internal sealed record CatalogBuild(string Name, long Bytes, DateOnly Date);
internal sealed record WindowsReference(string Name, long Bytes, string Sha256, string Record, string FilePage, string Folder);

// The assembly is the authority for native matchers and protocol handlers.
// Remote files may move ordinary release sources and add declarative ISO rules.
// Never compile a publisher-supplied regular expression.
internal sealed class FullCatalog
{
    sealed record Native(string Id, string Title, string Edition, string Pattern, string Site,
        string Icon, string Feed, string Variant = "", bool Check = true, string Seed = "",
        string Format = "iso", string Versioning = "version", CatalogBuild? Fallback = null);
    // Accept the retired flag in saved and signed schema 2 catalogs. It no longer affects Explore.
    sealed record Project(string Category, string Family, string Summary, string[] Editions,
        bool Added = false, bool NowDirect = false);
    sealed record Document(int Schema, int Revision, Native[] Editions, Project[] Projects,
        Dictionary<string,Dictionary<string,string>> Sources, CommunityData Community, WindowsReference[] WindowsArchive,
        IsoDefinition[] Rules,
        Dictionary<string,JsonElement>? Extensions = null);

    static readonly Lazy<FullCatalog> Embedded = new(() => Read(EmbeddedJson(), null));
    internal static FullCatalog Bundled => Embedded.Value;
    internal static string EmbeddedJson()
    {
        using var stream = typeof(FullCatalog).Assembly.GetManifestResourceStream("DiscShelf.Catalog.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static DefinitionSet Parse(string json) => Read(json, Bundled).Set;
    static FullCatalog Read(string json, FullCatalog? baseline)
    {
        var doc = JsonSerializer.Deserialize<Document>(json, DefinitionSet.Options);
        if (doc is not { Schema:2, Revision:>0, Editions.Length:>0 and <=1024, Projects.Length:>0 and <=512,
            Sources.Count:>0, Community.Projects:not null, WindowsArchive.Length:>0, Rules.Length:<=512 } || doc.Rules.Any(r=>r==null))
            throw new InvalidDataException("Expected a complete schema 2 catalog with a positive revision.");
        if (baseline != null && doc.Revision < baseline.Set.Revision)
            throw new InvalidDataException("This catalog predates the one included with DiscShelf.");
        return new(doc,baseline);
    }

    readonly Document document;
    internal Dictionary<string,Product> ById { get; } = new(StringComparer.Ordinal);
    internal DefinitionSet Set { get; }
    internal WindowsReference[] WindowsArchive => document.WindowsArchive;

    static bool Label(string text, int limit) => !string.IsNullOrWhiteSpace(text) &&
        text.Length<=limit && text.Trim()==text && !text.Any(char.IsControl);
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    static void CheckSources(Document doc, Document? original)
    {
        if (original != null)
            Require(doc.Sources.Count == original.Sources.Count, "Incompatible catalog sources.");
        foreach (var (feed, links) in doc.Sources)
        {
            if (links == null || links.Count == 0 || !doc.Editions.Any(e=>e?.Feed==feed))
                throw new InvalidDataException("Missing or unused catalog source: " + feed);
            var expected = original?.Sources.GetValueOrDefault(feed);
            if (original != null && (expected == null || !expected.Keys.ToHashSet().SetEquals(links.Keys)))
                throw new InvalidDataException("Unsupported source fields for " + feed + ".");
            foreach (var (key, value) in links)
            {
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Missing source for " + feed + ".");
                if (key == "gitHub")
                    Require(IsoDefinition.Repository(value), "Expected a GitHub owner and repository.");
                else
                {
                    var address = IsoDefinition.Address(value);
                    if (key=="manifest")
                        Require(address.Query=="" && !address.AbsolutePath.EndsWith('/'), "Expected a checksum file URL.");
                }
            }
        }
    }

    FullCatalog(Document doc, FullCatalog? baseline)
    {
        document = doc;
        CheckSources(doc,baseline?.document);
        if (baseline != null)
        {
            Require(doc.Editions.Length == baseline.ById.Count, "Keep all native editions. Add new ISOs in rules.");
            Require(doc.WindowsArchive.SequenceEqual(baseline.WindowsArchive), "Keep the verified Windows archive unchanged.");
        }
        for (int i=0; i<doc.Editions.Length; i++)
        {
            var row = doc.Editions[i];
            if (row == null || !Label(row.Id,64) || !Label(row.Title,50) || !Label(row.Edition,70) ||
                !Label(row.Icon,64) || !Label(row.Feed,64) || !Label(row.Pattern,1500) ||
                row.Format is not ("iso" or "vhd" or "archiveVhd") || row.Versioning is not ("version" or "fixed" or "content"))
                throw new InvalidDataException("Invalid native edition at position " + (i+1) + ".");
            IsoDefinition.Address(row.Site);
            var links = doc.Sources.GetValueOrDefault(row.Feed) ?? [];
            Product product;
            if (baseline == null)
            {
                product = new(row.Id,row.Title,row.Edition,row.Pattern,row.Site,row.Icon,row.Check)
                {
                    Feed=row.Feed, Variant=row.Variant, Sources=links, Seed=row.Seed,
                    Format=row.Format, Versioning=row.Versioning, Fallback=row.Fallback
                };
                Require(row.Seed=="" || product.Matcher.IsMatch(row.Seed), "Invalid initial filename for " + row.Id);
            }
            else
            {
                // Match order breaks ties for old filenames. Reuse the exact embedded
                // matcher and only accept the editable fields of a known handler.
                var original = baseline.document.Editions[i];
                Require(row with { Site=original.Site, Fallback=original.Fallback } == original,
                    "Incompatible native edition " + row.Id + ". Use rules for filename changes and new editions.");
                product = baseline.ById[row.Id];
                if (product.Site!=row.Site || links.Any(kv=>product.Sources[kv.Key]!=kv.Value))
                {
                    Require(product.Check && product.Icon!="windows" && !product.Archive &&
                        product.Feed is not ("mem" or "mem-vhd" or "unraid-iso" or "big" or "q4" or "pcl" or "pika" or "gnomeos"),
                        "This installer requires its original publisher: " + row.Id);
                    product = product with { Site=row.Site, Sources=links };
                }
            }
            if (row.Feed=="pika")
            {
                Require(row.Fallback is { Name.Length:>0 and <=194, Bytes:>1_048_576 and <100_000_000_000 } build &&
                    build.Date!=default && product.Matcher.IsMatch(build.Name), "Invalid PikaOS fallback build.");
                if (product.Fallback!=row.Fallback) product = product with { Fallback=row.Fallback };
            }
            else Require(row.Fallback == null, "Unexpected fallback build.");
            Require(ById.TryAdd(row.Id,product), "Duplicate native edition " + row.Id);
        }

        var entries = new List<ExploreEntry>();
        var seen = new HashSet<string>();
        foreach (var project in doc.Projects)
        {
            if (project == null || !Label(project.Category,20) || project.Category=="All" ||
                !Label(project.Family,32) || project.Family=="All families" || !Label(project.Summary,90) ||
                project.Editions is not {Length:>0} || project.Editions.Any(id=>id==null || !ById.ContainsKey(id) || !seen.Add(id)))
                throw new InvalidDataException("Missing, duplicate or invalid Explore edition.");
            var members = project.Editions.Select(id=>ById[id]).ToArray();
            Require(members.All(p=>p.Title==members[0].Title), "A project can only contain its own editions.");
            entries.Add(new(project.Category,project.Family,project.Summary,members,project.Added));
        }
        if (baseline != null)
            Require(seen.SetEquals(baseline.document.Projects.SelectMany(e=>e.Editions)), "Keep all Explore projects and editions.");
        var directory=DirectoryProject.Read(doc.Extensions);
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var native=ById.Values.ToArray();
        var products=native.ToList();
        foreach(var item in directory)
        {
            if (item.Category!="Other" && !entries.Any(e=>e.Category==item.Category))
                throw new InvalidDataException("Unknown category for "+item.Title+".");
            entries.Add(item.Build(products,baseline?.Set.Index.Products,files,native));
        }
        if (products.Count>4096 || products.Select(p=>p.Id).Distinct().Count()!=products.Count)
            throw new InvalidDataException("Invalid or repeated directory edition.");
        var community = doc.Community with { Projects=[..doc.Community.Projects, ..directory.Select(p=>p.Stats)] };
        Set = new DefinitionSet(doc.Revision, doc.Rules, products.ToArray(), entries.ToArray(), new CommunitySnapshot(community), full:true);
        if (directory.Length>0 && !Set.Index.Popular.Select(e=>e.Stats.Rank!.Value).SequenceEqual(Enumerable.Range(1,500)))
            throw new InvalidDataException("Expected one project for each DistroWatch rank from 1 to 500.");
    }
}
