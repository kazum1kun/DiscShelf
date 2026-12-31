using DiscShelf;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

partial class Tests
{
    public static void CatalogGuide()
    {
        static string Html(string s)=>System.Net.WebUtility.HtmlEncode(s);
        static string Count(int n,string unit)=>$"{n} {unit}"+(n==1?"":"s");
        foreach(var family in ExploreCatalog.BuiltIn.GroupBy(e=>e.Family).OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase))
        {
            var images=family.Where(e=>!e.LocalOnly).SelectMany(e=>e.Editions).ToArray();
            var vhds=images.Count(ExploreEntry.FixedVhd);
            var local=family.Count(e=>e.LocalOnly);
            var details=new List<string>{ Count(family.Count(),"project") };
            if(images.Length>vhds) details.Add(Count(images.Length-vhds,"ISO"));
            if(vhds>0) details.Add(Count(vhds,"fixed VHD"));
            if(local>0) details.Add(Count(local,"local import"));
            Console.WriteLine($"<details><summary>{Html(family.Key)}<small>{string.Join(" · ",details)}</small></summary><dl>");
            foreach(var e in family.OrderBy(e=>e.Title,StringComparer.OrdinalIgnoreCase))
            {
                var rank=e.Stats.Rank is int r ? " · #"+r : "";
                var labels=e.LocalOnly ? "Local import" :
                    string.Join(" &nbsp; / &nbsp; ",e.Editions.Select(p=>Html(ExploreEntry.Label(p)+(p.Indexed==null?"":" "+p.Indexed.Version))));
                Console.WriteLine($"<dt><a href=\"{Html(e.Editions[0].Site)}\">{Html(e.Title)}</a><small>{Html(e.Category)}{rank}</small></dt>");
                Console.WriteLine($"<dd>{Html(e.Summary)}<span>{labels}</span></dd>");
            }
            Console.WriteLine("</dl></details>");
        }
    }

    public static void CatalogIds()
    {
        using var stream=typeof(Tests).Assembly.GetManifestResourceStream("DiscShelf.ExploreSamples.tsv");
        using var reader=new StreamReader(stream!);
        var samples=reader.ReadToEnd().Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t')).ToDictionary(cols=>cols[0],cols=>cols[1]);
        Console.WriteLine("Id\tProject\tEdition\tType\tExample");
        foreach(var group in ExploreCatalog.BuiltIn.Where(e=>!e.MemTest && !e.Archive && !e.LocalOnly).OrderBy(e=>e.Title))
            foreach(var p in group.Editions)
                Console.WriteLine($"{p.Id}\t{p.Title}\t{p.Edition}\t{(p.Indexed!=null?"Indexed":p.CompareContent?"Stable":"Versioned")}\t{p.Indexed?.File ?? samples[p.Id]}");
    }

    sealed class CatalogServer(byte[] body) : HttpMessageHandler
    {
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            const string etag = "\"catalog-one\"";
            if (request.Headers.IfNoneMatch.SingleOrDefault()?.Tag==etag)
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotModified));
            Downloads++;
            var reply=new HttpResponseMessage { Content=new ByteArrayContent(body) };
            reply.Headers.ETag=new(etag);
            return Task.FromResult(reply);
        }
    }

    static async Task TestFullCatalog(string example)
    {
        var bundled=FullCatalog.Bundled.Set;
        var json=FullCatalog.EmbeddedJson();
        var copy=DefinitionSet.Parse(json);
        Assert(copy.Full && copy.Revision==bundled.Revision && copy.Known.Length==821 &&
            copy.Known.SequenceEqual(Catalog.BuiltIn) && copy.Index.Entries.Length==514 &&
            copy.Index.Products.Count==807 && copy.Known.Count(p=>p.Icon=="windows")==12 &&
            !copy.ChangedFrom(bundled).Any() && !copy.ProjectChanges(bundled).Any(),
            "The embedded file reimports every native, indexed and local-only project");
        var doc=JsonNode.Parse(json)!;
        Assert(!doc["projects"]!.AsArray().Any(p=>p!.AsObject().ContainsKey("nowDirect")),
            "Project metadata omits the retired download flag");
        doc["projects"]![0]!["nowDirect"]=true;
        var legacy=DefinitionSet.Parse(doc.ToJsonString());
        Assert(!legacy.ProjectChanges(bundled).Any() && legacy.Index.Products.Count==807,
            "Existing catalogs with the legacy flag retain every edition and show no project changes");
        doc["revision"]=bundled.Revision+1;
        doc["sources"]!["debian"]!["manifest"]="https://mirror.example.org/new/SHA256";
        doc["projects"]![0]!["summary"]="Updated desktop.";
        doc["projects"]![0]!["editions"]=new JsonArray("ub-mini","ubuntu");
        doc["community"]!["projects"]![0]!["rating"]=8.91m;
        var pika=doc["editions"]!.AsArray().Single(node=>node!["id"]!.GetValue<string>()=="pika-minimal")!;
        pika["fallback"]!["date"]="2026-12-31";
        doc["extensions"]!["org.example.release"]=new JsonObject { ["note"]="Optional data" };
        var additions=JsonNode.Parse(example)!["editions"]!.AsArray();
        additions.RemoveAt(2);
        doc["rules"]=additions.DeepClone();
        var set=DefinitionSet.Parse(doc.ToJsonString());
        Catalog.Active=set;
        try
        {
            var card=ExploreCatalog.Entries.First();
            Assert(card.Summary=="Updated desktop." && card.Editions[0].Id=="ub-mini" &&
                Catalog.Identify("install79.iso").Title=="OpenBSD" && ExploreCatalog.IsoEdition("debian-edu")!=null &&
                ExploreCatalog.ImageEdition("mem-vhd")?.Format=="vhd" && ExploreCatalog.ImageEdition("unraid")!.Archive &&
                Catalog.Identify("Win11_25H2_English_x64.iso").Id=="w11" &&
                set.ChangedFrom(bundled).Where(p=>!p.LocalOnly).Select(p=>p.Id).ToHashSet().SetEquals(["debian","openbsd-amd64","debian-edu","pika-minimal"]) &&
                Catalog.Identify("debian-edu-13.8.0-amd64-netinst.iso").Id=="debian-edu" &&
                ExploreCatalog.Entries.Single(e=>e.Stats.Id=="debianedu").LocalOnly,
                "A full revision changes Explore metadata, adds ordinary projects and retains special image handlers");
            Assert(Community.For("aerynOS").Rating==8.91m && set.ProjectChanges(bundled).Contains("aerynOS") &&
                ExploreCatalog.IsoEdition("pika-minimal")!.Fallback?.Date==new DateOnly(2026,12,31),
                "Apply updated ratings and dated fallback metadata to the selected catalog only");
            string sha=new('1',64);
            var feeds=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch
            {
                "https://mirror.example.org/new/SHA256"=>sha+"  debian-14.1-amd64-netinst.iso",
                _=>throw new Exception("Unexpected source "+url)
            }));
            var release=await feeds.Discover(ExploreCatalog.IsoEdition("debian")!);
            Assert(release.Url=="https://mirror.example.org/new/debian-14.1-amd64-netinst.iso" && release.Hash==sha &&
                Catalog.Identify("debian-12.0-amd64-netinst.iso")==ExploreCatalog.IsoEdition("debian"),
                "A moved checksum manifest controls download discovery and retains existing image recognition");
        }
        finally { Catalog.Active=null; }
        Assert(Catalog.Current==bundled && ExploreCatalog.Entries[0].Editions[0].Id=="ubuntu" &&
            Catalog.Identify("install79.iso").Id=="other" && Catalog.BuiltInEdition("debian").Sources["manifest"].Contains("debian.org"),
            "Switching back restores the original order, definitions and publisher URLs");
        void Reject(Action<JsonNode> edit)
        {
            var bad=JsonNode.Parse(json)!;
            edit(bad);
            try { DefinitionSet.Parse(bad.ToJsonString()); throw new Exception("Unsafe full catalog was accepted."); }
            catch(Exception e) when(e is InvalidDataException or JsonException) { }
        }
        Reject(n=>n["revision"]=0);
        Reject(n=>n["schema"]=42);
        Reject(n=>n["editions"]![0]!["pattern"]="(?<v>.*)");
        Reject(n=>n["editions"]![1]!["feed"]="mem");
        Reject(n=>n["editions"]![1]!["format"]="vhd");
        Reject(n=>n["editions"]!.AsArray().RemoveAt(0));
        Reject(n=>n["projects"]![0]!["editions"]![0]="w11");
        Reject(n=>n["projects"]![0]!["editions"]![0]="ub-mini");
        Reject(n=>n["projects"]!.AsArray().RemoveAt(0));
        Reject(n=>n["sources"]!["debian"]!["manifest"]="http://localhost/sums");
        Reject(n=>n["sources"]!["debian"]!["customScript"]="https://example.org/");
        Reject(n=>n["sources"]!["w11"]!["index"]="https://example.org/windows");
        Reject(n=>n["windowsArchive"]![0]!["sha256"]=new string('0',64));
        Reject(n=>n["community"]!["projects"]![0]!["rating"]=11);
        Reject(n=>n["extensions"]!["distrowatch"]![0]!["id"]="ubuntu");
        Reject(n=>n["extensions"]!["distrowatch"]![0]!["site"]="file:///C:/");
        Reject(n=>n["extensions"]!["distrowatch"]![0]!["rank"]=1);
        Reject(n=>n["extensions"]!["distrowatch"]![1]!["images"]![0]!.AsObject().Remove("sha256"));
        Reject(n=>n["extensions"]!["distrowatch"]![1]!["images"]![0]!["url"]="https://example.org/mismatch.iso");
        Reject(n=>n["extensions"]!["distrowatch"]![1]!["images"]![0]!["file"]="../unsafe.iso");
        Reject(n=>n["extensions"]!["distrowatch"]![1]!["images"]![0]!["sha256"]="absent");
        Reject(n=>n["community"]!["projects"]![0]!["titles"]![0]="Unknown Project");
        Reject(n=>n["editions"]!.AsArray().First(e=>e!["fallback"]!=null)!["fallback"]!["name"]="../fake.iso");
        Reject(n=>n["sources"]!["zima"]!["gitHub"]="../test");
        Reject(n=>n["sources"]!.AsObject().Remove("debian"));
        Reject(n=>n["rules"]=new JsonArray(new JsonObject { ["id"]="mem",["file"]="memtest.iso" }));
        Assert(Catalog.Current==bundled,"Reject incomplete or unsafe full catalogs before activating any part");
    }

    static async Task TestCatalogTrust(DefinitionStore store,string path,string json)
    {
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] Signed(string body,ECDsa signingKey)
        {
            var signed=signingKey.SignData(Encoding.UTF8.GetBytes(body.Replace("\r\n","\n")),HashAlgorithmName.SHA256);
            return Encoding.UTF8.GetBytes("{\"publicKey\":\""+Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo())+
                "\",\"signature\":\""+Convert.ToBase64String(signed)+"\",\"catalog\":"+body+"}");
        }
        const string address="https://github.com/example/defs/blob/main/catalog.json";
        const string raw="https://raw.githubusercontent.com/example/defs/main/catalog.json";
        var fullBytes=Signed(FullCatalog.EmbeddedJson().Trim(),key);
        var server=new CatalogServer(fullBytes);
        using (var conditional=new HttpClient(server))
        {
            var online=new DefinitionStore(path,conditional);
            var signed=await online.Fetch(address,null,CancellationToken.None);
            store.Save(signed);
            var offline=store.Load()!;
            var same=await online.Fetch(address,offline,CancellationToken.None);
            Assert(signed.Set.Full && signed.Digest==offline.Digest && same==offline && server.Downloads==1,
                "Recheck signed full metadata with a cached ETag and reuse the approved copy on HTTP 304");
            await online.Fetch("https://example.org/other.json",offline,CancellationToken.None);
            Assert(server.Downloads==2,"Keep cached server identifiers scoped to the connected catalog");
            await Fails(()=>Task.FromResult(DefinitionStore.Read(Encoding.UTF8.GetBytes(FullCatalog.EmbeddedJson()),raw)),
                "Reject unsigned full catalogs online");
        }
        var bytes=Signed(json.Trim(),key);
        var fake=new Stub(bytes);
        using var http=new HttpClient(fake);
        var feed=new DefinitionStore(path,http);
        var first=await feed.Fetch(address,null,CancellationToken.None);
        store.Save(first);
        var cached=store.Load()!;
        Assert(fake.Calls==1 && first.Url==raw && cached.Fingerprint.Length==64 && cached.Digest==first.Digest &&
            cached.Fingerprint==first.Fingerprint,"Resolve a GitHub link, verify its signature and reopen the trusted snapshot offline");
        var next=json.Trim().Replace("\"revision\": 1","\"revision\": 2");
        var update=DefinitionStore.Read(Signed(next,key),raw,cached);
        Assert(update.Set.Revision==2 && update.Fingerprint==cached.Fingerprint,"Accept newer revisions from the same publisher");
        Task Try(byte[] data)=>Task.FromResult(DefinitionStore.Read(data,raw,update));
        await Fails(()=>Try(bytes),"Reject an older online revision");
        await Fails(()=>Try(Signed(next.Replace("Install CD","Disc"),key)),"Reject changed contents under the same revision");
        await Fails(()=>Try(Signed(next,other)),"Reject an unexpected signing key");
        await Fails(()=>Try(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("Install CD","Disc"))),"Reject an altered signature payload");
        await Fails(()=>Try(Encoding.UTF8.GetBytes(json)),"Do not fetch unsigned catalog files automatically");
        await Fails(()=>Try(new byte[1_048_577]),"Reject oversized catalogs");
        await Fails(()=>Task.FromResult(DefinitionStore.SourceUrl("http://example.org/catalog.json")),"Require HTTPS catalog URLs");
        await Fails(()=>Task.FromResult(DefinitionStore.SourceUrl("https://localhost/catalog.json")),"Reject loopback catalog URLs");
        await Fails(()=>Task.FromResult(DefinitionStore.SourceUrl("https://example.org/catalog.json?token=secret")),"Do not cache credentials in catalog URLs");
        var invalid=new[]{
            json.Replace("\"schema\": 1","\"schema\": 2"),
            json.Replace("\"schema\": 1","\"schema\": 1,\"schema\":1"),
            json.Replace("\"revision\": 1","\"revision\": 1,\"script\":\"anything\""),
            json.Replace("install{version}.iso","../bad.iso"),
            json.Replace("install{version}.iso","bad(.*).iso"),
            json.Replace("install{version}.iso","debian-{version}-amd64-netinst.iso"),
            json.Replace("openbsd-amd64","debian"),
            json.Replace("openbsd-amd64","mem"),
            json.Replace("https://cdn.openbsd.org","http://example.com"),
            json.Replace("https://cdn.openbsd.org","https://127.0.0.1"),
            json.Replace("https://cdn.openbsd.org","https://{version}.example.org"),
            json.Replace("SHA256\"","{unknown}\"")
        };
        foreach(string bad in invalid)
        {
            try { DefinitionSet.Parse(bad); throw new Exception("Accepted a malformed definition"); }
            catch(Exception e) when(e is InvalidDataException or JsonException) { }
        }
        Assert(store.Load()!.Digest==cached.Digest,"Invalid source URLs, conflicts, unknown fields and failed updates leave the cache untouched");
        store.Save(null);
        Assert(store.Load()==null,"Disconnecting removes only the active definition cache");
    }

    static async Task TestDefinitionFeeds()
    {
        const string example="""
        {"schema":1,"revision":3,"editions":[
            {"id":"test-rolling","title":"Debian","edition":"Daily fixture","file":"test-stable.iso",
             "download":"https://images.example.org/{file}","checksum":"https://images.example.org/{file}.sha512","bits":512},
            {"id":"test-release","title":"Debian","edition":"Release fixture","file":"demo-{version}-amd64.iso",
             "listing":"https://images.example.org/","download":"https://images.example.org/{version}/{file}","checksum":"https://images.example.org/{version}/{file}.sha256"},
            {"id":"test-github","title":"Debian","edition":"GitHub fixture","file":"tool-{version}.iso","gitHub":"org/tool"},
            {"id":"test-mirror","title":"Debian","edition":"Mirror fixture","file":"mirror-{version}.iso","current":"mirror-10.1.iso",
             "download":"https://mirror.example.org/files/{file}/download","checksum":"https://mirror.example.org/{file}.sha256"}
        ]}
        """;
        Catalog.Active=DefinitionSet.Parse(example);
        string sha=new('1',64);
        var gh=JsonSerializer.Serialize(new { draft=false, prerelease=false, assets=new[]{new {
            name="tool-1.2.iso",digest="sha256:"+sha,browser_download_url="https://github.com/org/tool/releases/download/v1.2/tool-1.2.iso"}} });
        var feeds=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch
        {
            "https://images.example.org/test-stable.iso.sha512"=>sha+sha,
            "https://images.example.org/"=>"demo-1.5-amd64.iso demo-9.0-amd64.iso.torrent demo-1.14-amd64.iso",
            "https://images.example.org/1.14/demo-1.14-amd64.iso.sha256"=>sha,
            "https://api.github.com/repos/org/tool/releases/latest"=>gh,
            "https://mirror.example.org/mirror-10.1.iso.sha256"=>sha,
            _=>throw new Exception(url)
        }));
        var fixedIso=await feeds.Discover(ExploreCatalog.IsoEdition("test-rolling")!);
        Assert(fixedIso.Algorithm=="SHA-512" && fixedIso.TargetName!=fixedIso.Name &&
            Catalog.Identify(fixedIso.TargetName).Id=="test-rolling","Custom fixed filenames keep automatic dated naming and SHA-512");
        var release=await feeds.Discover(ExploreCatalog.IsoEdition("test-release")!);
        Assert(release.Url=="https://images.example.org/1.14/demo-1.14-amd64.iso" && release.Hash==sha,
            "Follow listings and versioned sidecars while ignoring torrent suffixes");
        var git=ExploreCatalog.IsoEdition("test-github")!;
        Assert((await feeds.Discover(git)).Hash==sha,"Use a published GitHub release asset with an exact digest");
        var explicitFile=await feeds.Discover(ExploreCatalog.IsoEdition("test-mirror")!);
        Assert(explicitFile.Url.EndsWith("/mirror-10.1.iso/download") && explicitFile.Version=="10.1" && explicitFile.Hash==sha,
            "Support a maintained filename on a mirror with a download suffix");
        await Fails(()=>new Feeds(CancellationToken.None,(_,_)=>Task.FromResult(gh.Replace("sha256:","missing:"))).Discover(git),
            "Fail closed on missing GitHub digests");
    }

    public static async Task CheckCatalog(string path, bool live)
    {
        var source=DefinitionStore.Local(path);
        Console.WriteLine(source.Summary);
        if (source.Fingerprint!="") Console.WriteLine("Key " + source.Fingerprint);
        Catalog.Active=source.Set;
        if (!live) return;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var feeds=new Feeds(timeout.Token);
        foreach(var p in source.Set.ChangedFrom(FullCatalog.Bundled.Set).Where(p=>p.Check && ExploreCatalog.Supports(p)))
        {
            var release=await feeds.Discover(p);
            Console.WriteLine($"{p.Id}   {release.Name}   {release.Algorithm}   {new Uri(release.Url).Host}");
        }
    }

    static async Task ExerciseDefinitions(string root)
    {
        using var stream=typeof(Tests).Assembly.GetManifestResourceStream("DiscShelf.Example.json");
        using var reader=new StreamReader(stream!);
        var json=reader.ReadToEnd();
        await TestFullCatalog(json);
        byte[] Bytes(string s)=>Encoding.UTF8.GetBytes(s);
        var source=DefinitionStore.Read(Bytes(json));
        var path=Path.Combine(root,"custom-catalog.json");
        var store=new DefinitionStore(path);
        var disk=Directory.CreateDirectory(Path.Combine(root,"CatalogDisk")).FullName;
        var ct=CancellationToken.None;
        var sink=new Sink();
        string Sha(byte[] data)=>Convert.ToHexStringLower(SHA256.HashData(data));
        var data=DiskFixture.Bazzite();
        var sha=Sha(data);
        var clientHandler=new Stub(data);
        using var client=new HttpClient(clientHandler);
        var lib=new Library(disk,()=>"test") {Client=client,DownloadFolder=Path.Combine(root,"CatalogPC")};
        try
        {
            var index=JsonNode.Parse(FullCatalog.EmbeddedJson())!;
            var sample=index["extensions"]!["distrowatch"]!.AsArray().Single(o=>o!["id"]!.GetValue<string>()=="slax")!["images"]![0]!;
            sample["bytes"]=data.Length;
            sample["sha256"]=sha;
            Catalog.Active=FullCatalog.Parse(index.ToJsonString());
            var slax=ExploreCatalog.Entries.Single(e=>e.Stats.Id=="slax").Editions[0];
            var iso=await new Feeds(ct).Discover(slax);
            var target=Directory.CreateDirectory(Path.Combine(root,"Indexed")).FullName;
            using var fakeClient=new HttpClient(new Stub(data));
            var indexed=new Library(target,()=>"test"){Client=fakeClient, DownloadFolder=Path.Combine(root,"IndexedPC"), Options=new(0,false,false)};
            await Fails(()=>indexed.DownloadToPc(iso with { Hash=new string('0',64) },sink,ct),
                "Reject an incorrect indexed checksum when optional checks are off");
            var ready=indexed.PcFile(iso);
            Directory.CreateDirectory(Path.GetDirectoryName(ready)!);
            File.WriteAllBytes(ready,data);
            using(var output=File.OpenWrite(ready)) output.WriteByte((byte)(data[0]^1));
            await Fails(()=>indexed.DownloadToPc(iso,sink,ct),"Reject a corrupted cached indexed ISO");
            File.WriteAllBytes(ready,data);
            string previous=Path.Combine(target,slax.Indexed!.Previous);
            File.WriteAllBytes(previous,data);
            var original=indexed.Scan().Images.Single();
            await indexed.InstallRelease(target,original,iso,true,sink,ct);
            var files=indexed.Scan().Images;
            var updated=files.Single(f=>!f.Trashed);
            Assert(updated.Product==slax && updated.Version==iso.Version && updated.Name==iso.Name && !File.Exists(previous) &&
                files.Single(f=>f.Trashed).Name==original.Name,
                "Install an indexed release over its recognized predecessor");
            const string customName="my-board.iso";
            File.WriteAllBytes(Path.Combine(target,customName),data);
            var local=ExploreCatalog.Entries.Single(e=>e.Stats.Id=="chromeos").Editions.Single();
            indexed.SaveSettings(indexed.Scan().Images.Single(f=>f.Name==customName),new(local,true,"2026"));
            var saved=indexed.Scan().Images.Single(f=>f.Name==customName);
            Assert(saved.ManualMatch && saved.Pinned && saved.Product==local && !saved.Product.Check && saved.VersionLabel=="2026",
                "Retain an explicit local-only project and version without enabling updates");

            store.Save(source);
            Catalog.Active=store.Load()!.Set;
            var debian=ExploreCatalog.Entries.Single(e=>e.Title=="Debian");
            var open=ExploreCatalog.Entries.Single(e=>e.Title=="OpenBSD");
            var p=open.Editions.Single();
            Assert(ExploreCatalog.Entries.Length==ExploreCatalog.BuiltIn.Length && source.Added==2 &&
                debian.Editions.Any(e=>e.Id=="debian-edu") && debian.Editions.Single(e=>e.Id=="debian").Definition!=null &&
                ExploreCatalog.IsoEdition(p.Id)==p && ExploreCatalog.Browse("ISO images").Any(e=>e.Title==open.Title) &&
                ExploreCatalog.Browse("New to Explore").Contains(open),"A new rule upgrades a local profile to a direct ISO without duplicating the card");
            int manifests=0;
            var feeds=new Feeds(ct,(url,_)=>Task.FromResult(url switch
            {
                "https://cdn.openbsd.org/pub/OpenBSD/"=>"<a href='7.9/'>7.9</a><a href=\"8.0/\">8.0</a><a href='snapshots/'>dev</a>",
                "https://cdn.openbsd.org/pub/OpenBSD/8.0/amd64/SHA256"=>$"SHA256 (install80.iso) = {sha}\nSHA256 (install99.iso.sig) = {sha}",
                "https://cdimage.debian.org/debian-cd/current/amd64/iso-cd/SHA256SUMS" when ++manifests==1=>
                    $"{sha}  debian-13.9-amd64-netinst.iso\n{sha}  debian-edu-13.10-amd64-netinst.iso\n{sha}  debian-13.10-amd64-netinst.iso",
                _=>throw new Exception("Unexpected URL "+url)
            }));
            var found=await feeds.Discover(p);
            Assert(found.Url=="https://cdn.openbsd.org/pub/OpenBSD/8.0/amd64/install80.iso" &&
                found.Hash==sha && found.Version=="80" && ExploreCatalog.CanAdd(found),
                "Select a stable numeric folder, BSD checksum and exact ISO");
            Assert((await feeds.Check(Catalog.Identify("debian-12.0-amd64-netinst.iso"),"debian-12.0-amd64-netinst.iso")).Version=="13.10" &&
                (await feeds.Discover(ExploreCatalog.IsoEdition("debian-edu")!)).Name=="debian-edu-13.10-amd64-netinst.iso" &&
                manifests==1,"Choose numeric versions, preserve old recognition and share the publisher listing");
            string oldPath=Path.Combine(disk,"install79.iso");
            File.WriteAllBytes(oldPath,data);
            var old=lib.Scan().Images.Single();
            lib.SaveSettings(old,new(null,true,"Legacy"));
            old=lib.Scan().Images.Single();
            await lib.InstallRelease(disk,old,found,true,sink,ct,alongside:true);
            var installed=lib.Scan().Images.Single(i=>!i.Pinned);
            Assert(installed.Product==p && installed.Version=="80" && (await feeds.Check(installed)).Name==found.Name &&
                lib.Scan().Images.Single(i=>i.Pinned).FullName==oldPath,"Install a custom ISO beside a pinned edition and recheck after scanning");
            var renamed=json.Replace("install{version}.iso","openbsd-{version}.iso");
            renamed=renamed.Replace("\"openbsd-{version}.iso\"", "\"openbsd-{version}.iso\", \"aliases\":[\"install{version}.iso\"]")
                .Replace("debian-{version}-amd64-netinst.iso","debian-install-{version}.iso");
            Catalog.Active=DefinitionSet.Parse(renamed);
            Assert(Catalog.Identify("install79.iso")==Catalog.Identify("openbsd-81.iso") &&
                Catalog.Identify("debian-12.0-amd64-netinst.iso")==Catalog.Identify("debian-install-14.iso") &&
                lib.Scan().Images.Single(i=>i.Pinned).VersionLabel=="Legacy","Change filename layouts while retaining previous built-in and imported matches");
            await TestCatalogTrust(store,path,json);
            await TestDefinitionFeeds();
        }
        finally { Catalog.Active=null; }
        Assert(Catalog.Identify("install80.iso").Id=="other" && ExploreCatalog.Entries==ExploreCatalog.BuiltIn &&
            File.Exists(Path.Combine(disk,"install80.iso")),"Reset to the bundled catalog without changing drive files");
    }
}
