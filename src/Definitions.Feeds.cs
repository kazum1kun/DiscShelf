using System.Text.Json;

namespace DiscShelf;

public sealed partial class Feeds
{
    async Task<(string Url, string Hash)> ResolveDefinition(Product product, IsoDefinition rule)
    {
        // Older names are for recognizing files on disk, not choosing downloads.
        var filename = new Regex(@"\A" + rule.CurrentPattern + @"\z", Flags, TimeSpan.FromMilliseconds(200));
        if (rule.GitHub.Length != 0)
        {
            string repo = rule.GitHub;
            using var doc = JsonDocument.Parse(await Get("https://api.github.com/repos/" + repo + "/releases/latest"));
            var root = doc.RootElement;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
                throw new InvalidDataException("A published stable GitHub release is required.");
            var assets = root.GetProperty("assets").EnumerateArray()
                .Where(a=>filename.IsMatch(a.GetProperty("name").GetString()!)).ToArray();
            string selected = Maximum(assets.Select(a=>a.GetProperty("name").GetString()!), product.VersionOf);
            var asset = assets.Single(a=>a.GetProperty("name").GetString()==selected);
            var url = asset.GetProperty("browser_download_url").GetString()!;
            var digest = asset.GetProperty("digest").GetString();
            if (!url.StartsWith("https://github.com/" + repo + "/releases/download/", StringComparison.OrdinalIgnoreCase) ||
                !url.EndsWith("/" + selected, StringComparison.Ordinal) || digest == null ||
                !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
                throw new InvalidDataException("The GitHub asset or SHA-256 digest is missing.");
            IsoDefinition.Address(url);
            return (url, digest[7..]);
        }

        string folder = "";
        if (rule.Folders.Length != 0)
        {
            var links = Regex.Matches(await Get(rule.Folders), @"href\s*=\s*[""'](" + IsoDefinition.Number + @")/[""']",
                Flags, TimeSpan.FromSeconds(2));
            folder = Maximum(links.Select(m=>m.Groups[1].Value), n=>n);
        }
        string Expand(string url) => url.Replace("{folder}",folder);
        string name = rule.Current != "" ? rule.Current : rule.File;
        if (!rule.Fixed && rule.Current == "")
        {
            var listing = await Get(Expand(rule.Listing == "" ? rule.Checksum : rule.Listing));
            var candidates = Regex.Matches(listing, @"(?<![a-z0-9_.+-])" + rule.CurrentPattern + @"(?![a-z0-9_.+-])",
                Flags, TimeSpan.FromSeconds(2));
            name = Maximum(candidates.Select(m=>m.Value).Distinct(), product.VersionOf);
        }
        var version = filename.Match(name).Groups["v"].Value;
        string Link(string url) => Expand(url).Replace("{version}",version).Replace("{file}",name);
        string download = Link(rule.Download), manifest = Link(rule.Checksum);
        IsoDefinition.Address(download);
        IsoDefinition.Address(manifest);
        string body = await Get(manifest);
        // A plain digest without a filename is safe only for a per-file sidecar.
        if (!rule.Checksum.Contains("{file}") && Regex.IsMatch(body.Trim(), @"\A[0-9a-fA-F]+\z"))
            throw new InvalidDataException("Expected a checksum listing that identifies the exact ISO.");
        return (download, Sum(body, name, rule.Bits));
    }
}
