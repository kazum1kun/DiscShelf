using DiscShelf;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseExplore(string root)
    {
        var entries=ExploreCatalog.Entries;
        var ids=entries.SelectMany(e=>e.Editions).Select(p=>p.Id).ToArray();
        Assert(ids.Distinct().Count()==ids.Length && ids.All(id=>Catalog.Known.Single(p=>p.Id==id).Check),
            "Explore lists each supported edition once");
        Assert(!ids.Any(id=>id is "macrium" or "slack" or "unraid" or "mem" or "w11"),
            "Local, version-only and special-format products stay outside the ISO catalog");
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

    internal static async Task ExploreLive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct = timeout.Token;
        var feeds = new Feeds(ct);
        int failures = 0;
        await Parallel.ForEachAsync(ExploreCatalog.Entries.SelectMany(e => e.Editions),
            new ParallelOptions{ MaxDegreeOfParallelism=4,CancellationToken=ct }, async (product,_) =>
        {
            try
            {
                var release = await feeds.Discover(product);
                Console.WriteLine($"PASS {product.Id} {release.Name} {new Uri(release.Url).Host}");
            }
            catch(Exception e) { Interlocked.Increment(ref failures); Console.WriteLine($"FAIL {product.Id} {e.Message}"); }
        });
        if (failures != 0) throw new Exception($"{failures} catalog lookups failed.");
    }

    internal static async Task ExploreInstallLive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        var release = await new Feeds(ct).Discover(Catalog.Known.Single(p => p.Id=="virt"));
        long? size = await Web.Size(release.Url, ct);
        if (size is not (> 0 and < 110_000_000) || new Uri(release.Url).Host != "dl-cdn.alpinelinux.org")
            throw new Exception("Unexpected Alpine Virtual source or size.");
        var root=Directory.CreateDirectory(Path.GetFullPath(Path.Combine("work","explore-"+Guid.NewGuid().ToString("N")))).FullName;
        var drive=new Library(root) { DownloadFolder=Path.Combine(root,".pc-cache"),SpeedMiB=0 };
        var added=await drive.InstallRelease(root,null,release with { Size=size },true,new Sink(),ct);
        if(added.Warning!=null || added.Digest!=release.Hash || drive.Scan().Images.Single().Product.Id!="virt")
            throw new Exception("New image failed verification or recognition.");
        Console.WriteLine($"PASS {release.Name} from Alpine · {size} bytes · verified on PC and in the test library");
        drive.Trash(drive.Scan().Images.Single());
        drive.Purge(drive.Scan().Images.Single());
    }
}
