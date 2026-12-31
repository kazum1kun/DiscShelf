using System.Collections.Concurrent;
using System.Globalization;
using System.Net;

namespace DiscShelf;

internal sealed record WindowsSource(string CatalogPage, string FilePage, string Reference, bool Archived = false)
{
    public string LinkGenerator(string name) => "https://ntriver.org/drive?" + Uri.EscapeDataString(name);
    public string Listing(string name) => CatalogPage + "#:~:text=" + Uri.EscapeDataString(name).Replace("-","%2D");
    public string BrowserPage(string name) => FilePage.Length>0 ? FilePage : Listing(name);
}

internal sealed record WindowsEdition(string Key, string Version, string Detail);

internal sealed class WindowsMedia(HttpClient client, Func<string,Task<string>> get, CancellationToken token)
{
    const string Index = "https://files.rg-adguard.net/";
    const string Archive = "https://dl.bobpony.com/windows/";
    const RegexOptions MatchFlags = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);
    static readonly Product[] Products = Catalog.BuiltIn.Where(p=>p.Icon=="windows").ToArray();

    internal static WindowsEdition Parse(Product p, string name)
    {
        var match = p.Matcher.Match(name);
        if (!match.Success) throw new InvalidDataException("Unexpected Windows media filename.");
        string Group(string group) => match.Groups[group].Value.ToLowerInvariant();
        string lang = Group("lang"), arch = Group("arch"), edition = Group("edition") + Group("n");
        if (Group("alias") != "")
        {
            lang = Group("alias") switch
            {
                "english" => "en-us", "englishinternational" => "en-gb",
                "french" => "fr-fr", "frenchcanadian" => "fr-ca", "german" => "de-de",
                "spanish" => "es-es", "spanishmexico" => "es-mx", "italian" => "it-it",
                "japanese" => "ja-jp", "korean" => "ko-kr", "dutch" => "nl-nl",
                "chinesesimplified" => "zh-cn", "chinesetraditional" => "zh-tw",
                _ => Group("alias")
            };
            edition = "consumer";
        }
        var version = Group("v").ToUpperInvariant();
        // Keep server and LTSC generations, volume licensing and 26H1 media separate.
        string branch = p.Id switch
        {
            "server" or "iot" or "iot11" or "lt10" or "lt11" => version,
            "w11" when version == "26H1" => version,
            _ => Group("vl")
        };
        if (Group("year") != "")
        {
            var month = Group("month") == "sept" ? "sep" : Group("month");
            if (!DateTime.TryParseExact(month + " " + Group("year"), ["MMM yyyy","MMMM yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new InvalidDataException("Unrecognized Windows refresh month.");
            version += "." + date.ToString("yyyyMM", CultureInfo.InvariantCulture);
        }
        if (p.Id is "xp" or "vista" or "w7")
            version = "SP" + (Group("sp") == "" ? "0" : Group("sp")) + (Group("u") == "" ? "" : ".1");
        if (p.Id == "w8") version = "8";
        if (p.Id == "w81") version = Group("update") == "" ? "8.1" : "8.1.1";
        string variant = edition == "" ? p.Edition : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(edition.Replace('_',' '));
        if (Group("vl") != "") variant += " VL";
        return new($"{p.Id}/{lang}/{arch}/{edition}/{branch}", version, $"{variant} · {arch} · {lang.ToUpperInvariant()}");
    }

    internal static string Display(string v)
    {
        if (v == "SP0") return "RTM";
        if (v == "8.1.1") return "8.1 Update";
        if (v.StartsWith("SP") && v.EndsWith(".1")) return v[..^2] + " U";
        if (v.Length > 7 && v[^7] == '.' && DateTime.TryParseExact(v[^6..], "yyyyMM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            return v[..^7] + " · " + date.ToString("MMM yy", CultureInfo.InvariantCulture);
        return v == "" ? "—" : v;
    }

    internal static bool Compatible(Product product, string local, string target)
    {
        if (!product.Matcher.IsMatch(target)) return false;
        var from = Parse(product, local);
        var to = Parse(product, target);
        return from.Key == to.Key && Catalog.Compare(to.Version, from.Version) >= 0;
    }

    internal static string DirectLink(string text, WindowsSource source, string? expectedName=null)
    {
        text=text.Trim();
        if (text.Length>8192 || text.Any(char.IsWhiteSpace) || text.Contains('\\'))
            throw new InvalidDataException("Paste one complete HTTPS file link.");
        var uri = Web.Https(text);
        var path=Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
        var host=uri.IdnHost.TrimEnd('.');
        if (uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') ||
            host.EndsWith(".local",StringComparison.OrdinalIgnoreCase) || host=="massgrave.dev" ||
            host=="files.rg-adguard.net" || host=="zerofs.link" && path.StartsWith("/f/",StringComparison.OrdinalIgnoreCase) ||
            host=="ntriver.org" && path.Equals("/drive",StringComparison.OrdinalIgnoreCase) ||
            uri.GetLeftPart(UriPartial.Path).TrimEnd('/').Equals(source.FilePage.TrimEnd('/'),StringComparison.OrdinalIgnoreCase) ||
            uri.GetLeftPart(UriPartial.Path).TrimEnd('/').Equals(source.CatalogPage.TrimEnd('/'),StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".html",StringComparison.OrdinalIgnoreCase) || path=="" && uri.Query=="")
            throw new InvalidDataException("That looks like a web page. Copy the file link from your browser’s Downloads list.");
        string file=Path.GetFileName(path);
        if (expectedName!=null && file.EndsWith(".iso",StringComparison.OrdinalIgnoreCase) &&
            !file.Equals(expectedName,StringComparison.OrdinalIgnoreCase) && Products.FirstOrDefault(p=>p.Matcher.IsMatch(file)) is { } product)
        {
            // A Microsoft consumer alias can omit the refresh month. Its edition
            // and feature release must still match before checking the bytes.
            if (!product.Matcher.Match(file).Groups["alias"].Success || !product.Matcher.IsMatch(expectedName) ||
                Parse(product,file).Key!=Parse(product,expectedName).Key ||
                product.VersionOf(file)!=product.VersionOf(expectedName).Split('.')[0])
                throw new InvalidDataException("This link names a different Windows ISO. Choose the file shown above.");
        }
        return uri.AbsoluteUri;
    }

    internal static bool NamesIso(string url,string name) =>
        Regex.IsMatch(Uri.UnescapeDataString(Web.Https(url).PathAndQuery),
            @"(?<![\w.+-])"+Regex.Escape(name)+@"(?![\w.+-])",MatchFlags,Limit);

    // The archive holds only file metadata. The original ISO is never bundled.
    static readonly Lazy<Dictionary<string, Release>> Legacy = new(ReadLegacy);
    static Dictionary<string, Release> ReadLegacy()
    {
        Dictionary<string, Release> archive = [];
        foreach (var reference in FullCatalog.Bundled.WindowsArchive)
        {
            var name = reference.Name;
            var product = Products.Single(p => p.Matcher.IsMatch(name));
            var info = Parse(product, name);
            string link = reference.Folder switch
            {
                "-" => "",
                var folder when folder.StartsWith("ia:",StringComparison.Ordinal) => WindowsMirror.DownloadUrl(folder[3..],name),
                var folder => Archive + folder + "/" + name
            };
            var source = new WindowsSource(product.Sources["index"], "https://zerofs.link/f/" + reference.FilePage + "/", Index + "file/" + reference.Record, true);
            archive.Add(info.Key, new Release(info.Version, name, link, reference.Sha256,
                "Archived installation media. The reference is stored offline. This Windows version is out of support.",
                Size: reference.Bytes) { Windows = source });
        }
        return archive;
    }

    readonly ConcurrentDictionary<string, Lazy<Task<Release>>> checks = new();
    internal Task<Release> Check(Product product, string file)
    {
        var local = Parse(product, file);
        return checks.GetOrAdd(local.Key, _ => new Lazy<Task<Release>>(() => Lookup(product,local))).Value;
    }

    static Release Unknown(string page, string message) => new("", "", "", "", message)
        { Windows = new(page, "", "") };

    async Task<Release> Lookup(Product p, WindowsEdition local)
    {
        var page = p.Sources["index"];
        if (p.Id is "xp" or "vista" or "w7" or "w8" or "w81")
            return Legacy.Value.GetValueOrDefault(local.Key) ?? Unknown(page, "No exact archive match for this language, edition, license type and architecture.");

        string html;
        try { html = await get(page); }
        catch (Exception ex) when (!token.IsCancellationRequested && (p.Id is "w10" or "w11") &&
            ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return await FeatureOnly(p, page, "Could not reach the Windows media catalog.");
        }
        // Only accept an automatic ISO link if the host and exact filename match.
        const string pattern = """<a\b[^<>]*?\s+href\s*=\s*["']?(?<url>https://[^\s<>"']+)[^<>]*>\s*(?<name>[a-z0-9_.-]{8,190}\.iso)(?:\s*\([^<]*\))?\s*</a>""";
        List<(string Name, string Page, string Direct, WindowsEdition Info)> matches = [];
        foreach (Match m in Regex.Matches(html, pattern, MatchFlags, Limit))
        {
            string name = m.Groups["name"].Value;
            if (!p.Matcher.IsMatch(name)) continue;
            var info = Parse(p, name);
            if (info.Key != local.Key) continue;
            string url = WebUtility.HtmlDecode(m.Groups["url"].Value);
            if (Regex.IsMatch(url, @"\Ahttps://(?:zerofs\.link/f/[\w-]+/?|buzzheavier\.com/[a-z0-9]+)\z", MatchFlags))
                matches.Add((name,url,"",info));
            else if (Uri.TryCreate(url,UriKind.Absolute,out var uri) && uri.Scheme == "https" &&
                uri.IsDefaultPort && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "" &&
                (uri.Host is "download.microsoft.com" or "software.download.prss.microsoft.com" or "drive.massgrave.dev") &&
                Path.GetFileName(uri.AbsolutePath).Equals(name,StringComparison.OrdinalIgnoreCase))
                matches.Add((name,"",url,info));
        }
        if (matches.Count == 0)
            return await FeatureOnly(p, page, "The catalog has no exact match for this edition.");
        matches.Sort((a,b) =>
        {
            int version = Catalog.Compare(b.Info.Version, a.Info.Version);
            return version != 0 ? version : b.Direct.Length.CompareTo(a.Direct.Length);
        });
        var latest = matches[0];
        if (matches.Any(m => m.Info.Version == latest.Info.Version && !m.Name.Equals(latest.Name, StringComparison.OrdinalIgnoreCase)))
            return Unknown(page, "The catalog lists multiple files for this refresh. Choose the matching image manually.");
        var source = new WindowsSource(page, latest.Page, "");
        try
        {
            var (hash,size,reference,build,sha1) = await FindChecksum(latest.Name);
            string direct = latest.Direct;
            if (direct == "" && (p.Id is "iot" or "lt10") && latest.Info.Version == "2021" &&
                latest.Name.StartsWith("en-us_", StringComparison.OrdinalIgnoreCase))
                direct = Archive + "10/" + latest.Name;
            if (direct == "")
                direct = await WindowsMirror.Find(client, p, latest.Name, latest.Info.Version, build, size, sha1, token);
            return new Release(latest.Info.Version, latest.Name, direct, hash,
                "Massgrave lists this ISO. The size and SHA-256 come from the independent files.rg-adguard.net index.", Size: size)
                { Windows = source with { Reference = reference } };
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is IOException or HttpRequestException or OperationCanceledException or InvalidDataException)
        {
            return new Release(latest.Info.Version, latest.Name, "", "",
                "The release was listed, but its exact checksum could not be confirmed. Retry the check or use a trusted local file. " + ex.Message)
                { Windows = source };
        }
    }

    async Task<Release> FeatureOnly(Product p, string page, string reason)
    {
        if (p.Id is "w10" or "w11")
        {
            var match = Regex.Match(await get(p.Site), @"Windows (?:11|10)[^<>]{0,90}?Version\s+(\d{2}H[12])", MatchFlags, Limit);
            if (match.Success)
                return Unknown(page, reason + " Microsoft lists the feature version only. Check the language, edition and refresh manually.")
                    with { Version = match.Groups[1].Value.ToUpperInvariant() };
        }
        return Unknown(page, reason + " Check the source before replacing the image.");
    }

    // Search for the public release name from the catalog. Never submit a user's local filename or path.
    async Task<(string Hash,long Size,string Reference,string Build,string Sha1)> FindChecksum(string name)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(24));
        async Task<string> Read(HttpRequestMessage request)
        {
            using (request)
            using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri is { } uri && uri.GetLeftPart(UriPartial.Authority) != "https://files.rg-adguard.net")
                    throw new InvalidDataException("Unexpected checksum site.");
                await response.Content.LoadIntoBufferAsync(1_000_000, deadline.Token);
                return await response.Content.ReadAsStringAsync(deadline.Token);
            }
        }
        var result = await Read(new HttpRequestMessage(HttpMethod.Post, Index + "search")
            { Content = new FormUrlEncodedContent(new Dictionary<string,string> { ["search"] = name }) });
        var links = Regex.Matches(result, """href=["'](https://files\.rg-adguard\.net/file/[\da-f-]{36})["']\s*>[^<>]*/""" +
            Regex.Escape(name) + @"\s*</a>", MatchFlags, Limit).Select(m => m.Groups[1].Value).Distinct().ToArray();
        if (links.Length != 1) throw new InvalidDataException("No unique reference for the release filename.");
        var body = await Read(new HttpRequestMessage(HttpMethod.Get, links[0]));
        string Field(string label)
        {
            var cells = Regex.Matches(body, @"<b>" + label + @"</b>\s*:\s*</td>\s*<td\b[^>]*>([^<]+)</td>", MatchFlags, Limit);
            return cells.Count == 1 ? WebUtility.HtmlDecode(cells[0].Groups[1].Value.Trim()) : "";
        }
        string hash = Field("SHA-256").ToLowerInvariant();
        var bytes = Regex.Match(Field("Size"), @"\((\d{7,11}) bytes\)", MatchFlags);
        if (!Field("File").Equals(name, StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(hash, "^[0-9a-f]{64}$") ||
            !long.TryParse(bytes.Groups[1].Value, out long size) || size is < 1048576 or > 64L * 1024 * 1024 * 1024 || size % 2048 != 0)
            throw new InvalidDataException("The file record did not match the ISO.");
        var build = Regex.Match(Field("Version"), @"\[(\d{4,6}\.\d{1,6})\]", MatchFlags).Groups[1].Value;
        return (hash, size, links[0], build, Field("SHA-1"));
    }
}
