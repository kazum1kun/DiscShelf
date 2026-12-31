using System.Text.Json;

namespace DiscShelf;

// The optional schema 2 extension carries exact, dated releases. No network
// lookups, filename wildcards or remote regular expressions are used for these.
internal sealed record IndexedIso(string Key, string Edition, string Version, string File, string Url,
    string Sha256, long Bytes, string Previous = "", string PreviousVersion = "");

internal sealed record DirectoryProject(string Id, string Title, string Category, string Family,
    string Summary, string Site, int? Rank, int? HitsPerDay, decimal? Rating, int? Ratings,
    string DistroScope = "", IndexedIso[]? Images = null)
{
    internal const string Extension = "distrowatch";
    internal CommunityRow Stats => new(Id,Rank,HitsPerDay,Rating,Ratings,[Title]);

    static bool ValidText(string s,int limit) => !string.IsNullOrWhiteSpace(s) && s.Length<=limit &&
        s==s.Trim() && !s.Any(char.IsControl);
    static bool Key(string s) => !string.IsNullOrEmpty(s) && Regex.IsMatch(s,@"\A[a-z0-9][a-z0-9-]{0,47}\z");
    internal static bool FileName(string name) => !string.IsNullOrEmpty(name) &&
        Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9_+(). -]{1,190}\.iso\z") &&
        !name.Contains("..") && !Regex.IsMatch(name,@"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])\.",RegexOptions.IgnoreCase);

    internal static DirectoryProject[] Read(Dictionary<string,JsonElement>? extensions)
    {
        if (extensions==null || !extensions.TryGetValue(Extension,out var json)) return [];
        var list=json.Deserialize<DirectoryProject[]>(DefinitionSet.Options);
        if (list is not { Length:<=1024 } || list.Any(p=>p==null))
            throw new InvalidDataException("Invalid DistroWatch directory.");
        return list;
    }

    internal ExploreEntry Build(List<Product> products, Dictionary<string,Product>? previous,
        HashSet<string> files, Product[] native)
    {
        if (!Key(Id) || !ValidText(Title,60) || !ValidText(Family,32) || Family=="All families" ||
            !ValidText(Category,20) || Category=="All" || !ValidText(Summary,112) ||
            DistroScope!="" && !Key(DistroScope) || Images is { Length: > 32 })
            throw new InvalidDataException("Invalid directory entry for "+Id+".");
        IsoDefinition.Address(Site);
        var editions=new List<Product>();
        void Add(Product item)
        {
            if (previous?.TryGetValue(item.Id,out var old)==true &&
                old.Title==item.Title && old.Site==item.Site && old.Indexed==item.Indexed &&
                old.Scope==item.Scope && old.Format==item.Format) item=old;
            products.Add(item);
            editions.Add(item);
        }
        void ValidateName(string name)
        {
            if (!FileName(name) || !files.Add(name) || native.Any(p=>p.Matcher.IsMatch(name)))
                throw new InvalidDataException("Conflicting or invalid indexed filename for "+Title+": "+name);
        }
        if (Images is not { Length:>0 })
        {
            // Local labels can only be chosen explicitly. Nothing matches by accident.
            Add(new Product("dw-"+Id,Title,"Local ISO","(?!)",Site,"catalog",false)
                { Format="local", Scope=DistroScope });
        }
        else
        {
            var labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var image in Images)
            {
                if (image==null || DistroScope=="" || !Key(image.Key) || !ValidText(image.Edition,64) ||
                    !labels.Add(image.Edition) || !ValidText(image.Version,50) ||
                    image.Bytes is <1_048_576 or >100_000_000_000 ||
                    image.Sha256 is not {Length:64} || !Regex.IsMatch(image.Sha256,@"\A[0-9a-f]{64}\z") ||
                    (image.Previous=="")!=(image.PreviousVersion==""))
                    throw new InvalidDataException("Invalid indexed ISO for "+Title+".");
                var url=IsoDefinition.Address(image.Url);
                if (!url.IsDefaultPort || url.Query!="" ||
                    !Uri.UnescapeDataString(url.AbsolutePath).EndsWith("/"+image.File,StringComparison.Ordinal))
                    throw new InvalidDataException("Expected an exact ISO URL for "+Title+".");
                ValidateName(image.File);
                var pattern=Regex.Escape(image.File);
                if (image.Previous!="")
                {
                    if(!ValidText(image.PreviousVersion,50) || image.PreviousVersion==image.Version)
                        throw new InvalidDataException("Invalid previous release of "+Title+".");
                    ValidateName(image.Previous);
                    pattern+="|"+Regex.Escape(image.Previous);
                }
                string id="dw-"+Id+"-"+image.Key;
                if(id.Length>64) throw new InvalidDataException("Invalid edition key for "+Title+".");
                Add(new Product(id,Title,image.Edition,pattern,Site,"catalog")
                    { Feed="indexed", Indexed=image, Scope=DistroScope, Seed=image.File });
            }
        }
        return new(Category,Family,Summary,editions.ToArray(),Added:true);
    }
}
