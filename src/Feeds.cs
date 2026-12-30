using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace DiscShelf;

public sealed record Release(string Version, string Name, string Url, string Hash, string Note = "", bool SingleOnly = false, long? Size = null)
{
    internal MemTestPackage? Package { get; init; }
    internal WindowsSource? Windows { get; init; }
    internal string? ExploreId { get; init; }
    public bool Available => Name != "" && (Windows != null ? Hash.Length == 64 && Size > 0 :
        Url != "" && (Hash != "" || Package != null));
    public long? DownloadSize => Package?.ZipLength ?? Size;
    public string Algorithm => Hash.Length == 128 ? "SHA-512" : "SHA-256";
}

public static class Web
{
    internal const int DownloadConnections = 4;
    public static readonly HttpClient Http = Client();
    static HttpClient Client()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(13),
            PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            MaxConnectionsPerServer = DownloadConnections,
            MaxAutomaticRedirections = 8
        })
        { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 5_000_000 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscShelf/1.6-preview (Windows; ISO library manager)");
        return client;
    }

    public static Uri Https(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.IsLoopback || uri.UserInfo.Length != 0)
            throw new InvalidDataException("Expected a public HTTPS address.");
        return uri;
    }

    public static async Task<long?> Size(string link, CancellationToken token)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            using var req = new HttpRequestMessage(HttpMethod.Head, Https(link));
            using var reply = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (reply.StatusCode == HttpStatusCode.OK && reply.Content.Headers.ContentLength is > 1_048_576 and < 100_000_000_000)
                return reply.Content.Headers.ContentLength;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { }
        return null;
    }

    public static async Task<string> Read(string url, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(22));
        try
        {
            using var r = await Http.GetAsync(Https(url), lifetime.Token).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            Https(r.RequestMessage!.RequestUri!.AbsoluteUri);
            return await r.Content.ReadAsStringAsync(lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new IOException($"{new Uri(url).Host} took too long to respond."); }
        catch (HttpRequestException e)
        { throw new IOException($"{new Uri(url).Host} — {e.Message}", e); }
    }
}

// Live checks share responses only within one pass. The legacy Windows index is embedded.
public sealed class Feeds(CancellationToken token, Func<string, CancellationToken, Task<string>>? fetch = null, HttpClient? client = null)
{
    readonly ConcurrentDictionary<bool, Lazy<Task<Release>>> packages = new();
    internal Task<Release> MemTest(bool vhd) => packages.GetOrAdd(vhd,
        format => new Lazy<Task<Release>>(() => MemTestPackage.Fetch(format, client ?? Web.Http, token))).Value;
    readonly ConcurrentDictionary<string, Lazy<Task<string>>> cache = new();
    readonly ConcurrentDictionary<string, WindowsMedia> windows = new();
    Task<string> Get(string url) => cache.GetOrAdd(url, key => new Lazy<Task<string>>(
        () => (fetch ?? Web.Read)(key, token))).Value;

    const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static Match Match(string body, string pattern)
    {
        var match = Regex.Match(body, pattern, Flags, TimeSpan.FromSeconds(2));
        if (!match.Success) throw new InvalidDataException("The publisher did not list the matching edition or checksum. Check its download page.");
        return match;
    }
    static string Find(string body, string pattern) => Match(body, pattern).Groups[1].Value;
    static string Maximum(IEnumerable<string> values, Func<string, string> version)
    {
        string? top = null;
        foreach (var candidate in values)
            if (top == null || Catalog.Compare(version(candidate), version(top)) > 0) top = candidate;
        return top ?? throw new InvalidDataException("The matching stable release was not found. Check the publisher’s page.");
    }

    static string Latest(string body, Product p)
    {
        var names = Regex.Matches(body, @"(?<![\w.-])(?:" + p.Pattern + @")(?![\w-])", Flags, TimeSpan.FromSeconds(2));
        return Maximum(names.Select(m => m.Value).Distinct(), p.VersionOf);
    }

