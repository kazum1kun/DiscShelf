using DiscShelf;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

partial class Tests
{
    const string December = "en-us_windows_11_consumer_editions_version_25h2_updated_dec_2026_x64_dvd_bbbbbbbb.iso";
    const string ServerDecember = "en-us_windows_server_2025_updated_dec_2026_x64_dvd_fb0e1986.iso";
    const string Landing = "https://zerofs.link/f/abcdef12345/";
    const string FileLink = "https://downloads.example.com/current?temporary=1";
    sealed class IndexMock(byte[] data) : HttpMessageHandler
    {
        public bool BadRecord, BadLength;
        public int Searches;
        public string Name = December;
        public string Build = "";
        public string? MirrorList;
        public int ArchiveRequests;
        public bool OutsideArchive;
        public string MetadataUrl = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req };
            const string index = "https://files.rg-adguard.net/";
            const string record = index + "file/12345678-9876-1234-5678-123456789012";
            switch (req.RequestUri!.AbsoluteUri)
            {
                case index + "search":
                    Searches++;
                    var query = await req.Content!.ReadAsStringAsync(ct);
                    if (req.Method != HttpMethod.Post || query != "search=" + Name) throw new Exception("Unexpected index query " + query);
                    response.Content = new StringContent($"<a href=\"{record}\">Systems/English/{Name}.txt</a><a href=\"{record}\">Systems/English/{Name}</a>");
                    break;
                case record:
                    string Field(string k, string v) => $"<tr><td><b>{k}</b>:</td><td class='desc'> {v}</td></tr>";
                    response.Content = new StringContent(Field("File",BadRecord ? W11March : Name) +
                        Field("Version","Test version [" + Build + "]") + Field("SHA-1", new string('A',40)) +
                        Field("SHA-256", Convert.ToHexString(SHA256.HashData(data))) +
                        Field("Size",$"2 MB ({(BadLength?data.Length+1:data.Length)} bytes)"));
                    break;
                case FileLink: response.Content = new ByteArrayContent(data); break;
                case string url when url.StartsWith("https://archive.org/metadata/"):
                    ArchiveRequests++;
                    MetadataUrl = url;
                    if (MirrorList == null) response.StatusCode = HttpStatusCode.NotFound;
                    else response.Content = new StringContent(MirrorList);
                    break;
                case string url when url.StartsWith("https://archive.org/download/"):
                    response.RequestMessage = new HttpRequestMessage(HttpMethod.Get,
                        OutsideArchive ? "https://archive.org.example.com/disk.iso" : "https://ia001.us.archive.org/disk.iso");
                    response.Content = new ByteArrayContent(data);
                    break;
                default: throw new Exception("Unexpected connection " + req.RequestUri.Host);
            }
            return response;
        }
    }

    static async Task ExerciseWindows(string path)
    {
        var ct = CancellationToken.None;
        byte[] data = new byte[2 * 1024 * 1024];
        "CD001"u8.CopyTo(data.AsSpan(32769));
        var source = new IndexMock(data);
        using var http = new HttpClient(source);
        static string Entry(string name, string href = Landing) => $"<a href={href} target=_blank>{name} (ZeroFS)</a>";
        string catalog = Entry(W11March) + Entry(December) + Entry(December.Replace("25h2","26h1")) +
            Entry(December.Replace("en-us","en-gb").Replace("25h2","27h2")) +
            Entry(December.Replace("consumer","business").Replace("25h2","27h2")) +
            Entry(December.Replace("x64","x86").Replace("25h2","27h2")) +
            Entry(December.Replace("25h2","27h2"),"https://example.com/untrusted") +
            Entry(December.Replace("25h2","28h2"),"https://zerofs.link.example.org/f/x");
        int requests = 0;
        Feeds NewFeeds() => new(ct, (_,_) => { requests++; return Task.FromResult(catalog); },http);
        var feeds = NewFeeds();
        var win = Catalog.Identify(W11March);
        var release = await feeds.Check(win, W11March);
        Assert(release.Name == December && release.Available && release.Windows?.FilePage == Landing &&
            release.Url == "" && release.Size == data.Length, "Match same Windows edition, language, CPU and branch independently of listing order");
        Assert(win.VersionOf(W11March)=="25H2.202603" && win.VersionOf(W11November)=="25H2.202511" &&
            Catalog.Compare(release.Version,win.VersionOf(W11March))>0 &&
            Catalog.Pretty(win,release.Version)=="25H2 · Dec 26", "Compare Windows monthly refreshes including full and abbreviated month names");
        Assert(ReferenceEquals(release, await feeds.Check(win,W11November)) && source.Searches==1 && requests==1,
            "Two Windows builds share one catalog and hash lookup");
        Assert(source.ArchiveRequests == 0, "Do not guess an archive build when the index lacks one");
        source.Build="26200.10251";
        object Record(string name, string? sha1 = null, int? size = null) =>
            new { name, sha1 = sha1 ?? new string('a',40), size = (size ?? data.Length).ToString(), source="original" };
        string ListOf(params object[] records) => JsonSerializer.Serialize(new { result = records });
        source.MirrorList=ListOf(Record("another-language.exe"),Record(December));
        var mirrorFeed=NewFeeds();
        var mirrored=await mirrorFeed.Check(win,W11March);
        Assert(mirrored.Url=="https://archive.org/download/MVS_Dec_2026_26200.10251_x64_SVFSFX/"+December &&
            source.MetadataUrl=="https://archive.org/metadata/MVS_Dec_2026_26200.10251_x64_SVFSFX/files" &&
            mirrored.Hash==release.Hash && mirrored.Windows?.FilePage==Landing, "Resolve only the exact indexed monthly ISO while preserving the independent SHA-256");
        Assert(ReferenceEquals(mirrored,await mirrorFeed.Check(win,W11November)) && source.ArchiveRequests==1,
            "Share one mirror lookup for two copies of a release");
        foreach (var body in new string?[] { null, "<html>Busy</html>", "{}", ListOf(Record(December+".exe")),
            ListOf(Record(December, size:data.Length+1)), ListOf(Record(December, new string('b',40))),
            ListOf(Record(December),Record(December)), ListOf(new { name=December, source="original",
                sha1=new string('a',40), size=data.Length.ToString(), @private="true" }) })
        {
            source.MirrorList=body;
            if (await NewFeeds().Check(win,W11March) is not { Url:"", Available:true, Windows.FilePage:Landing })
                throw new Exception("Unusable archive entry did not preserve the verified fallback");
        }
        Assert(true,"Missing, malformed, private, duplicate and mismatched archive records preserve the verified fallback");
        source.Build="";
        Assert(!WindowsMedia.Compatible(win, December, W11March) && !WindowsMedia.Compatible(win, December, December.Replace("consumer","business")) &&
            !WindowsMedia.Compatible(win, December, December.Replace("en-us","fr-fr")), "Refuse older, different language or different edition images");
        Assert(Catalog.Identify("Win11_25H2_English_x64.iso").Id=="w11" && Catalog.Identify(December.Replace("_dec_","_oops_")).Id=="other",
            "Recognize Microsoft retail names without trusting malformed refresh dates");
        source.BadRecord = true;
        Assert(!(await NewFeeds().Check(win,W11November)).Available, "Reject checksum record for different filename");
        source.BadRecord = false; source.BadLength = true;
        Assert(!(await NewFeeds().Check(win,W11March)).Available, "Reject unaligned Windows reference sizes");
        source.BadLength = false;
        catalog += Entry(December.Replace("bbbbbbbb","cccccddd"));
        Assert(!(await NewFeeds().Check(win,W11March)).Available, "Ambiguous refresh requires manual selection");
        string direct="https://download.microsoft.com/media/"+December;
        catalog=Entry(December)+Entry(December,direct)+Entry(December.Replace("25h2","27h2"),direct);
        Assert((await NewFeeds().Check(win,W11March)).Url==direct, "Prefer an exact direct ISO over a landing page and ignore mislabeled links");
        var fallback = new Feeds(ct,(url,_) => url == win.Site ? Task.FromResult("Windows 11 2026 Update | Version 26H2")
            : throw new HttpRequestException("catalog offline"),http);
        var feature=await fallback.Check(win,W11March);
        Assert(feature.Version=="26H2" && !feature.Available, "Keep Microsoft feature information when a catalog is unavailable");
        source.Name=ServerDecember;
        source.Build="26100.34034";
        source.MirrorList=ListOf(Record(ServerDecember));
        catalog=Entry(ServerDecember)+Entry(ServerDecember.Replace("2025","2028"));
        var server=await NewFeeds().Check(Catalog.Identify(WServer),WServer);
        Assert(server.Name==ServerDecember && server.Version=="2025.202612", "Windows Server stays on the installed generation");
        Assert(server.Url=="https://archive.org/download/MVS_Dec_2026_SRV_2025_26100.34034_SVFSFX/"+ServerDecember,
            "Use the Server generation and exact refresh build in the mirror identifier");
        // Simulate the first refresh of a new year. These builds and filenames
        // are fixtures, not published releases or application defaults.
        const string winDec = "en-us_windows_11_consumer_editions_version_26h2_updated_dec_2026_x64_dvd_9a9c5aa2.iso";
        const string winJan = "en-us_windows_11_consumer_editions_version_26h2_updated_jan_2027_x64_dvd_11111111.iso";
        const string serverJan = "en-us_windows_server_2025_updated_january_2027_x64_dvd_22222222.iso";
        foreach (var (previous,next,build,version,item) in new[]
        {
            (winDec,winJan,"26300.11111","26H2.202701","MVS_Jan_2027_26300.11111_x64_SVFSFX"),
            (ServerDecember,serverJan,"26100.35555","2025.202701","MVS_Jan_2027_SRV_2025_26100.35555_SVFSFX")
        })
        {
            var product = Catalog.Identify(previous);
            catalog = Entry(next) + Entry(previous);
            source.Name = next;
            source.Build = build;
            source.MirrorList = ListOf(Record(previous));
            var pending = await NewFeeds().Check(product,previous);
            Assert(pending.Name==next && pending.Available && pending.Url=="" && pending.Windows?.FilePage==Landing,
                $"Keep {product.Title} on manual review while the January upload is missing");
            source.MirrorList = ListOf(Record(next));
            var january = await NewFeeds().Check(product,previous);
            Assert(january.Name==next && january.Version==version && january.Hash==release.Hash &&
                Catalog.Compare(january.Version,product.VersionOf(previous))>0 && Catalog.Pretty(product,version).EndsWith("Jan 27") &&
                source.MetadataUrl=="https://archive.org/metadata/"+item+"/files" &&
                january.Url=="https://archive.org/download/"+item+"/"+next && WindowsMedia.Compatible(product,previous,next),
                $"Resolve the simulated January 2027 {product.Title} refresh using the new year, month and build");
        }
        source.Build="";
        const string iot="en-us_windows_10_iot_enterprise_ltsc_2021_x64_dvd_257ad90f.iso";
        catalog=Entry(iot.Replace("2021","2024"))+Entry(iot.Replace("iot_",""));
        Assert(!(await NewFeeds().Check(Catalog.Identify(iot),iot)).Available, "Keep IoT LTSC separate from regular Enterprise and other years");

        using var stream=typeof(WindowsMedia).Assembly.GetManifestResourceStream("DiscShelf.WindowsArchive.tsv")!;
        using var reader=new StreamReader(stream);
        int archived=0, directArchives=0;
        var offline=new Feeds(ct,(_,_)=>throw new Exception("Legacy metadata must be offline"),http);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            string name=line.Split('\t')[0];
            var product=Catalog.Identify(name);
            var rec=await offline.Check(product,name);
            if (rec.Name!=name || !rec.Available || rec.Windows?.Archived!=true || rec.Size%2048!=0 ||
                !Regex.IsMatch(rec.Hash,"^[0-9a-f]{64}$")) throw new Exception("Invalid archived record "+name);
            if (rec.Url.StartsWith("https://archive.org/download/") && rec.Url.EndsWith("/" + name)) directArchives++;
            archived++;
        }
        Assert(archived==35,"All 35 archived XP, Vista, Windows 7, 8 and 8.1 ISOs have offline references");
        Assert(directArchives>=19,"Verified legacy archive links work without an online release check");
        const string preUpdate="en_windows_8.1_x64_dvd_2707217.iso";
        var legacy=await offline.Check(Catalog.Identify(preUpdate),preUpdate);
        Assert(legacy.Name=="en_windows_8.1_with_update_x64_dvd_6051480.iso" && legacy.Url.EndsWith(legacy.Name) &&
            WindowsMedia.Compatible(Catalog.Identify(preUpdate),preUpdate,legacy.Name), "Offer Windows 8.1 Update for matching pre-update media");
        const string xpRetail="en_windows_xp_professional_with_service_pack_3_x86_cd_x14-80428.iso";
        Assert(!(await offline.Check(Catalog.Identify(xpRetail),xpRetail)).Available, "Never switch XP retail to volume licensing");
        await Fails(() => Task.FromResult(WindowsMedia.DirectLink(Landing,release.Windows!)), "Do not download a file host landing page as an ISO");
        await Fails(() => Task.FromResult(WindowsMedia.DirectLink("http://example.com/windows.iso",release.Windows!)), "Reject insecure Windows links");
        var page=release.Windows!;
        Assert(page.BrowserPage(release.Name)==Landing && page.Listing(release.Name).StartsWith("https://massgrave.dev/windows_11_links#:~:text=")
            && (page with { FilePage="" }).BrowserPage(release.Name)==page.Listing(release.Name),
            "Open the exact Windows host page or point the browser to the matching catalog filename");
        foreach(var bad in new[]{Landing.TrimEnd('/')+"?id=1",page.Listing(release.Name),"https://zerofs.link/f/other/",
            "https://example.com/"+ServerDecember,"https://ntriver.org/drive?abc","https://127.0.0.1/file.iso",
            "https://example.com/a.iso\nhttps://example.org/b.iso","https://user:password@example.org/a.iso"})
            await Fails(()=>Task.FromResult(WindowsMedia.DirectLink(bad,page,release.Name)), "Reject pages, conflicting Windows editions and invalid links");
        Assert(WindowsMedia.DirectLink("  "+FileLink+"  ",page,release.Name)==FileLink,
            "Keep the query on a temporary direct link when pasting");
        const string aliasLink="https://downloads.example.com/Win11_25H2_English_x64.iso?temporary=1";
        Assert(WindowsMedia.DirectLink(aliasLink,page,release.Name)==aliasLink,"Accept an equivalent Windows consumer filename");
        await Fails(()=>Task.FromResult(WindowsMedia.DirectLink(aliasLink.Replace("English","French"),page,release.Name)),
            "Reject a mismatched Windows consumer alias");
        Assert(WindowsMedia.NamesIso("https://example.net/iso?filename="+release.Name+"&token=1",release.Name) &&
            !WindowsMedia.NamesIso("https://example.net/other-"+release.Name,release.Name) &&
            !WindowsMedia.NamesIso("https://example.net/"+release.Name+".html",release.Name),
            "Automatic pickup requires an exact ISO filename in the path or query");

        string dir = Directory.CreateDirectory(Path.Combine(path,"WinDrive")).FullName;
        string original=Path.Combine(dir,W11March);
        File.WriteAllText(original,"original");
        var lib=new Library(dir,()=>"mounted") { Client=http, DownloadFolder=Path.Combine(path,"WinPC"), Options=new TransferOptions(0,false,false) };
        var old=DiskFile.Read(original);
        var sink=new Sink();
        source.OutsideArchive=true;
        await Fails(()=>lib.DownloadToPc(mirrored,sink,ct),"Block archive redirects to unrelated sites");
        source.OutsideArchive=false;
        await Fails(()=>lib.DownloadToPc(mirrored with { Hash=new string('0',64) },sink,ct),
            "Reject an archive file if the independent SHA-256 disagrees");
        var fromArchive=await lib.DownloadToPc(mirrored,sink,ct);
        Assert(File.ReadAllBytes(fromArchive).SequenceEqual(data),"Download an archive ISO to the verified PC cache through an archive CDN");
        File.Delete(fromArchive);
        string local=Path.Combine(path,"browser (1).iso");
        var corrupt=(byte[])data.Clone(); corrupt[0]=123;
        File.WriteAllBytes(local,corrupt);
        await Fails(()=>lib.InstallWindowsFile(old,release,local,true,sink,ct),"Check browser ISO before writing to drive");
        await Fails(()=>lib.Download(old,release with {Url=FileLink,Hash=new string('0',64)},true,sink,ct),"Require indexed Windows SHA-256 even when optional read-back is disabled");
        await Fails(()=>lib.Download(old,release with {Name=December.Replace("en-us","de-de"),Url=FileLink},true,sink,ct),"Block wrong locale at installation");
        Assert(File.ReadAllText(original)=="original" && !Directory.Exists(Path.Combine(dir,".DiscShelf")), "Bad Windows downloads never stage on drive");
        var pc=await lib.DownloadToPc(release with {Url=WindowsMedia.DirectLink(FileLink,release.Windows!)},sink,ct);
        Assert(File.Exists(pc) && File.Exists(original),"Native direct download to PC leaves library unchanged");
        File.WriteAllBytes(pc,corrupt);
        await Fails(()=>lib.Download(old,release,true,sink,ct),"Do not trust a damaged cached Windows ISO");
        File.WriteAllBytes(pc,data);
        var installed=await lib.Download(old,release,true,sink,ct);
        Assert(File.Exists(installed.TrashPath) && File.ReadAllBytes(installed.Path).SequenceEqual(data) && !File.Exists(pc),
            "Cached Windows update needs no new link and preserves old image in Trash");
        File.WriteAllText(original,"second copy");
        File.WriteAllBytes(local,data);
        await Fails(()=>lib.InstallWindowsFile(DiskFile.Read(original),release,local,true,sink,ct),"Reject a duplicate Windows update destination");
        File.Delete(installed.Path);
        string otherDir=Directory.CreateDirectory(Path.Combine(dir,"Alongside")).FullName;
        var companion=await lib.InstallWindowsFile(DiskFile.Read(original),release,local,true,sink,ct,otherDir);
        Assert(companion.TrashPath==null && File.ReadAllText(original)=="second copy" &&
            File.ReadAllBytes(companion.Path).SequenceEqual(data) && Path.GetDirectoryName(companion.Path)==otherDir,
            "Adding a verified Windows ISO in a separate folder preserves the old image");
        var fromBrowser=await lib.InstallWindowsFile(DiskFile.Read(original),release,local,true,sink,ct);
        Assert(File.Exists(local) && Path.GetFileName(fromBrowser.Path)==December && File.Exists(fromBrowser.TrashPath),
            "Install verified browser download under its canonical name and preserve source");
    }
}
