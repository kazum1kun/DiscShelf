using DiscShelf;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseExplore(string root)
    {
        var entries=ExploreCatalog.Entries;
        var measured=entries.Where(e=>e.Stats.Id!="").ToArray();
        Assert(measured.Length>=100 && Community.Titles.ToHashSet().SetEquals(measured.Select(e=>e.Title)) &&
            measured.All(e=>Regex.IsMatch(e.Stats.Id,@"^[a-z0-9-]+$") && e.Stats.Description.Contains(Community.Date) &&
                e.Stats.Page=="https://distrowatch.com/"+e.Stats.Id && e.Stats.Reviews.EndsWith("distro="+e.Stats.Id)),
            "Community project IDs, sources and dated snapshot titles match the catalog");
        Assert(measured.Select(e=>e.Stats).All(s=>
            (s.Rank==null && s.HitsPerDay==null || s.Rank>0 && s.HitsPerDay>=0) &&
            (s.Rating==null && s.Ratings==null || s.Rating is >=1 and <=10 && s.Ratings>0) &&
            (s.Rank!=null || s.Rating!=null)),
            "Ranks and scores have matching counts and independent coverage");
        var popular=ExploreCatalog.Browse("Popular").Select(e=>e.Stats).ToArray();
        Assert(popular.Length==500 && popular.Select(s=>s.Id).Distinct().Count()==500 &&
            popular.Select(s=>s.Rank!.Value).SequenceEqual(Enumerable.Range(1,500)) &&
            popular[0].Id=="cachyos" && popular[499].Id=="pelicanhpc" &&
            popular.SequenceEqual(measured.Select(e=>e.Stats).Where(s=>s.Rank!=null).Distinct().OrderBy(s=>s.Rank).Take(500)) &&
            popular.Zip(popular.Skip(1)).All(p=>p.First.HitsPerDay>=p.Second.HitsPerDay),
            "Popular uses the same three-month ranks as the cards and features shared projects once");
        var shared=Community.For("Fedora");
        Assert(shared==Community.For("Fedora Server") && shared!=Community.For("Bazzite") &&
            Community.For("openSUSE Leap")==Community.For("openSUSE Tumbleweed") &&
            Community.For("Ubuntu")!=Community.For("Kubuntu") &&
            ExploreCatalog.Browse("Fixed VHDs").All(e=>e.Stats==Community.For(e.Title)),
            "Share the project across editions and formats without assigning parent scores to derivatives");
        var none=Community.For("No such distribution");
        var scoreOnly=none with {Id="test",FeaturedTitle="Test",Rating=8.9m,Ratings=1};
        var rankOnly=none with {Id="test",FeaturedTitle="Test",Rank=15,HitsPerDay=50};
        Assert(none.Bars==0 && none.Count=="" && none.Score=="No ratings" && none.RankLabel=="Unranked" &&
            scoreOnly.Bars==0 && scoreOnly.Score==8.9m.ToString("0.00") && scoreOnly.Description.EndsWith("1 reader rating") &&
            rankOnly.Score=="No ratings" && rankOnly.Count=="" &&
            new[]{1,10,11,25,26,50,51,100,101,350}.Select(n=>(rankOnly with {Rank=n}).Bars).SequenceEqual([5,5,4,4,3,3,2,2,1,1]),
            "Show five popularity bands without inventing a score or rank when data is missing");
        var ids=entries.SelectMany(e=>e.Editions).Select(p=>p.Id).ToArray();
        Assert(ids.Distinct().Count()==ids.Length && ids.All(id=>Catalog.Known.Single(p=>p.Id==id) is {Check:true} or {LocalOnly:true}),
            "Explore lists each supported edition once");
        Assert(!ids.Any(id=>id is "macrium" or "w11"),
            "Local and Windows installers stay outside Explore");
        var memory = entries.Single(e=>e.Title=="MemTest86");
        Assert(memory.Match("PassMark ISO")?.Id=="mem" && memory.Match("MemTest86 VHD")?.Id=="mem-vhd" &&
            memory.Match("RAM")!=null && memory.Category=="Recovery" && !memory.IsEditionSearch("MemTest86 Free") &&
            ExploreCatalog.Browse("ISO images").Single(e=>e.MemTest).Editions.Single().Id=="mem" &&
            ExploreCatalog.Browse("Fixed VHDs").Single(e=>e.MemTest).Editions.Single().Id=="mem-vhd",
            "Find both MemTest86 formats under their own Explore filters");
        var indexed=Catalog.Known.Where(p=>p.Indexed!=null).ToArray();
        var offline=new Feeds(CancellationToken.None,(url,_)=>throw new Exception("Unexpected request for "+url));
        int recognized=0;
        foreach(var product in indexed)
        {
            var iso=product.Indexed!;
            var release=await offline.Discover(product);
            if(!release.IndexedHash || !ExploreCatalog.CanAdd(release) || release.Hash!=iso.Sha256 ||
                release.Size!=iso.Bytes || release.Url!=iso.Url || Catalog.Identify(iso.File)!=product ||
                product.VersionOf(iso.File)!=iso.Version || ExploreCatalog.CanAdd(release with {Hash=new string('0',64)}))
                throw new Exception("Indexed ISO mismatch: "+iso.File);
            if(iso.Previous=="") continue;
            if (Catalog.Identify(iso.Previous)!=product || product.VersionOf(iso.Previous)!=iso.PreviousVersion)
                throw new Exception("Previous ISO mismatch: "+iso.Previous);
            recognized++;
        }
        Assert(indexed.Length==417 && recognized==278,"Resolve every indexed release and previous filename offline without accepting a changed hash");
        var profiles=entries.Where(e=>e.LocalOnly).ToArray();
        Assert(profiles.Length==119 && profiles.All(e=>e.Stats.Rank!=null && !e.Editions.Single().Check &&
            e.ForFormat(false)==null && e.ForFormat(true)==null && !e.Editions.Single().Matcher.IsMatch("unrelated.iso")),
            "Local import profiles never advertise a direct download or capture unrelated images");
        await ExerciseDistroFeeds(root,entries.SelectMany(e=>e.Editions).Where(p=>p.Indexed==null && !p.LocalOnly).Select(p=>p.Id).ToArray());
        await ExercisePublisherDownloads(root);
        await ExerciseDiskImages(root);
        await ExerciseInstallers(root);
        Assert(entries.Single(e=>e.Title=="Linux Mint").Match("mint xfce")?.Id=="mintxfce" &&
            entries.Single(e=>e.Title=="Fedora").Match("fedora kde")?.Id=="fed",
            "Search project and edition together");
        Product ProductOf(string id)=>Catalog.Known.Single(p=>p.Id==id);
        var ct=CancellationToken.None;
        const string name="ubuntu-26.04.1-desktop-amd64.iso";
        var hash=new string('f',64);
        var feeds=new Feeds(ct,(url,_)=>Task.FromResult(url switch
        {
            "https://releases.ubuntu.com/"=>"<a href=\"26.10/\"></a><a href=\"26.04/\"></a>",
            "https://releases.ubuntu.com/26.04/SHA256SUMS"=>hash+" *"+name,
            "https://releases.ubuntu.com/26.10/SHA256SUMS"=>hash+" *ubuntu-26.10-desktop-amd64.iso",
            "https://download.bazzite.gg/bazzite-deck-stable-live-amd64.iso-CHECKSUM"=>hash+" *bazzite-deck-stable-live-amd64.iso",
            _=>throw new Exception("Unexpected site "+url)
        }));
        var ubuntu=await feeds.Discover(ProductOf("ubuntu"));
        Assert(ubuntu.Name==name && ExploreCatalog.CanAdd(ubuntu) &&
            (await feeds.Check(ProductOf("ubuntu"),"ubuntu-25.10-desktop-amd64.iso")).Version=="26.10",
            "New Ubuntu images default to LTS while existing non-LTS images keep their branch");
        Assert((await feeds.Discover(ProductOf("bazdeck"))).Name=="bazzite-deck-stable-live-amd64.iso",
            "Resolve a stable Bazzite edition without any local image");
        await Fails(()=>feeds.Discover(ProductOf("w11")),"Reject unsupported discovery without a network request");
        var library=new Library(Directory.CreateDirectory(Path.Combine(root,"ExploreDisk")).FullName,()=>"test");
        var sink=new Sink();
        Task Add(Release r)=>library.InstallRelease(library.Root,null,r,true,sink,ct);
        await Fails(()=>Add(ubuntu with { ExploreId="debian" }),"Reject a changed project on a new install");
        await Fails(()=>Add(ubuntu with { ExploreId=null }),"Reject a new image without a catalog selection");
        string existing=Path.Combine(library.Root,ubuntu.Name);
        File.WriteAllText(existing,"keep");
        await Fails(()=>Add(ubuntu),"Never overwrite an existing file from Explore");
        Assert(File.ReadAllText(existing)=="keep" && !Directory.Exists(Path.Combine(library.Root,".DiscShelf")),
            "No writes to an occupied destination");
    }

    static async Task ExerciseDistroFeeds(string root,string[] ids)
    {
        // Captured filenames only. These examples never supply a version or URL to the app.
        using var stream=typeof(Tests).Assembly.GetManifestResourceStream("DiscShelf.ExploreSamples.tsv");
        using var reader=new StreamReader(stream!);
        var examples=reader.ReadToEnd().Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t')).ToDictionary(cols=>cols[0],cols=>cols[1]);
        Assert(examples.Keys.ToHashSet().SetEquals(ids), "A real filename sample exists for every Explore edition");
        await ExerciseIsoNames(root, examples);
        var dir=Directory.CreateDirectory(Path.Combine(root,"Examples")).FullName;
        foreach(var file in examples.Values)
        {
            if(Path.GetFileName(file)!=file || !Library.IsImage(file)) throw new InvalidDataException("Unexpected sample filename.");
            File.WriteAllText(Path.Combine(dir,file),"TEST");
        }
        var scan=new Library(dir,()=>"Samples").Scan();
        Assert(scan.Images.Count==examples.Count && scan.Images.All(i=>examples[i.Product.Id]==i.Name &&
            (i.Version=="Stable" || Catalog.Compare(i.Version,"0")>0) &&
            Catalog.Known.Count(p=>p.Matcher.IsMatch(i.Name))==1), "Library scan recognizes every sample exactly once with a usable version");
        Assert(ExploreCatalog.Entries.All(e=>e.Editions.All(p=>p.Title==e.Title && p.Icon==e.Icon &&
            Web.Https(p.Site).Host.Length>0)), "Project editions share an identity and supply HTTPS project pages");
        Product Of(string id)=>Catalog.Known.Single(p=>p.Id==id);
        Assert(ExploreCatalog.Entries.Single(e=>e.Title=="Fedora Atomic").Match("Fedora Kinoite")?.Id=="fed-kinoite" &&
            ExploreCatalog.Entries.Single(e=>e.Title=="Debian").Match("Debian Live KDE")?.Id=="deblive-kde" &&
            ExploreCatalog.Entries.Single(e=>e.Title=="Xubuntu").Match("Xubuntu minimal")?.Id=="xubuntu-minimal",
            "Desktop, atomic and minimal searches target the requested edition");
        Assert(Catalog.Identify("debian-live-14.2.0-arm64-xfce.iso").Id=="other" &&
            Catalog.Identify("Zorin-OS-18-Core-Beta-64-bit.iso").Id=="other" &&
            Catalog.Identify("Zorin-OS-18-Pro-64-bit.iso").Id=="other" &&
            Catalog.Identify("xcp-ng-9.0-alpha.iso").Id=="other",
            "Ignore other architectures, test releases and paid Zorin images");
        var hash=new string('c',64);
        var wrong=new string('b',64);
        var f=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch
        {
            "https://releases.ubuntu.com/" => "<a href=\"26.04/\"> <a href=\"26.10/\">",
            "https://cdimage.ubuntu.com/xubuntu/releases/" => "<a href=\"26.04/\"> <a href=\"26.10/\"> <a href=\"28.04/\">",
            "https://cdimage.ubuntu.com/xubuntu/releases/26.04/release/SHA256SUMS" =>
                wrong+" *xubuntu-26.04.8-desktop-amd64.iso\n"+hash+" *xubuntu-26.04.1-minimal-amd64.iso",
            "https://cdimage.ubuntu.com/xubuntu/releases/26.10/release/SHA256SUMS" => hash+" *xubuntu-26.10-minimal-amd64.iso",
            "https://download.rockylinux.org/pub/rocky/" => "<a href=\"9/\"> <a href=\"10/\"> <a href=\"11.0/\">",
            "https://download.rockylinux.org/pub/rocky/10/isos/x86_64/CHECKSUM" =>
                "SHA256 (Rocky-10.3-x86_64-minimal.iso) = "+hash,
            "https://download.rockylinux.org/pub/rocky/9/isos/x86_64/CHECKSUM" =>
                "SHA256 (Rocky-9.6-x86_64-minimal.iso) = "+hash+"\nSHA256 (Rocky-9.6-x86_64-dvd.iso) = "+hash,
            "https://fedoraproject.org/releases.json" =>
                "[{\"arch\":\"x86_64\",\"version\":\"47\",\"link\":\"https://download.fedoraproject.org/pub/alt/releases/test/47_Beta/Labs/x86_64/iso/Fedora-Games-Live-47-1.1.x86_64.iso\",\"sha256\":\""+wrong+"\"},"+
                "{\"arch\":\"x86_64\",\"version\":\"46\",\"link\":\"https://download.fedoraproject.org/pub/alt/releases/46/Labs/x86_64/iso/Fedora-Games-Live-46-1.1.x86_64.iso\",\"sha256\":\""+hash+"\"}]",
            "https://mirror.umd.edu/zorin/" => "<a href=\"18/\">",
            "https://mirror.umd.edu/zorin/18/SHA256SUMS.txt" => wrong+"  Zorin-OS-18-Core-64-bit-r3.iso\n"+
                hash+"  Zorin-OS-18.2-Core-64-bit.iso\n"+wrong+"  Zorin-OS-18.2-Lite-64-bit.iso",
            "https://help.zorin.com/docs/getting-started/check-the-integrity-of-your-copy-of-zorin-os/" =>
                "Zorin OS 18.2 Core 64-bit:</strong> <code>"+hash+"</code> Zorin OS 18.2 Lite 64-bit:</strong> <code>"+hash+"</code>",
            "https://clonezilla.org/downloads/stable/data/CHECKSUMS.TXT" =>
                "### B3SUMS:\n"+wrong+"  clonezilla-live-3.3.5-12-amd64.iso\n### SHA256SUMS:\n"+hash+"  clonezilla-live-3.3.5-12-amd64.iso\n### SHA512SUMS:",
            _=>throw new Exception("Unexpected URL "+url)
        }));
        var xubuntu=await f.Discover(Of("xubuntu-minimal"));
        Assert(xubuntu.Hash==hash && xubuntu.Version=="26.04.1" &&
            (await f.Check(Of("xubuntu-minimal"),"xubuntu-25.10-minimal-amd64.iso")).Version=="26.10",
            "Ubuntu flavors keep the installed branch and reject future development directories");
        Assert((await f.Discover(Of("rocky-minimal"))).Version=="10.3" &&
            (await f.Check(Of("rocky-minimal"),"Rocky-9.5-x86_64-minimal.iso")).Version=="9.6",
            "New Rocky images use the latest major, existing images stay on their major");
        const string oldDvd="Rocky-9.5-x86_64-dvd.iso";
        Assert((await f.Check(Catalog.Identify(oldDvd),oldDvd)).Name=="Rocky-9.6-x86_64-dvd.iso",
            "Identify and update the older Rocky DVD naming scheme");
        Assert((await f.Discover(Of("fed-games"))).Hash==hash,"Skip Fedora Labs beta paths, even with numeric versions");
        Assert((await f.Discover(Of("zorin-core"))).Version=="18.2","Zorin point releases sort above older revisions");
        await Fails(()=>f.Discover(Of("zorin-lite")),"Reject disagreeing publisher and mirror hashes");
        Assert((await f.Discover(Of("clone"))).Hash==hash,"Read Clonezilla SHA256 independently of other 64-digit digests");
        using var request=new HttpRequestMessage(HttpMethod.Head,"https://os.tuxedocomputers.com/TUXEDO-OS-202612231528.iso");
        using var response=new HttpResponseMessage { RequestMessage=request, Content=new StringContent("test") };
        Assert(!Web.ImageContent(response),"Reject a small text response even from the TUXEDO server");
        response.Content.Headers.ContentLength=4946890752L;
        Assert(Web.ImageContent(response),"Accept TUXEDO’s text/plain label on its full-size versioned ISO");
        response.Content.Headers.ContentType=new("text/html");
        Assert(!Web.ImageContent(response),"Reject HTML in place of an ISO");
        response.Content.Headers.ContentType=new("text/plain");
        request.RequestUri=new("https://example.org/TUXEDO-OS-202612231528.iso");
        Assert(!Web.ImageContent(response),"Keep the content type exception limited to the publisher");
        const string primary="https://distrib-coffee.ipsl.jussieu.fr/pub/linux/Mageia/iso/";
        const string mirror="https://mirror.math.princeton.edu/pub/mageia/iso/";
        const string dvd="Mageia-10-x86_64";
        var fallback=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch {
            primary=>throw new IOException("Timed out"),
            mirror=>"<a href=\"10/\"> <a href=\"cauldron/\">",
            mirror+"10/"+dvd+"/"+dvd+".iso.sha512"=>hash+hash+"  "+dvd+".iso",
            _=>throw new Exception("Unexpected mirror "+url)
        }));
        var found=await fallback.Discover(Of("mageia"));
        Assert(found.Algorithm=="SHA-512" && found.Url==mirror+"10/"+dvd+"/"+dvd+".iso",
            "Use a second Mageia mirror for both the image and SHA-512 after an outage");
        var mismatch=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch {
            primary=>"<a href=\"10/\">",
            primary+"10/"+dvd+"/"+dvd+".iso.sha512"=>hash+hash+"  Mageia-10-i686.iso",
            _=>throw new Exception("Unexpected fallback after conflicting data")
        }));
        await Fails(()=>mismatch.Discover(Of("mageia")),"Do not bypass a mismatched filename using a mirror");
        Assert(ExploreCatalog.Entries.All(e=>e.Editions.Length>0 && e.Editions.All(ExploreCatalog.Supports)) &&
            ExploreCatalog.Browse("Fixed VHDs").SelectMany(e=>e.Editions).Count()==7,
            "All projects have recognized editions and fixed VHDs have their own filter");
        Assert(ExploreCatalog.Browse("Popular").Select(e=>e.Title).Distinct().Count()==500 &&
            ExploreCatalog.Browse("New to Explore").Any(e=>e.Title=="RakuOS"),"Popular and new collections resolve to distinct projects");
        var recent=new Feeds(CancellationToken.None,(url,_)=>Task.FromResult(url switch
        {
            "https://omarchy.org/"=>"<a href=\"https://iso.omarchy.org/omarchy-9.1.1-aarch64.iso\">Arm</a>"+
                "<a href=\"https://iso.omarchy.org/omarchy-4.6.3-x86.iso\">64-bit PC</a>",
            "https://iso.omarchy.org/omarchy-4.6.3-x86.iso.sha256"=>hash+"  omarchy-4.6.3-x86.iso",
            "https://www.anduinos.com/"=>"<a href=\"https://cf.anduinos.com/AnduinOS-2.1.4-amd64.sha256\">"+
                "<a href=\"https://cf.anduinos.com/AnduinOS-2.0.9-amd64.sha256\">",
            "https://cf.anduinos.com/AnduinOS-2.0.9-amd64.sha256"=>hash+"  AnduinOS-2.0.9-amd64.iso",
            "https://kde-linux-images.s3.kde.org/testing/SHA256SUMS"=>wrong+"  kde-linux_202611020235.iso\n"+hash+"  kde-linux_202612290254.iso",
            "https://dl.rakuos.org/kde/rakuos-kde-latest-amd64.iso.sha256"=>hash+"  output/rakuos-kde-latest-amd64.iso",
            "https://dl.rakuos.org/niri/rakuos-niri-latest-amd64.iso.sha256"=>wrong+"  output/rakuos-kde-latest-amd64.iso",
            "https://pearos.xyz/assets/data/nicecore-versions.json"=>"[{\"status\":\"Available\",\"download\":\"https://example.net/pearOS-NiceC0re-2026.12-x86_64.iso\",\"sha256\":\""+hash+"\"}]",
            _=>throw new Exception("Unexpected URL "+url)
        }));
        Assert((await recent.Discover(Of("omarchy"))).Version=="4.6.3","Omarchy selects the x86 build and ignores ARM");
        Assert((await recent.Check(Of("anduin-2.0"),"AnduinOS-2.0.5-amd64.iso")).Version=="2.0.9",
            "AnduinOS LTS never switches to Fast Track");
        var testing=await recent.Discover(Of("kdelinux"));
        Assert(testing.SingleOnly && testing.Hash==hash,"Testing images stay out of Update all");
        var raku=await recent.Discover(Of("raku-kde"));
        Assert(raku.Hash==hash && Of("raku-kde").CompareContent,"Use a content comparison when a publisher reuses the filename");
        await Fails(()=>recent.Discover(Of("raku-niri")),"Reject an adjacent desktop's checksum");
        await Fails(()=>recent.Discover(Of("pear")),"Reject an unexpected host in the pearOS download list");
    }

    internal static async Task ExploreLive(bool checkLinks=false, bool additionsOnly=false, string[]? selected=null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(9));
        var ct = timeout.Token;
        var feeds = new Feeds(ct);
        int failures = 0;
        var products=ExploreCatalog.Browse(additionsOnly ? "New to Explore" : null)
            .Where(e=>!e.LocalOnly).SelectMany(e=>e.Editions).ToArray();
        if(selected is { Length: >0 })
            products=selected.Distinct().Select(id=>products.Single(p=>p.Id==id)).ToArray();
        await Parallel.ForEachAsync(products,
            new ParallelOptions{ MaxDegreeOfParallelism=4,CancellationToken=ct }, async (product,_) =>
        {
            try
            {
                var release = await feeds.Discover(product);
                if (Catalog.Identify(release.Name)!=product)
                    throw new Exception("Filename does not round-trip through the library.");
                if (product.Indexed==null && release.Version!="Stable" && Catalog.Compare(release.Version,"0")<=0)
                    throw new Exception("Unusable release number.");
                if(product.Archive && (!release.AsVhd || Catalog.Identify(release.TargetName)!=product ||
                    product.VersionOf(release.TargetName)!=release.Version || (await feeds.Check(product,release.Name)).AsVhd))
                    throw new Exception("Archive and VHD formats did not round-trip through Explore.");
                var update=await feeds.Check(product,release.TargetName);
                if (update.Name!=release.Name || update.TargetName!=release.TargetName || update.Hash!=release.Hash || update.Review!=release.Review)
                    throw new Exception("Update check did not resolve to the selected edition.");
                // Discover already downloaded and inspected the complete PassMark ZIP.
                if(checkLinks && release.Package==null)
                {
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(TimeSpan.FromSeconds(45));
                    using var head=new HttpRequestMessage(product.Indexed==null ? HttpMethod.Head : HttpMethod.Get,release.Url);
                    if (product.Indexed!=null) head.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(32768,32775);
                    using var r=await Web.Http.SendAsync(head,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
                    Web.Https(r.RequestMessage!.RequestUri!.AbsoluteUri);
                    long? length=r.Content.Headers.ContentRange?.Length ?? r.Content.Headers.ContentLength;
                    if(!r.IsSuccessStatusCode || length is <= 1048576 || !Web.ImageContent(r) ||
                        product.Indexed!=null && length!=release.Size)
                        throw new Exception($"{head.Method} {(int)r.StatusCode} {r.Content.Headers.ContentType} {release.Url}");
                    release.Review?.CheckResponse(r);
                    if(product.Indexed!=null && r.StatusCode==System.Net.HttpStatusCode.PartialContent)
                    {
                        if(r.Content.Headers.ContentRange?.From!=32768 || r.Content.Headers.ContentLength!=8 ||
                            !(await r.Content.ReadAsByteArrayAsync(deadline.Token)).AsSpan(1,5).SequenceEqual("CD001"u8))
                            throw new Exception("Incorrect indexed ISO signature.");
                    }
                    if(additionsOnly && product.Indexed==null && product.Id!="steamdeck")
                    {
                        var start=product.Archive ? 0 : 32768;
                        using var sample=new HttpRequestMessage(HttpMethod.Get,release.Url);
                        sample.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(start,start+7);
                        using var response=await Web.Http.SendAsync(sample,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
                        if(response.StatusCode!=System.Net.HttpStatusCode.PartialContent ||
                            response.Content.Headers.ContentRange?.From!=start ||
                            response.Content.Headers.ContentRange?.Length!=(release.Size ?? r.Content.Headers.ContentLength) ||
                            response.Content.Headers.ContentLength!=8 || !Web.ImageContent(response))
                            throw new Exception("Invalid range response or length.");
                        var bytes=await response.Content.ReadAsByteArrayAsync(deadline.Token);
                        if(product.Archive ? !bytes.AsSpan().StartsWith("PK"u8) : !bytes.AsSpan(1,5).SequenceEqual("CD001"u8))
                            throw new Exception("Incorrect file signature.");
                    }
                }
                if (product.Bazzite && (release.BazziteBuild==null || update.BazziteBuild!=release.BazziteBuild))
                    throw new Exception("Missing or inconsistent Bazzite build date.");
                Console.WriteLine($"PASS {product.Id} {release.Name} {new Uri(release.Url).Host} {release.BazziteBuild:u} {release.TargetSize}");
            }
            catch(Exception e) { Interlocked.Increment(ref failures); Console.WriteLine($"FAIL {product.Id} {e.Message}"); }
        });
        if (failures != 0) throw new Exception($"{failures} catalog lookups failed.");
    }

    internal static async Task ExploreInstallLive(string id="virt")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        string host=id switch { "trisquel-trisquel-netinst"=>"mirror.math.princeton.edu",
            "ub-mini"=>"cdimage.ubuntu.com","virt"=>"dl-cdn.alpinelinux.org",_=>throw new ArgumentException(nameof(id)) };
        var feeds=new Feeds(ct);
        var product=Catalog.Known.Single(p=>p.Id==id);
        var release=await feeds.Discover(product);
        long? size = await Web.Size(release.Url, ct);
        if (size is not (> 0 and < 145_000_000) || new Uri(release.Url).Host != host)
            throw new Exception("Unexpected ISO source or size.");
        var root=Directory.CreateDirectory(Path.GetFullPath(Path.Combine("work","explore-"+Guid.NewGuid().ToString("N")))).FullName;
        var drive=new Library(root) { DownloadFolder=Path.Combine(root,".pc-cache"),SpeedMiB=0 };
        var added=await drive.InstallRelease(root,null,release with { Size=size },true,new Sink(),ct);
        var installed=drive.Scan().Images.Single();
        var recheck=await feeds.Check(installed.Product,installed.Name);
        if(added.Warning!=null || added.Digest!=release.Hash || installed.Product.Id!=id ||
           recheck.Hash!=release.Hash || recheck.Version!=installed.Version)
            throw new Exception("New image failed verification or recognition.");
        Console.WriteLine($"PASS {release.Name} · {size} bytes · verified on PC, in the test library and on recheck");
        drive.Trash(drive.Scan().Images.Single());
        drive.Purge(drive.Scan().Images.Single());
    }
}
