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

internal static class Community
{
    static readonly ProjectStats Unlisted = new("", "", null, null, null, null);
    static readonly Dictionary<string,ProjectStats> Projects = new(StringComparer.Ordinal);
    public static string Date { get; }
    public static ProjectStats For(string title) => Projects.GetValueOrDefault(title, Unlisted);
    internal static IEnumerable<string> Titles => Projects.Keys;

    static Community()
    {
        var culture = CultureInfo.InvariantCulture;
        using var stream = typeof(Community).Assembly.GetManifestResourceStream("DiscShelf.Community.tsv")!;
        using var reader = new StreamReader(stream);
        var stamp = reader.ReadLine()!.Split('\t')[1];
        Date = DateOnly.ParseExact(stamp, "yyyy-MM-dd", culture).ToString("d MMM yyyy", culture);
        reader.ReadLine(); // Column names
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            int? Number(int index) => fields[index] == "" ? null : int.Parse(fields[index], culture);
            var titles = fields[5].Split('|');
            var stats = new ProjectStats(fields[0], titles[0], Number(1), Number(2),
                fields[3] == "" ? null : decimal.Parse(fields[3], culture), Number(4));
            foreach (var title in titles) Projects.Add(title, stats);
        }
    }
}
