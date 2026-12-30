using DiscShelf;
using System.Net;
using System.Security.Cryptography;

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
                        Field("SHA-256", Convert.ToHexString(SHA256.HashData(data))) +
                        Field("Size",$"2 MB ({(BadLength?data.Length+1:data.Length)} bytes)"));
                    break;
                case FileLink: response.Content = new ByteArrayContent(data); break;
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
        catalog=Entry(ServerDecember)+Entry(ServerDecember.Replace("2025","2028"));
        var server=await NewFeeds().Check(Catalog.Identify(WServer),WServer);
        Assert(server.Name==ServerDecember && server.Version=="2025.202612", "Windows Server stays on the installed generation");
        const string iot="en-us_windows_10_iot_enterprise_ltsc_2021_x64_dvd_257ad90f.iso";
        catalog=Entry(iot.Replace("2021","2024"))+Entry(iot.Replace("iot_",""));
        Assert(!(await NewFeeds().Check(Catalog.Identify(iot),iot)).Available, "Keep IoT LTSC separate from regular Enterprise and other years");

        using var stream=typeof(WindowsMedia).Assembly.GetManifestResourceStream("DiscShelf.WindowsArchive.tsv")!;
        using var reader=new StreamReader(stream);
        int archived=0;
        var offline=new Feeds(ct,(_,_)=>throw new Exception("Legacy metadata must be offline"),http);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            string name=line.Split('\t')[0];
            var product=Catalog.Identify(name);
            var rec=await offline.Check(product,name);
            if (rec.Name!=name || !rec.Available || rec.Windows?.Archived!=true || rec.Size%2048!=0 ||
                !Regex.IsMatch(rec.Hash,"^[0-9a-f]{64}$")) throw new Exception("Invalid archived record "+name);
            archived++;
        }
        Assert(archived==35,"All 35 archived XP, Vista, Windows 7, 8 and 8.1 ISOs have offline references");
        const string preUpdate="en_windows_8.1_x64_dvd_2707217.iso";
        var legacy=await offline.Check(Catalog.Identify(preUpdate),preUpdate);
        Assert(legacy.Name=="en_windows_8.1_with_update_x64_dvd_6051480.iso" && legacy.Url.EndsWith(legacy.Name) &&
            WindowsMedia.Compatible(Catalog.Identify(preUpdate),preUpdate,legacy.Name), "Offer Windows 8.1 Update for matching pre-update media");
        const string xpRetail="en_windows_xp_professional_with_service_pack_3_x86_cd_x14-80428.iso";
        Assert(!(await offline.Check(Catalog.Identify(xpRetail),xpRetail)).Available, "Never switch XP retail to volume licensing");
        await Fails(() => Task.FromResult(WindowsMedia.DirectLink(Landing,release.Windows!)), "Do not download a file host landing page as an ISO");
        await Fails(() => Task.FromResult(WindowsMedia.DirectLink("http://example.com/windows.iso",release.Windows!)), "Reject insecure Windows links");

        string dir = Directory.CreateDirectory(Path.Combine(path,"WinDrive")).FullName;
        string original=Path.Combine(dir,W11March);
        File.WriteAllText(original,"original");
        var lib=new Library(dir,()=>"mounted") { Client=http, DownloadFolder=Path.Combine(path,"WinPC"), Options=new TransferOptions(0,false,false) };
        var old=DiskFile.Read(original);
        var sink=new Sink();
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
        var fromBrowser=await lib.InstallWindowsFile(DiskFile.Read(original),release,local,true,sink,ct);
        Assert(File.Exists(local) && Path.GetFileName(fromBrowser.Path)==December && File.Exists(fromBrowser.TrashPath),
            "Install verified browser download under its canonical name and preserve source");
    }
}
