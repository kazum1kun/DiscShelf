using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace DiscShelf;

public sealed record Release(string Version, string Name, string Url, string Hash, string Note = "", bool SingleOnly = false, long? Size = null)
{
    internal MemTestPackage? Package { get; init; }
    internal WindowsSource? Windows { get; init; }
    internal string? ExploreId { get; init; }
    internal ReviewedSource? Review { get; init; }
    internal bool Accepted { get; init; }
    internal bool Snapshot { get; init; }
    internal DateTimeOffset? BazziteBuild { get; init; }
    internal DateTimeOffset? FileDate { get; init; }
    internal DateOnly CheckedOn { get; } = DateOnly.FromDateTime(DateTime.UtcNow);
    // Name, Size and Hash always describe the publisher's original download.
    internal bool AsVhd { get; init; }
    internal long? DiskBytes { get; init; }
    internal string CacheName => AsVhd ? DiskImage.VhdName(Name) : Name;
    internal string TargetName => IsoNames.OnDrive(this);
    internal long? TargetSize => AsVhd ? DiskBytes + FixedVhd.FooterSize : Size;
    internal bool ValidImage => (!AsVhd || DiskImage.IsSource(Name)) && ValidDownload;
    bool ValidDownload => Review != null ? Review.Matches(this) :
        Regex.IsMatch(Hash, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z") &&
        (Regex.IsMatch(Name, @"\A[a-zA-Z0-9][a-zA-Z0-9_+.-]{1,190}\.iso\z") ||
            Hash.Length == 64 && DiskImage.IsSource(Name) && Catalog.Identify(Name).VersionOf(Name)==Version &&
            (Catalog.Identify(Name).Feed == "fyde" && Url == "https://download.fydeos.io/v" + Version + "/" + Name ||
             Catalog.Identify(Name).Feed == "unraid" && UnraidInstaller.Matches(this)));
    public bool Available => Name != "" && (Windows != null ? Hash.Length == 64 && Size > 0 :
        Url != "" && (Hash != "" || Package != null || Review?.Matches(this)==true));
    public long? DownloadSize => Package?.ZipLength ?? Size;
    public string Algorithm => Hash.Length == 128 ? "SHA-512" : "SHA-256";
}

public static class Web
{
    internal static string AppVersion => typeof(Web).Assembly.GetName().Version!.ToString(3);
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
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"DiscShelf/{AppVersion} (Windows; ISO library manager)");
        return client;
    }

    public static Uri Https(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.IsLoopback || uri.UserInfo.Length != 0)
            throw new InvalidDataException("Expected a public HTTPS address.");
        return uri;
    }

    internal static bool ImageContent(HttpResponseMessage response)
    {
        var headers=response.Content.Headers;
        var type=headers.ContentType?.MediaType;
        if (type?.StartsWith("text/",StringComparison.OrdinalIgnoreCase)!=true) return true;
        // TUXEDO serves both the ISO and its byte ranges as text/plain.
        // Keep the exception tied to the official versioned path. The PC copy
        // still has to pass ValidateSignature, even when hashing is disabled.
        var uri=response.RequestMessage?.RequestUri;
        return type.Equals("text/plain",StringComparison.OrdinalIgnoreCase) &&
            (headers.ContentRange?.Length ?? headers.ContentLength) is > 1_000_000_000 and < 100_000_000_000 &&
            uri is { Scheme:"https", Host:"os.tuxedocomputers.com", IsDefaultPort:true, UserInfo:"", Query:"" } &&
            Regex.IsMatch(uri.AbsolutePath,@"\A/TUXEDO-OS-[0-9]{12}\.iso\z");
    }

    public static async Task<long?> Size(string link, CancellationToken token) => (await ImageHeaders(link, token)).Size;

    internal static async Task<(long? Size, DateTimeOffset? Modified)> ImageHeaders(string link, CancellationToken token)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            using var req = new HttpRequestMessage(HttpMethod.Head, Https(link));
            using var reply = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (reply.StatusCode == HttpStatusCode.OK && reply.Content.Headers.ContentLength is > 1_048_576 and < 100_000_000_000)
                return (reply.Content.Headers.ContentLength, reply.Content.Headers.LastModified);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { }
        return (null, null);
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
public sealed partial class Feeds(CancellationToken token, Func<string, CancellationToken, Task<string>>? fetch = null, HttpClient? client = null)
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

    // A corrected filename can describe an entirely different release branch.
    // Resolve the chosen edition exactly as Explore would for a fresh install.
    internal Task<Release> Check(DiskFile file) =>
        file.ManualMatch ? Discover(file.Product) : Check(file.Product, file.Name);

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
        if (!ExploreCatalog.CanAdd(result)) throw new InvalidDataException("Could not confirm the publisher’s image details.");
        Web.Https(result.Url);
        return result;
    }

    public async Task<Release> Check(Product p, string file)
    {
        if (p.FixedIso) file = IsoNames.PublisherName(file);
        if (p.Icon == "windows")
            return await windows.GetOrAdd(p.Id, _ => new WindowsMedia(client ?? Web.Http, Get, token)).Check(p, file);
        string id = p.Id;
        string v = p.VersionOf(file);
        string body, dir, name, url, hash, num;
        Release Found(string link, string checksum, string note = "", bool single = false, string? localName = null)
        {
            var uri = Web.Https(link);
            var remote = Path.GetFileName(uri.AbsolutePath);
            if (p.Definition != null && remote == "download")
                remote = Path.GetFileName(uri.AbsolutePath[..^"/download".Length]);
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
            if (p.Feed == "gentoo") sums = Find(sums, @"# SHA512 HASH\s+([a-f0-9]{128}\s+" + Regex.Escape(iso) + @")\s");
            return Found(link, Sum(sums, iso, bits), note, false, localName);
        }
        async Task<string> LatestFolder(string folder, string pattern)
        {
            var versions=Regex.Matches(await Get(folder), "href=\""+pattern+"/\"", Flags, TimeSpan.FromSeconds(2));
            return Maximum(versions.Select(m=>m.Groups[1].Value),s=>s);
        }
        // Retry an unreachable mirror only. A bad manifest must still stop the lookup.
        async Task<Release> Mirror(string primary, string backup, Func<string,Task<Release>> resolve)
        {
            try { return await resolve(primary); }
            catch (IOException) when (!token.IsCancellationRequested) { return await resolve(backup); }
        }
        async Task<Release> CompareRelease(Release item)
        {
            // Some projects use fixed names or non-sortable build IDs. Never infer which copy is newer.
            var (size, date) = fetch == null ? await Web.ImageHeaders(item.Url, token) : (item.Size, null);
            return item with {
                Note="This filename has no sortable release number. Compare the checksum before replacing an existing image.",
                Size=size, FileDate=date
            };
        }
        if (p.Definition is { } rule)
        {
            var (link, checksum) = await ResolveDefinition(p, rule);
            var release = Found(link, checksum);
            if (Catalog.Identify(release.Name) != p)
                throw new InvalidDataException("This filename matches a different edition. Review the catalog.");
            if (p.Bazzite && (fetch == null || client != null))
                return await BazziteIso.Probe(release, client ?? Web.Http, token);
            return rule.Fixed ? await CompareRelease(release) : release;
        }
        switch (p.Feed)
        {
            case "mem":
            case "mem-vhd":
                return await MemTest(id == "mem-vhd");
            case "centos":
                dir = "https://mirror.stream.centos.org/";
                num = file == "" ? await LatestFolder(dir,@"(\d{1,2})-stream") : v.Split('-')[0];
                dir += num+"-stream/BaseOS/x86_64/iso/";
                return await Sidecar(dir+Latest(await Get(dir),p),".SHA256SUM",256,"Tracks the installed stream.");
            case "rocky":
            case "alma":
                dir = p.Feed == "alma" ? "https://repo.almalinux.org/almalinux/" : "https://download.rockylinux.org/pub/rocky/";
                num = file == "" ? await LatestFolder(dir,@"(\d{1,2})") : v.Split('.')[0];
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
                    if (!p.Matcher.IsMatch(file)) throw new InvalidDataException("Unknown Bazzite edition.");
                    var stable = await Sidecar("https://download.bazzite.gg/" + file.ToLowerInvariant(), "-CHECKSUM", 256,
                        "Build date unavailable. Compare the checksum before replacing this installer.");
                    return fetch != null && client == null ? stable : await BazziteIso.Probe(stable,client ?? Web.Http,token);
                }
            case "cach":
                var target = id=="cach" ? "desktop" : p.Variant;
                dir = "https://mirror.cachyos.org/ISO/"+target+"/";
                num = await LatestFolder(dir,@"(\d{6})");
                return await Sidecar(dir + num + "/cachyos-"+target+"-linux-" + num + ".iso");
            case "deblive":
                return await List("https://cdimage.debian.org/debian-cd/current-live/amd64/iso-hybrid/","SHA256SUMS");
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
                        Regex.IsMatch(link,@"\Ahttps://download\.fedoraproject\.org/pub/(?:fedora/linux|alt)/releases/\d+/") &&
                        !link.Contains("/test/") && p.Matcher.IsMatch(Path.GetFileName(link)))
                        .OrderByDescending(e => int.Parse(e.GetProperty("version").GetString()!)).FirstOrDefault();
                    if (entry.ValueKind!=JsonValueKind.Object) throw new InvalidDataException("Fedora did not list a stable image for this edition.");
                    return Found(entry.GetProperty("link").GetString()!, entry.GetProperty("sha256").GetString()!);
                }
            case "free":
                dir = "https://download.freebsd.org/releases/ISO-IMAGES/";
                num = Maximum(Regex.Matches(await Get(dir), @"href=""(" + (file == "" ? @"\d+" : v.Split('.')[0]) + @"\.\d+)/""").Select(m => m.Groups[1].Value), s => s);
                return await List(dir + num + "/", "CHECKSUM.SHA256-FreeBSD-" + num + "-RELEASE-amd64", "Tracks the installed major release.");
            case "gentoo":
                dir = "https://distfiles.gentoo.org/releases/amd64/autobuilds/current-"+(id=="gentoo"?"livegui-amd64":p.Variant)+"/";
                name = Latest(await Get(dir),p);
                return await Sidecar(dir + name, ".DIGESTS", 512, "", file.StartsWith("gentoo-", StringComparison.OrdinalIgnoreCase) ? "gentoo-" + name : name);
            case "mint":
            case "mintmate":
            case "mintxfce":
                num = Find(await Get(p.Site), @"<title>\s*Download Linux Mint (\d+(?:\.\d+)?)\s*[-<]");
                return await Mirror("https://mirrors.dotsrc.org/linuxmint-cd/","https://ftp.acc.umu.se/mirror/linuxmint.com/iso/",
                    root=>List(root+"stable/"+num+"/","sha256sum.txt"));
            case "man":
                url = Find(await Get(p.Site), @"href=""(https://download\.manjaro\.org/"+(id=="man"?"kde":p.Variant)+@"/[\d.]+/" + p.Pattern + @")""");
                return await Sidecar(url);
            case "mx":
                dir = "https://mirror.math.princeton.edu/pub/mxlinux-iso/MX/Final/"+(id=="mx"?"Xfce":p.Variant)+"/";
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
                var media = id switch { "tw"=>"Tumbleweed-DVD", "micro"=>"MicroOS-DVD", _=>"Tumbleweed-"+p.Variant };
                body = await Get(dir + "openSUSE-"+media+"-x86_64-Current.iso.sha256");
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
            case "fyde":
            case "pika":
            case "gnomeos":
            case "steamdeck":
            case "q4":
            case "big":
            case "pcl":
                var download=await PublisherDownload(p);
                return download with { AsVhd=p.Archive && (file=="" || DiskImage.IsVhd(file)) };
            case "solus":
                name = Latest(await Get(p.Site), p);
                return await Sidecar("https://downloads.getsol.us/isos/" + p.VersionOf(name) + "/" + name, ".sha256sum");
            case "flavor":
            case "ubuntu":
            case "ubserver":
                {
                    const string root = "https://releases.ubuntu.com/";
                    bool lts = file == "" ? id!="ubuntu-mate" : v.Length >= 5 && v.Substring(2, 3) == ".04" && int.Parse(v[..2]) % 2 == 0;
                    var versions = Regex.Matches(await Get(root), @"href=""(\d{2}\.(?:04|10))/""").Select(m => m.Groups[1].Value);
                    // Flavour directories also list development cycles. Require a released Ubuntu version.
                    dir = p.Feed=="flavor" ? "https://cdimage.ubuntu.com/"+p.Variant+"/releases/" : root;
                    if (dir!=root)
                    {
                        var published = await Get(dir);
                        versions=versions.Where(s=>published.Contains("href=\""+s+"/\""));
                    }
                    num = Maximum(versions.Where(s => !lts || (s.EndsWith(".04") && int.Parse(s[..2]) % 2 == 0)), s => s);
                    return await List(dir + num + (dir==root ? "/" : "/release/"), "SHA256SUMS",
                        lts ? "Follows Ubuntu LTS releases." : "Follows the latest stable release.");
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
            case "unraid-iso":
                var installer=UnraidInstaller.Latest(await Get(UnraidInstaller.Api),p,file);
                if (!p.Archive) return installer;
                var archiveSize=await ArchiveSize(installer.Url);
                if (archiveSize.Zip!=installer.Size) throw new InvalidDataException("The Unraid archive size changed. Check again.");
                return installer with { DiskBytes=archiveSize.Disk };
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
            case "lmde":
                return await List("https://mirrors.dotsrc.org/linuxmint-cd/debian/","sha256sum.txt");
            case "zorin":
                dir="https://mirror.umd.edu/zorin/";
                num=await LatestFolder(dir,@"(\d+)");
                var zorin=await List(dir+num+"/","SHA256SUMS.txt");
                var official=await Get("https://help.zorin.com/docs/getting-started/check-the-integrity-of-your-copy-of-zorin-os/");
                hash=Find(official, @"Zorin OS "+Regex.Escape(zorin.Version.Split('-')[0])+" "+p.Variant+
                    @" 64-bit:</strong>\s*<code>([0-9a-f]{64})</code>");
                if (!hash.Equals(zorin.Hash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The Zorin mirror and publisher disagree. Try again later.");
                return zorin;
            case "neon":
                return await List("https://files.kde.org/neon/images/desk/user/current/","neon-user-desk-current.sha256sum");
            case "tuxedo":
                name=Latest(await Get(p.Site),p);
                return Found(p.Site+name,Sum(await Get(p.Site+"checksums/"+name+".sha256"),name));
            case "deepin":
                dir="https://cdimage.deepin.com/releases/";
                num=await LatestFolder(dir,@"(\d+\.\d+\.\d+)");
                return await List(dir+num+"/amd64/","SHA256SUMS");
            case "trisquel":
                dir="https://mirror.math.princeton.edu/pub/trisquel-iso/";
                return await Sidecar(dir+Latest(await Get(dir),p));
            case "lite":
                dir="https://repo.linuxliteos.com/linuxlite/isos/";
                num=await LatestFolder(dir,@"(\d+(?:\.\d+)+)");
                return await Sidecar(dir+num+"/linux-lite-"+num+"-64bit.iso");
            case "antix":
                dir="https://mirror.math.princeton.edu/pub/mxlinux-iso/ANTIX/Final/";
                num=await LatestFolder(dir,@"antiX-(\d+(?:\.\d+)*)");
                return await Sidecar(dir+"antiX-"+num+"/antiX-"+num+"_x64-"+p.Variant+".iso");
            case "devuan":
                dir="https://files.devuan.org/";
                var code=Find(await Get(dir),@"href=""LATEST_STABLE_IS_([a-z]+)""").ToLowerInvariant();
                dir+="devuan_"+code+"/";
                if (!p.Variant.EndsWith("-live")) return await List(dir+"installer-iso/","SHA256SUMS.txt");
                dir+=p.Variant+"/";
                return await Sidecar(dir+Latest(await Get(dir),p));
            case "siduction":
                dir="https://ftp.gwdg.de/pub/linux/siduction/iso/";
                // A publisher may retain older named releases alongside the current one.
                var named=Regex.Matches(await Get(dir),@"href=""([A-Za-z][A-Za-z0-9_]+)/""")
                    .Select(m=>m.Groups[1].Value).Distinct().Take(8).ToArray();
                var files=new Dictionary<string,string>();
                foreach(var folder in named)
                {
                    var path=dir+folder+"/"+p.Variant+"/";
                    foreach(Match m in Regex.Matches(await Get(path),@"href=""("+p.Pattern+@")""",Flags,TimeSpan.FromSeconds(2)))
                        files[m.Groups[1].Value]=path;
                }
                name=Maximum(files.Keys,p.VersionOf);
                return await Sidecar(files[name]+name);
            case "garuda":
                dir="https://iso.builds.garudalinux.org/iso/";
                body=await Get(dir+"latest/garuda/"+p.Variant+"/latest.iso.sha256");
                name=Latest(body,p);
                return Found(dir+"garuda/"+p.Variant+"/"+p.VersionOf(name)+"/"+name,Sum(body,name));
            case "mageia":
                return await Mirror("https://distrib-coffee.ipsl.jussieu.fr/pub/linux/Mageia/iso/",
                    "https://mirror.math.princeton.edu/pub/mageia/iso/",async root=>
                    {
                        var major=await LatestFolder(root,@"(\d+)");
                        var stem="Mageia-"+major+"-"+p.Variant+"x86_64";
                        return await Sidecar(root+major+"/"+stem+"/"+stem+".iso",".sha512",512);
                    });
            case "calculate":
                dir="https://mirror.calculate-linux.org/release/";
                num=await LatestFolder(dir,@"(\d{8})");
                return await List(dir+num+"/","SHA256SUMS");
            case "kaos":
                body=await Get(p.Site);
                url=Find(body,@"href=""(https://mirror\.math\.princeton\.edu/pub/kaoslinux/"+p.Pattern+@")""");
                hash=Find(body,@"SHA256Sum KaOS "+Regex.Escape(p.VersionOf(Path.GetFileName(url)))+@"\s*</span>[\s\S]{1,180}?([a-f0-9]{64})\s");
                return Found(url,hash);
            case "qubes":
                url="https://ftp.qubes-os.org/iso/"+Latest(await Get(p.Site),p);
                return await Sidecar(url,".DIGESTS");
            case "parrot":
                dir="https://deb.parrot.sh/parrot/iso/";
                num=await LatestFolder(dir,@"(\d+(?:\.\d+)+)");
                return await List(dir+num+"/","signed-hashes.txt");
            case "coreos":
                {
                    const string host="https://builds.coreos.fedoraproject.org/";
                    using var doc=JsonDocument.Parse(await Get(host+"streams/stable.json"));
                    var disk=doc.RootElement.GetProperty("architectures").GetProperty("x86_64").GetProperty("artifacts")
                        .GetProperty("metal").GetProperty("formats").GetProperty("iso").GetProperty("disk");
                    url=disk.GetProperty("location").GetString()!;
                    if (!url.StartsWith(host+"prod/streams/stable/builds/",StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected Fedora CoreOS source.");
                    return Found(url,disk.GetProperty("sha256").GetString()!);
                }
            case "ultra":
                name=Latest(await Get(p.Site),p);
                url="https://ultramarine-linux.org/fyra-images/isos/ultramarine/"+p.VersionOf(name)+"/"+name;
                body=await Get(url+".sha256sum");
                hash=Find(body,@"(?m)^([0-9a-f]{64})[ \t]+(?:artifacts/[a-z0-9_-]+/)?"+Regex.Escape(name)+@"[ \t]*\r?$");
                return Found(url,hash);
            case "netbsd":
                dir="https://ftp.netbsd.org/pub/NetBSD/iso/";
                num=await LatestFolder(dir,@"(\d+\.\d+)");
                body=await Get(dir+num+"/SHA512");
                name=Latest(body,p);
                return Found(dir+num+"/"+name,Sum(body,name,512));
            case "ghost":
                url=Find(await Get(p.Site),@"href=""(https://download\.ghostbsd\.org/releases/amd64/[a-z\d.]+/"+p.Pattern+@")""");
                return await Sidecar(url);
            case "oi":
                name=Latest(await Get(p.Site),p);
                return await Sidecar("https://dlc.openindiana.org/isos/hipster/"+p.VersionOf(name)+"/"+name,".sha256sum");
            case "haiku":
                body=await Get(p.Site);
                name=Latest(body,p);
                url=Find(body,@"(https://ftp\.osuosl\.org/pub/haiku/r[\da-z]+/"+Regex.Escape(name)+@")>");
                return Found(url,Sum(body,name),"Haiku's published beta for 64-bit PCs.");
            case "xcp":
                name=Latest(await Get(p.Site),p);
                num=Find(name,@"xcp-ng-(\d+\.\d+)\.");
                dir="https://updates.xcp-ng.org/isos/"+num+"/";
                return Found(dir+name,Sum(await Get(dir+"SHA256SUMS"),name));
            case "omv":
                body=await Get(p.Site);
                name=Latest(body,p);
                hash=Find(body,Regex.Escape(name)+@"[\s\S]{1,650}?SHA256</p>[\s\S]{1,300}?>([a-f0-9]{64})<");
                return Found("https://downloads.sourceforge.net/project/openmediavault/iso/"+p.VersionOf(name)+"/"+name,hash);
            case "clone":
                var branch=id=="clone" ? "stable" : "alternative";
                body=await Get("https://clonezilla.org/downloads/"+branch+"/data/CHECKSUMS.TXT");
                name=Latest(body,p);
                // This document also contains 64-digit BLAKE3 digests.
                var sha=Find(body,@"### SHA256SUMS:\s*([\s\S]+?)\s*###");
                return Found("https://downloads.sourceforge.net/clonezilla/"+name,Sum(sha,name));
            case "omarchy":
                url=Find(await Get(p.Site),@"href=""(https://iso\.omarchy\.org/"+p.Pattern+@")""");
                return await Sidecar(url);
            case "anduin":
                name=Find(await Get(p.Site),@"href=""https://cf\.anduinos\.com/(AnduinOS-"+Regex.Escape(p.Variant)+@"\.\d+-amd64)\.sha256""");
                dir="https://cf.anduinos.com/";
                return Found(dir+name+".iso",Sum(await Get(dir+name+".sha256"),name+".iso"),"Tracks the selected AnduinOS series.");
            case "pear":
                {
                    using var doc=JsonDocument.Parse(await Get("https://pearos.xyz/assets/data/nicecore-versions.json"));
                    var choices=doc.RootElement.EnumerateArray().Where(e=>e.GetProperty("status").GetString()=="Available")
                        .Where(e=>e.GetProperty("download").GetString() is string link &&
                            link.StartsWith("https://iso.pearos.xyz/iso/",StringComparison.Ordinal) && p.Matcher.IsMatch(Path.GetFileName(link)))
                        .ToDictionary(e=>e.GetProperty("download").GetString()!,e=>e.GetProperty("sha256").GetString()!);
                    url=Maximum(choices.Keys,s=>p.VersionOf(Path.GetFileName(s)));
                    return Found(url,choices[url]);
                }
            case "aeryn":
                url=Find(await Get(p.Site),@"href=""(https://cdn\.aerynos\.dev/isos/"+p.Pattern+@")""");
                return await Sidecar(url,".sha256sum") with { SingleOnly=true, Note="Alpha installer. Review individually. The installer does not support dual boot." };
            case "kdelinux":
                return await List("https://kde-linux-images.s3.kde.org/testing/","SHA256SUMS",
                    "Testing build. Review the image individually before updating.") with { SingleOnly=true };
            case "puppy":
                dir="https://distro.ibiblio.org/puppylinux/puppy-bookwormpup/BookwormPup64/";
                num=await LatestFolder(dir,@"(\d+\.\d+(?:\.\d+)?)");
                return await Sidecar(dir+num+"/BookwormPup64_"+num+".iso","-checksum.txt");
            case "bunsen":
                return await List("https://ddl.bunsenlabs.org/ddl/","release.sha256.txt");
            case "aosc":
                dir="https://repo.aosc.io/aosc-os/os-amd64/installer/";
                return await Sidecar(dir+Latest(await Get(dir),p),".sha256sum");
            case "archcraft":
                name=Latest(await Get(p.Site),p);
                num=p.VersionOf(name).Substring(2,5);
                return await Sidecar("https://downloads.sourceforge.net/project/archcraft/v"+num+"/"+name,".sha256sum");
            case "sparky":
                name=Latest(await Get(p.Site),p);
                return await Sidecar("https://downloads.sourceforge.net/project/sparkylinux/"+p.Variant+"/"+name,".allsums.txt");
            case "bodhi":
                name=Latest(await Get(p.Site),p);
                return await Sidecar("https://downloads.sourceforge.net/project/bodhilinux/"+p.VersionOf(name)+"/"+name);
            case "rhino":
                var script=Find(await Get(p.Site),@"src=""(/_next/static/chunks/pages/download-[a-f0-9]+\.js)""");
                body=await Get("https://rhinolinux.org"+script);
                name=Latest(body,p);
                hash=Find(body,Regex.Escape(name)+@"/download""[^{}]{1,300}?shasum:""([0-9a-f]{64})""");
                return Found("https://downloads.sourceforge.net/project/rhino-linux-builder/"+p.VersionOf(name)+"/"+name,hash);
            case "pepper":
                return await CompareRelease(await Sidecar("https://downloads.sourceforge.net/project/peppermintos/isos/XFCE/"+
                    p.Variant+".iso",".sha512",512));
            case "nitrux":
                body=await Get("https://sourceforge.net/projects/nitruxos/rss?path=/Release");
                name=Find(body,@"/Release/ISO/("+p.Pattern+@")\]\]>");
                dir="https://downloads.sourceforge.net/project/nitruxos/Release/";
                hash=Sum(await Get(dir+"SHA512/"+name[..^4]+".sha512"),name,512);
                return await CompareRelease(Found(dir+"ISO/"+name,hash));
            case "aurora":
                return await CompareRelease(await Sidecar("https://dl.getaurora.dev/aurora-"+p.Variant+"-x86_64.iso","-CHECKSUM"));
            case "bluefin":
                return await CompareRelease(await Sidecar("https://projectbluefin.dev/bluefin-stable-x86_64.iso","-CHECKSUM"));
            case "raku":
                name="rakuos-"+p.Variant+"-latest-amd64.iso";
                url="https://dl.rakuos.org/"+p.Variant+"/"+name;
                hash=Find(await Get(url+".sha256"),@"(?m)^([0-9a-f]{64})[ \t]+(?:output/)?"+Regex.Escape(name)+@"[ \t]*\r?$");
                return await CompareRelease(Found(url,hash));
            case "chimera":
            case "ventoy":
            case "minios":
            case "zima":
            case "rescuezilla":
            case "vanilla":
                {
                    var repo=p.Feed switch
                    {
                        "chimera"=>"ChimeraOS/install-media", "ventoy"=>"ventoy/Ventoy", "minios"=>"minios-linux/minios-live",
                        "zima"=>"IceWhaleTech/ZimaOS", "rescuezilla"=>"rescuezilla/rescuezilla", _=>"Vanilla-OS/live-iso"
                    };
                    using var doc=JsonDocument.Parse(await Get("https://api.github.com/repos/"+repo+"/releases/latest"));
                    var current=doc.RootElement;
                    if (current.GetProperty("prerelease").GetBoolean() || current.GetProperty("draft").GetBoolean())
                        throw new InvalidDataException("The latest release is a preview.");
                    // Rescuezilla lists its recommended build first in the release notes alongside fallback ISOs.
                    var chosen=id=="rescuezilla" ? Find(current.GetProperty("body").GetString()!,@"\[("+p.Pattern+@")\]") : null;
                    var asset=current.GetProperty("assets").EnumerateArray().Single(a=>
                        a.GetProperty("name").GetString() is string fn && p.Matcher.IsMatch(fn) && (chosen==null || chosen==fn));
                    url=asset.GetProperty("browser_download_url").GetString()!;
                    if (!url.StartsWith("https://github.com/"+repo+"/releases/download/",StringComparison.OrdinalIgnoreCase) ||
                        Path.GetFileName(url)!=asset.GetProperty("name").GetString()) throw new InvalidDataException("Unexpected ISO source.");
                    if (id=="chimera")
                    {
                        var sums=url[..(url.LastIndexOf('/')+1)]+"sha256sum.txt";
                        hash=Sum(await Get(sums),Path.GetFileName(url));
                    }
                    else hash=Find(asset.GetProperty("digest").GetString()??"",@"^sha256:([a-f0-9]{64})$");
                    return Found(url,hash) with { Size=asset.GetProperty("size").GetInt64() };
                }
            default: throw new NotSupportedException("Choose a replacement file for this image.");
        }
    }
}
