using DiscShelf;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseMatches(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "MatchDrive")).FullName;
        var bin = Path.Combine(folder, ".DiscShelf");
        var blank = new byte[2 * 1024 * 1024];
        "CD001"u8.CopyTo(blank.AsSpan(32769));
        string sha = Convert.ToHexStringLower(SHA256.HashData(blank));
        var source = Path.Combine(root, "my copy.ISO");
        File.WriteAllBytes(source, blank);
        var ct = CancellationToken.None;
        var sink = new Sink();
        using var client = new HttpClient(new Stub(blank));
        Library Open() => new(folder, () => "MatchVolume") { Client=client, DownloadFolder=Path.Combine(root, "MatchCache") };
        var lib = Open();
        DiskFile Active() => Open().Scan().Images.Single(f => !f.Trashed);
        DiskFile Trashed() => Open().Scan().Images.Single(f => f.Trashed);
        string[] Records() => Directory.GetFiles(bin, "iso-match-*.txt");
        Product ProductOf(string id) => Catalog.Known.Single(p => p.Id == id);
        var mint = ProductOf("mintxfce");
        var ubuntu = ProductOf("ubuntu");
        Task<Installed> Add(Product? choice, DiskFile? old = null, bool keep = true) =>
            lib.Import(source, folder, old, sha, keep, sink, ct, choice);
        Assert(lib.Scan().Images.Count == 0 && !Directory.Exists(bin), "Scanning creates no ISO match records");
        await Fails(() => Add(ProductOf("mem-vhd")), "Refuse VHD-only editions for ISOs");
        await Fails(() => Add(ProductOf("w11")), "Windows editions require the original filename");
        await Fails(() => Add(mint with { Site="https://example.invalid" }), "Refuse edited catalog products");
        await Fails(() => lib.Import(source, folder, null, new string('0',64), true, sink, ct, mint),
            "A manual correction cannot bypass checksum verification");
        using var cancel = new CancellationTokenSource();
        var stop = new Sink { Tick = m => { if (m.Step == "Verifying on disk") cancel.Cancel(); } };
        await Fails(() => lib.Import(source, folder, null, sha, true, stop, cancel.Token, mint),
            "Cancel a manually matched import during verification");
        Assert(!Directory.EnumerateFileSystemEntries(bin).Any(), "Rejected imports leave no metadata");
        var result = await Add(mint);
        var file = Active();
        Assert(file.Name == Path.GetFileName(source) && file.Product == mint && file.ManualMatch && file.Version == "" &&
            result.Digest == sha && File.ReadAllBytes(source).SequenceEqual(blank) && Records().Length == 1,
            "Keep a chosen edition through reopening the library without changing the filename, version or contents");
        lib.Trash(file);
        Assert(Trashed().Product == mint && Trashed().ManualMatch, "Trash retains the ISO choice");
        lib.Restore(Trashed());
        Assert(Active().Product == mint, "Restoring from Trash retains the ISO choice");
        await Add(ubuntu, Active());
        Assert(Active().Product == ubuntu && Trashed().Product == mint, "Same-name replacement keeps both editions separate");
        lib.Purge(Trashed());
        Assert(Records().Length == 1 && Active().Product == ubuntu, "Purging a previous copy keeps the current choice");
        string record = Records().Single();
        string original = File.ReadAllText(record);
        File.WriteAllText(record, original.Replace("ubuntu", "mem-vhd"));
        Assert(Active().Product.Id == "other", "Ignore invalid edition IDs for this image format");
        File.WriteAllText(record, new string('x', 1024));
        Assert(!Active().ManualMatch, "Oversized metadata cannot hide the ISO or set an edition");
        File.WriteAllText(record, original);
        var time = Active().Modified;
        File.SetLastWriteTimeUtc(result.Path, time.AddMinutes(-5));
        Assert(!Active().ManualMatch, "A changed file does not inherit a stale edition");
        File.SetLastWriteTimeUtc(result.Path, time);
        await Add(null, Active(), false);
        Assert(!Active().ManualMatch && Active().Product.Id == "other" && Records().Length == 0,
            "Replacing without a match drops the old choice when the previous copy is discarded");
        source = Path.Combine(root, "linuxmint-22.2-cinnamon-64bit.iso");
        File.WriteAllBytes(source, blank);
        await Add(ProductOf("mint"), Active(), false);
        Assert(Active().Version == "22.2" && !Active().ManualMatch && Records().Length == 0,
            "Accepting the filename keeps normal version tracking and writes no match record");
        await Add(ubuntu, Active(), false);
        Assert(Active().Product == ubuntu && Active().Version == "", "Correct a recognizable filename without inheriting its version");
        const string releaseName = "ubuntu-26.04.1-desktop-amd64.iso";
        var feeds = new Feeds(ct, (url, _) => Task.FromResult(url switch
        {
            "https://releases.ubuntu.com/" => "<a href=\"26.10/\"></a><a href=\"26.04/\"></a>",
            "https://releases.ubuntu.com/26.04/SHA256SUMS" => sha + " *" + releaseName,
            _ => throw new Exception("Unexpected site " + url)
        }));
        var release = await feeds.Check(Active());
        Assert(release.ExploreId == "ubuntu" && release.Name == releaseName, "Look up the chosen edition with Explore's release defaults");
        await Fails(() => lib.InstallRelease(folder, Active(), release with { ExploreId = "mint" }, true, sink, ct),
            "Reject a release for a different project before downloading");
        await lib.InstallRelease(folder, Active(), release, true, sink, ct);
        Assert(!Active().ManualMatch && Active().Version == release.Version && Active().Product == ubuntu &&
            Trashed().Product == ubuntu && Trashed().ManualMatch, "Publisher replacement resumes version tracking and retains the original in Trash");
    }
}
