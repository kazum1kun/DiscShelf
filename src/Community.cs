using System.Globalization;

namespace DiscShelf;

// A DistroWatch project can span several Explore cards. The first title is
// the one to feature in Popular. Other editions share the same measurements.
internal sealed record ProjectStats(string Id, string FeaturedTitle, int? Rank, int? HitsPerDay,
    decimal? Rating, int? Ratings)
{
    public string Project => Id == "opensuse" ? "openSUSE" : FeaturedTitle;
    public string Page => "https://distrowatch.com/" + Id;
    public string Reviews => "https://distrowatch.com/dwres.php?resource=ratings&distro=" + Id;
    public int Bars => Rank switch { null => 0, <= 10 => 5, <= 25 => 4, <= 50 => 3, <= 100 => 2, _ => 1 };
    public string RankLabel => Rank is int rank ? $"Popularity #{rank}" : "Unranked";
    public string Score => Rating is decimal value ? $"{value:0.00}/10" : "No ratings";
    public string Count => Ratings is int votes ? $" ({votes:N0})" : "";
    public string Description
    {
        get
        {
            if (Id == "") return $"No matching DistroWatch project in the {Community.Date} snapshot.";
            var interest = Rank is int rank
                ? $"Popularity #{rank}  ·  {HitsPerDay:N0} page hits per day over three months"
                : "No three-month page hit rank";
            var readers = Ratings is int n
                ? $"{Score} from {n:N0} reader " + (n == 1 ? "rating" : "ratings")
                : "No reader ratings in this snapshot";
            return $"DistroWatch  ·  {Project} project  ·  {Community.Date}\n{interest}\n{readers}";
        }
    }
}

internal sealed record CommunityRow(string Id, int? Rank, int? HitsPerDay, decimal? Rating, int? Ratings, string[] Titles);
internal sealed record CommunityData(DateOnly Date, CommunityRow[] Projects);

internal sealed class CommunitySnapshot
{
    internal string Date { get; }
    readonly Dictionary<string,ProjectStats> projects = new(StringComparer.Ordinal);
    internal IEnumerable<string> Titles => projects.Keys;
    internal ProjectStats For(string title) => projects.GetValueOrDefault(title, Community.Unlisted);

    internal CommunitySnapshot(CommunityData data)
    {
        if (data.Date==default || data.Projects is not { Length:>0 and <=1024 })
            throw new InvalidDataException("Expected dated community data.");
        Date = data.Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var ids = new HashSet<string>();
        foreach (var row in data.Projects)
        {
            if (row == null || string.IsNullOrEmpty(row.Id) || !Regex.IsMatch(row.Id,@"\A[a-z0-9-]{1,80}\z") ||
                !ids.Add(row.Id) || row.Titles is not { Length:>0 } ||
                (row.Rank==null)!=(row.HitsPerDay==null) || row.Rank is <=0 || row.HitsPerDay is <0 ||
                (row.Rating==null)!=(row.Ratings==null) || row.Rating is <1 or >10 || row.Ratings is <=0 ||
                (row.Rating==null && row.Rank==null))
                throw new InvalidDataException("Invalid project ranking or rating.");
            var stats = new ProjectStats(row.Id,row.Titles[0],row.Rank,row.HitsPerDay,row.Rating,row.Ratings);
            foreach (var title in row.Titles)
                if (string.IsNullOrWhiteSpace(title) || !projects.TryAdd(title,stats))
                    throw new InvalidDataException("Invalid or repeated community project.");
        }
    }
}

internal static class Community
{
    internal static readonly ProjectStats Unlisted = new("", "", null, null, null, null);
    public static string Date => Catalog.Current.Community.Date;
    public static ProjectStats For(string title) => Catalog.Current.Community.For(title);
    internal static IEnumerable<string> Titles => Catalog.Current.Community.Titles;
}
