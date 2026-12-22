using DiscShelf;
using System.Security.Cryptography;

class Live
{
    class Log : IProgress<Meter>
    {
        string current = "";
        public void Report(Meter value)
        {
            if (current != value.Step) { current = value.Step; Console.WriteLine(current + " " + value.Total); }
        }
    }
    public static async Task Run()
    {
        using var timer = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timer.Token;
        var key = Guid.NewGuid().ToString("N");
        string root = Path.GetFullPath(Path.Combine("work", "alpine-test-" + key));
        Directory.CreateDirectory(root);
        var drive = new Library(root) { DownloadFolder = Path.Combine(root, ".pc-test-cache") };
        string filename = "alpine-virt-3.19.0-x86_64.iso";
        var path = Path.Combine(root, filename);
        File.WriteAllText(path, "disposable ISO test placeholder");
        var original = drive.Scan().Images.Single();
        var release = await new Feeds(ct).Check(original.Product, filename);
        Console.WriteLine(release.Name);
        if (!release.Url.StartsWith("https://dl-cdn.alpinelinux.org/alpine/latest-stable/releases/x86_64/alpine-virt-")) throw new Exception("Unexpected source");
        using var req = new HttpRequestMessage(HttpMethod.Head, release.Url);
        using var response = await Web.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.Content.Headers.ContentLength is not (> 0 and < 100_000_000)) throw new Exception("Unexpected size");
        var result = await drive.Download(original, release, true, new Log(), ct);
        var images = drive.Scan().Images;
        var old = images.Single(i => i.Trashed);
        var installed = images.Single(i => !i.Trashed);
        using (var input = File.OpenRead(installed.FullName))
            if (Convert.ToHexStringLower(SHA256.HashData(input)) != release.Hash || result.Digest != release.Hash || installed.Name != release.Name || result.Warning != null)
                throw new Exception("Post-install verification failed");
        Console.WriteLine("PASS live download, read-back and replacement, " + installed.Length + " bytes");
        drive.Restore(old);
        if (File.ReadAllText(original.FullName) != "disposable ISO test placeholder") throw new Exception("Old file changed");
        Console.WriteLine("PASS rollback copy restored");
        foreach (var f in drive.Scan().Images) drive.Trash(f);
        foreach (var f in drive.Scan().Images) drive.Purge(f);
        if (drive.Scan().Images.Count != 0) throw new Exception("Cleanup");
        Console.WriteLine("PASS cleanup");
    }
}