    // Require an exact name on the checksum line. A similarly named .sig, .torrent or .xz must never match.
    public static string Sum(string body, string name, int bits = 256)
    {
        var fn = Regex.Escape(name);
        var digest = @"[0-9a-f]{" + (bits / 4) + "}";
        if (Regex.IsMatch(body.Trim(), "^" + digest + "$", Flags)) return body.Trim();
        var result = Match(body, @"(?m)^[ \t]*(?:(?<hash>" + digest + @")[ \t]+\*?(?:\./)?" + fn +
            @"|SHA" + bits + @"[ \t]*\(" + fn + @"\)[ \t]*=[ \t]*(?<hash>" + digest + @"))[ \t]*\r?$");
        return result.Groups["hash"].Value;
    }

    internal async Task<Release> Discover(Product product)
    {
        if (!ExploreCatalog.Supports(product)) throw new InvalidDataException("This edition is not in Explore.");
        string file = product.Id switch
        {
            "baz" => "bazzite-stable-live-amd64.iso",
            "bazdeck" => "bazzite-deck-stable-live-amd64.iso",
            "baznv" => "bazzite-nvidia-open-stable-live-amd64.iso",
            _ => ""
        };
        var result = (await Check(product, file)) with { ExploreId = product.Id };
        if (!ExploreCatalog.CanAdd(result)) throw new InvalidDataException("The publisher did not provide a matching ISO and checksum.");
        Web.Https(result.Url);
        return result;
    }

