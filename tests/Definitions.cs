using DiscShelf;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

partial class Tests
{
    public static void CatalogIds()
    {
        using var stream=typeof(Tests).Assembly.GetManifestResourceStream("DiscShelf.ExploreSamples.tsv");
        using var reader=new StreamReader(stream!);
        var samples=reader.ReadToEnd().Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t')).ToDictionary(cols=>cols[0],cols=>cols[1]);
        Console.WriteLine("Id\tProject\tEdition\tType\tExample");
        foreach(var group in ExploreCatalog.BuiltIn.Where(e=>!e.MemTest && !e.Archive).OrderBy(e=>e.Title))
            foreach(var p in group.Editions)
                Console.WriteLine($"{p.Id}\t{p.Title}\t{p.Edition}\t{(p.CompareContent?"Stable":"Versioned")}\t{samples[p.Id]}");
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
        foreach(var p in source.Set.Replacements.Values)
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
            store.Save(source);
            Catalog.Active=store.Load()!.Set;
            var debian=ExploreCatalog.Entries.Single(e=>e.Title=="Debian");
            var open=ExploreCatalog.Entries.Single(e=>e.Title=="OpenBSD");
            var p=open.Editions.Single();
            Assert(ExploreCatalog.Entries.Length==ExploreCatalog.BuiltIn.Length+1 && source.Added==2 &&
                debian.Editions.Any(e=>e.Id=="debian-edu") && debian.Editions.Single(e=>e.Id=="debian").Definition!=null &&
                ExploreCatalog.IsoEdition(p.Id)==p && ExploreCatalog.Browse("ISO images").Any(e=>e.Title==open.Title) &&
                ExploreCatalog.Browse("New to Explore").Contains(open),"One file adds a project and edition and overrides an existing ISO");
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
