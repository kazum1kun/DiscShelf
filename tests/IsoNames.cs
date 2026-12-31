using DiscShelf;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseIsoNames(string root, Dictionary<string,string> samples)
    {
        var stamp = new DateTimeOffset(2026,12,2,1,2,3,TimeSpan.FromHours(2));
        var images = samples.Values.Where(n=>n.EndsWith(".iso",StringComparison.OrdinalIgnoreCase))
            .Select(n=>new Release("Stable",n,"https://example.test/"+n,new string('A',64)) { FileDate=stamp }).ToArray();
        var fixedNames = images.Where(r=>r.Name!=r.TargetName).ToArray();
        Assert(fixedNames.Length==15 && fixedNames.All(r=>{
            var p=Catalog.Identify(r.Name);
            return r.TargetName==r.Name[..^4]+"-2026-12-01-aaaaaaaaaa.iso" && Catalog.Identify(r.TargetName)==p &&
                r.Name==IsoNames.PublisherName(r.TargetName) && p.VersionOf(r.TargetName)==p.VersionOf(r.Name) &&
                !p.Matcher.IsMatch(r.TargetName) && r.CacheName==r.Name && p.FixedIso;
        }), "All fixed ISO editions round-trip through the dated name without changing publisher matching");
        Assert(images.Where(r=>!Catalog.Identify(r.Name).FixedIso).All(r=>r.Name==r.TargetName),
            "Leave release numbers, existing dates and Nitrux build IDs alone");
        string name=samples["bluefin"];
        var bluefin=fixedNames.Single(r=>r.Name==name);
        var fallback=bluefin with { FileDate=null };
        Assert(fallback.TargetName==name[..^4]+$"-saved-{fallback.CheckedOn:yyyy-MM-dd}-aaaaaaaaaa.iso" &&
            Catalog.Identify(fallback.TargetName.ToUpperInvariant()).Id=="bluefin" &&
            (bluefin with { Hash=new string('b',64) }).TargetName!=bluefin.TargetName,
            "Mark missing server dates and distinguish multiple snapshots on the same day");
        Assert(new[]{bluefin.TargetName.Replace("12-01","02-30"), name[..^4]+"-file-2026-12-01_250000Z.iso",
            name[..^4]+"-2026-12-01-012345678x.iso",bluefin.TargetName[..^4]+"-2026-12-01-aaaaaaaaaa.iso",
            "random-2026-12-01-aaaaaaaaaa.iso",bluefin.TargetName+".bak"}.All(n=>IsoNames.PublisherName(n)==n),
            "Do not strip unknown, invalid, doubled or incomplete date suffixes");

        var folder=Directory.CreateDirectory(Path.Combine(root,"Dated")).FullName;
        var data=DiskFixture.Bazzite();
        var hash=Convert.ToHexStringLower(SHA256.HashData(data));
        using var http=new HttpClient(new ImageHost(data));
        var lib=new Library(folder,()=>"Dated") { Client=http, DownloadFolder=Path.Combine(root,"DatedPC") };
        var sink=new Sink();
        var ct=CancellationToken.None;
        var source=Path.Combine(root,name);
        File.WriteAllBytes(source,data);
        File.SetLastWriteTimeUtc(source,stamp.UtcDateTime);
        string preview=IsoNames.Local(new(source));
        Assert(preview==name[..^4]+"-file-2026-12-01_230203Z.iso", "A local fixed-name ISO uses its UTC file date");
        File.SetLastWriteTimeUtc(source,stamp.AddHours(2).UtcDateTime);
        await Fails(()=>lib.ImportLocal(source,folder,null,null,true,sink,ct,ImageSettings.Default,preview),
            "Reject a changed import filename after review");
        var local=await lib.ImportLocal(source,folder,null,hash,true,sink,ct,new(null,true,"Local build"));
        var remote=bluefin with { Hash=hash, Size=data.Length, ExploreId="bluefin" };
        var added=await lib.InstallRelease(folder,null,remote,true,sink,ct);
        var pair=lib.Scan().Images;
        Assert(File.Exists(source) && local.Path!=added.Path && pair.Count==2 && pair.All(i=>i.Product.Id=="bluefin") &&
            pair.Single(i=>i.Pinned).VersionLabel=="Local build" && pair.Single(i=>!i.Pinned).Name==remote.TargetName &&
            added.Digest==hash && IsoNames.Local(new(added.Path))==remote.TargetName,
            "Explore coexists with a pinned local import, preserving the digest and avoiding a second date");
        string baz=Path.Combine(root,samples["baz"]);
        File.WriteAllBytes(baz,data);
        var imported=await lib.Import(baz,folder,null,null,true,sink,ct);
        Assert(Path.GetFileName(imported.Path)=="bazzite-stable-live-amd64-2026-05-15_074453Z.iso" &&
            DiskFile.Read(imported.Path).Product.Id=="baz", "Prefer the embedded ISO build date over the local timestamp");
    }
}