    public async Task<Release> Check(Product p, string file)
    {
        if (p.Icon == "windows")
            return await windows.GetOrAdd(p.Id, _ => new WindowsMedia(client ?? Web.Http, Get, token)).Check(p, file);
        string id = p.Id;
        string v = p.VersionOf(file);
        string body, dir, name, url, hash, num;
        Release Found(string link, string checksum, string note = "", bool single = false, string? localName = null)
        {
            var uri = Web.Https(link);
            var remote = Path.GetFileName(uri.AbsolutePath);
            name = localName ?? remote;
            if (!p.Matcher.IsMatch(remote) || !p.Matcher.IsMatch(name) || p.VersionOf(remote) != p.VersionOf(name) ||
                !Regex.IsMatch(checksum, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z") ||
                !Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9_+.-]{1,190}\.iso\z"))
                throw new InvalidDataException("Could not confirm the edition, filename or checksum.");
            return new Release(p.VersionOf(name), name, link, checksum.ToLowerInvariant(), note, single);
        }
        async Task<Release> List(string folder, string manifest, string note = "")
        {
            var sums = await Get(folder + manifest);
            var chosen = Latest(sums, p);
            return Found(folder + chosen, Sum(sums, chosen), note);
        }
        async Task<Release> Sidecar(string link, string suffix = ".sha256", int bits = 256, string note = "", string? localName = null)
        {
            var iso = Path.GetFileName(Web.Https(link).AbsolutePath);
            var sums = await Get(link + suffix);
            if (id == "gentoo") sums = Find(sums, @"# SHA512 HASH\s+([a-f0-9]{128}\s+" + Regex.Escape(iso) + @")\s");
            return Found(link, Sum(sums, iso, bits), note, false, localName);
        }
        switch (id)
        {
            case "mem":
            case "mem-vhd":
                return await MemTest(id == "mem-vhd");
            case "alma":
                dir = "https://repo.almalinux.org/almalinux/";
                num = file == "" ? Maximum(Regex.Matches(await Get(dir), @"href=""(\d{1,2})/""")
                    .Select(m => m.Groups[1].Value), s => s) : v.Split('.')[0];
                return await List(dir + num + "/isos/x86_64/", "CHECKSUM", "Tracks the installed major release.");
            case "alpine":
            case "standard":
            case "virt":
                dir = "https://dl-cdn.alpinelinux.org/alpine/latest-stable/releases/x86_64/";
                body = await Get(dir + "latest-releases.yaml");
                name = Latest(body, p);
                hash = Find(body, @"iso:\s*" + Regex.Escape(name) + @"\s+date:[^\r\n]+\s+time:[^\r\n]+\s+size:\s*\d+\s+sha256:\s*([0-9a-f]{64})");
                return Found(dir + name, hash);
            case "arch":
                {
                    using var doc = JsonDocument.Parse(await Get("https://archlinux.org/releng/releases/json/"));
                    var item = doc.RootElement.GetProperty("releases").EnumerateArray().First(e => e.GetProperty("available").GetBoolean());
                    return Found("https://geo.mirror.pkgbuild.com" + item.GetProperty("iso_url").GetString(), item.GetProperty("sha256_sum").GetString()!);
                }
            case "artix":
                return await List("https://iso.artixlinux.org/iso/", "sha256sums");
            case "baz":
            case "bazdeck":
            case "baznv":
                {
                    var stable = await Sidecar("https://download.bazzite.gg/" + file.ToLowerInvariant(), "-CHECKSUM", 256,
                        "The stable filename never changes. A different size or checksum means the files differ, but cannot tell which is newer.");
                    return fetch == null ? stable with { Size = await Web.Size(stable.Url, token) } : stable;
                }
            case "cach":
                dir = "https://mirror.cachyos.org/ISO/desktop/";
                num = Maximum(Regex.Matches(await Get(dir), "href=\"(\\d{6})/\"").Select(m => m.Groups[1].Value), s => s);
                return await Sidecar(dir + num + "/cachyos-desktop-linux-" + num + ".iso");
            case "debian":
            case "debdvd":
                return await List("https://cdimage.debian.org/debian-cd/current/amd64/iso-" + (id == "debian" ? "cd" : "dvd") + "/", "SHA256SUMS");
            case "elem":
                body = await Get(p.Site);
                url = Find(body, @"href=""(https://dl\.elementaryos\.org/[a-zA-Z0-9=+/_-]+/" + p.Pattern + @")""");
                name = Path.GetFileName(url);
                hash = Find(await Get("https://elementary.io/docs/installation"), Regex.Escape(name) + @":\s*([0-9a-f]{64})");
                return Found(url, hash, "If the download link expires, check for updates again.");
            case "end":
                body = await Get(p.Site);
                name = Latest(body, p);
                dir = "https://mirrors.gigenet.com/endeavouros/iso/";
                if (!body.Contains(dir + name + ".sha512sum")) throw new InvalidDataException("The selected mirror is no longer listed.");
                return await Sidecar(dir + name, ".sha512sum", 512);
            case "fed":
            case "fedwork":
                {
                    using var doc = JsonDocument.Parse(await Get("https://fedoraproject.org/releases.json"));
                    var entry = doc.RootElement.EnumerateArray().Where(e =>
                        e.GetProperty("arch").GetString() == "x86_64" &&
                        int.TryParse(e.GetProperty("version").GetString(), out _) &&
                        e.GetProperty("link").GetString() is string link &&
                        link.StartsWith("https://download.fedoraproject.org/pub/fedora/linux/releases/") &&
                        !link.Contains("/test/") && p.Matcher.IsMatch(Path.GetFileName(link)))
                        .OrderByDescending(e => int.Parse(e.GetProperty("version").GetString()!)).First();
                    return Found(entry.GetProperty("link").GetString()!, entry.GetProperty("sha256").GetString()!);
                }
            case "free":
                dir = "https://download.freebsd.org/releases/ISO-IMAGES/";
                num = Maximum(Regex.Matches(await Get(dir), @"href=""(" + (file == "" ? @"\d+" : v.Split('.')[0]) + @"\.\d+)/""").Select(m => m.Groups[1].Value), s => s);
                return await List(dir + num + "/", "CHECKSUM.SHA256-FreeBSD-" + num + "-RELEASE-amd64", "Tracks the installed major release.");
            case "gentoo":
                dir = "https://distfiles.gentoo.org/releases/amd64/autobuilds/current-livegui-amd64/";
                name = Find(await Get(dir), @"href=""(livegui-amd64-\d{8}T\d{6}Z\.iso)""");
                return await Sidecar(dir + name, ".DIGESTS", 512, "", file.StartsWith("gentoo-", StringComparison.OrdinalIgnoreCase) ? "gentoo-" + name : name);
            case "mint":
            case "mintmate":
            case "mintxfce":
                num = Find(await Get(p.Site), @"<title>\s*Download Linux Mint (\d+(?:\.\d+)?)\s*[-<]");
                return await List("https://mirrors.edge.kernel.org/linuxmint/stable/" + num + "/", "sha256sum.txt");
            case "man":
                url = Find(await Get(p.Site), @"href=""(https://download\.manjaro\.org/kde/[\d.]+/" + p.Pattern + @")""");
                return await Sidecar(url);
            case "mx":
                dir = "https://mirror.math.princeton.edu/pub/mxlinux-iso/MX/Final/Xfce/";
                return await Sidecar(dir + Latest(await Get(dir), p));
            case "nix":
                num = Find(await Get(p.Site), @"channels\.nixos\.org/nixos-(\d+\.\d+)/latest-nixos-graphical-x86_64-linux\.iso");
                body = await Get("https://channels.nixos.org/nixos-" + num);
                name = Latest(body, p);
                url = Find(body, @"href='(/nixos/[\w./-]+/" + Regex.Escape(name) + @")'");
                hash = Find(body, Regex.Escape(name) + @"</a></td><td[^>]*>\d+</td><td><tt>([a-f0-9]{64})");
                return Found("https://releases.nixos.org" + url, hash);
            case "nob":
                body = await Get(p.Site);
                name = Latest(body, p);
                hash = Find(body, @"data-iso=""" + Regex.Escape(name) + @"""\s+data-sha=""([a-f0-9]{64})""");
                bool transition = file.Contains("-Official-", StringComparison.OrdinalIgnoreCase) && name.Contains("-Desktop-");
                return Found("https://nobara-images.nobaraproject.org/" + name, hash,
                    transition ? "The publisher now lists Desktop as the main edition. Review the new edition and license before switching." : "", transition);
            case "leap":
                dir = "https://download.opensuse.org/distribution/openSUSE-current/offline/";
                name = Latest(await Get(dir), p);
                return await Sidecar(dir + name, ".sha512", 512, "", file.StartsWith("openSUSE-", StringComparison.OrdinalIgnoreCase) && name.StartsWith("Leap-") ? "openSUSE-" + name : name);
            case "tw":
                dir = "https://download.opensuse.org/tumbleweed/iso/";
                body = await Get(dir + "openSUSE-Tumbleweed-DVD-x86_64-Current.iso.sha256");
                name = Latest(body, p);
                return Found(dir + name, Sum(body, name));
            case "pop":
            case "popnv":
                {
                    var flavor = id == "pop" ? "generic" : "nvidia";
                    num = Maximum(Regex.Matches(await Get(p.Site), @"fetchRelease\('(\d+\.\d+)',\s*'" + flavor + @"',\s*'amd64'\)").Select(m => m.Groups[1].Value), s => s);
                    using var doc = JsonDocument.Parse(await Get($"https://api.pop-os.org/builds/{num}/{flavor}?arch=amd64"));
                    url = doc.RootElement.GetProperty("url").GetString()!;
                    if (Web.Https(url).Host != "iso.pop-os.org") throw new InvalidDataException("Unexpected Pop!_OS download host.");
                    return Found(url, doc.RootElement.GetProperty("sha_sum").GetString()!);
                }
            case "slack":
                body = await Get("https://mirrors.slackware.com/slackware/slackware-iso/");
                num = Maximum(Regex.Matches(body, @"href=""slackware64-(\d+\.\d+)-iso/""").Select(m => m.Groups[1].Value), s => s);
                return new(num, "", "", "", "Version check only. Use the signed DVD from the publisher and replace from a local file.");
            case "solus":
                name = Latest(await Get(p.Site), p);
                return await Sidecar("https://downloads.getsol.us/isos/" + p.VersionOf(name) + "/" + name, ".sha256sum");
            case "ubuntu":
            case "ubserver":
                {
                    const string root = "https://releases.ubuntu.com/";
                    bool lts = file == "" || v.Length >= 5 && v.Substring(2, 3) == ".04" && int.Parse(v[..2]) % 2 == 0;
                    var versions = Regex.Matches(await Get(root), @"href=""(\d{2}\.(?:04|10))/""").Select(m => m.Groups[1].Value);
                    num = Maximum(versions.Where(s => !lts || (s.EndsWith(".04") && int.Parse(s[..2]) % 2 == 0)), s => s);
                    return await List(root + num + "/", "SHA256SUMS", lts ? "Follows Ubuntu LTS releases." : "Follows the latest stable release.");
                }
            case "void":
                return await List("https://repo-default.voidlinux.org/live/current/", "sha256sum.txt");
            case "back":
                body = await Get(p.Site);
                name = Latest(body, p);
                hash = Find(body, Regex.Escape(name) + @"[\s\S]{0,500}?SHA256:</strong>\s*([a-f0-9]{64})");
                return Found("https://mirror.backbox.org/" + name, hash);
            case "kali":
                return await List("https://cdimage.kali.org/current/", "SHA256SUMS");
            case "pbs":
            case "pve":
                body = await Get(p.Site);
                name = Latest(body, p);
                dir = "https://enterprise.proxmox.com/iso/";
                hash = Find(body, @"<code>([0-9a-f]{64})</code>(?:(?!<code>)[\s\S]){1,1200}?" + Regex.Escape(dir + name) + @"""");
                return Found(dir + name, hash);
            case "tails":
                {
                    using var doc = JsonDocument.Parse(await Get("https://tails.net/install/v2/Tails/amd64/stable/latest.json"));
                    var iso = doc.RootElement.GetProperty("installations")[0].GetProperty("installation-paths").EnumerateArray()
                        .First(x => x.GetProperty("type").GetString() == "iso").GetProperty("target-files")[0];
                    url = iso.GetProperty("url").GetString()!;
                    if (Web.Https(url).Host != "download.tails.net") throw new InvalidDataException("Unexpected Tails download host.");
                    return Found(url, iso.GetProperty("sha256").GetString()!);
                }
            case "true":
                body = await Get(p.Site);
                url = Find(body, @"href=""(https://(?:download|iso)\.sys\.truenas\.net/TrueNAS-SCALE-[\w.-]+/[\d.]+/" + p.Pattern + @")""");
                hash = Find(body, Regex.Escape(url) + @"\.sha256""[^>]*><strong>sha256 checksum:</strong></a>\s*([0-9a-f]{64})");
                return Found(url, hash, "Follows the SCALE image family.");
            case "unraid":
                {
                    using var doc = JsonDocument.Parse(await Get("https://api.github.com/repos/unraid/bootable-unraid-installer/releases/latest"));
                    num = Find(doc.RootElement.GetProperty("tag_name").GetString()!, @"Installer-([\d.]+)");
                    return new(num, "", "", "", "Installer version only. Recreate this custom VHD yourself before replacing it. Never substitute an ISO.");
                }
            case "gp":
                body = await Get("https://gparted.org/gparted-live/stable/CHECKSUMS.TXT");
                name = Latest(body, p);
                return Found("https://downloads.sourceforge.net/gparted/" + name, Sum(body, name));
            case "grml":
                name = Latest(await Get(p.Site), p);
                hash = Sum(await Get("https://ftp-master.grml.org/SHA256SUMS-" + p.VersionOf(name)), name);
                return Found("https://download.grml.org/" + name, hash);
            case "rescue":
                body = await Get(p.Site);
                name = Latest(body, p);
                dir = "releases/" + p.VersionOf(name) + "/";
                hash = Sum(await Get("https://www.system-rescue.org/" + dir + name + ".sha256"), name);
                return Found("https://fastly-cdn.system-rescue.org/" + dir + name, hash);
            default: throw new NotSupportedException("Choose a replacement file for this image.");
        }
    }
}
