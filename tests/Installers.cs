using DiscShelf;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

partial class Tests
{
    sealed class ImageHost(byte[] data) : HttpMessageHandler
    {
        public int Probes, Downloads;
        public bool IgnoreRanges;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var r=new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=req};
            if(!IgnoreRanges && req.Headers.Range?.Ranges.Single() is { From:long from,To:long to })
            {
                Probes++;
                r.StatusCode=HttpStatusCode.PartialContent;
                r.Content=new ByteArrayContent(data,(int)from,(int)(to-from+1));
                r.Content.Headers.ContentRange=new(from,to,data.Length);
            }
            else { Downloads++; r.Content=new ByteArrayContent(data); }
            return Task.FromResult(r);
        }
    }

    static async Task ExerciseInstallers(string root)
    {
        var ct=CancellationToken.None;
        var sink=new Sink();
        var disk=Directory.CreateDirectory(Path.Combine(root,"InstallerDisk")).FullName;
        Library Drive(HttpClient client)=>new(disk,()=>"test"){Client=client,DownloadFolder=Path.Combine(root,"InstallerPC")};
        string Sha(byte[] data)=>Convert.ToHexStringLower(SHA256.HashData(data));
        var iso=DiskFixture.Bazzite("2026120111223300");
        var host=new ImageHost(iso);
        using var http=new HttpClient(host);
        var lib=Drive(http);
        var feeds=new Feeds(ct,(url,_)=>Task.FromResult(Sha(iso)+"  "+Path.GetFileName(url).Replace("-CHECKSUM","")),http);
        foreach(var id in new[]{"baz","bazdeck","baznv"})
        {
            var p=Catalog.Known.Single(p=>p.Id==id);
            var r=await feeds.Discover(p);
            Assert(r.BazziteBuild==new DateTimeOffset(2026,12,1,11,22,33,TimeSpan.Zero) && r.Size==iso.Length &&
                Catalog.Identify(r.Name)==p && host.Downloads==0, "Use only a volume descriptor and checksum for "+id);
            var latest=await feeds.Check(p,r.TargetName);
            Assert(r.TargetName==r.Name[..^4]+"-2026-12-01_112233Z.iso" && Catalog.Identify(r.TargetName)==p &&
                p.VersionOf(r.TargetName)=="Stable" && Path.GetFileName(lib.PcFile(r))==r.Name &&
                latest.Name==r.Name && latest.Url==r.Url && latest.Hash==r.Hash && latest.TargetName==r.TargetName &&
                host.Downloads==0, "Recheck a dated "+id+" build against the original publisher URL and manifest");
        }
        const string file="bazzite-stable-live-amd64.iso";
        var path=Path.Combine(disk,file);
        File.WriteAllBytes(path,DiskFixture.Bazzite());
        var old=lib.Scan().Images.Single();
        var release=await feeds.Check(old.Product,file);
        Assert(old.BazziteBuild<release.BazziteBuild && old.Length==release.Size,"Compare ISO build dates even at identical size");
        var result=await lib.Download(old,release,true,sink,ct);
        Assert(result.Path==Path.Combine(disk,release.TargetName) && !File.Exists(path) && File.Exists(result.TrashPath) &&
            DiskFile.Read(result.Path).BazziteBuild==release.BazziteBuild && File.ReadAllBytes(result.Path).SequenceEqual(iso),
            "A regular update archives only the selected original and installs the dated Bazzite build");
        lib.Restore(lib.Scan().Images.Single(i=>i.Trashed));
        var original=lib.Scan().Images.Single(i=>i.Name==file);
        lib.SaveSettings(original,new(null,true,"Original"));
        original=lib.Scan().Images.Single(i=>i.Name==file);
        int count=host.Downloads;
        await Fails(()=>lib.InstallRelease(disk,original,release,true,sink,ct,alongside:true),
            "An already installed build cannot overwrite another copy");
        var next=release with { BazziteBuild=release.BazziteBuild?.AddSeconds(1) };
        Assert(count==host.Downloads && next.TargetName!=release.TargetName, "Detect collisions before downloading and distinguish same-day builds");
        lib.Trash(lib.Scan().Images.Single(i=>i.Name==release.TargetName));
        await lib.InstallRelease(disk,original,release,true,sink,ct,alongside:true);
        var pair=lib.Scan().Images.Where(i=>!i.Trashed).ToArray();
        var current=pair.Single(i=>i.Name==release.TargetName);
        Assert(pair.Length==2 && pair.Single(i=>i.Pinned).VersionLabel=="Original" && !current.Pinned &&
            current.Product==original.Product && current.BazziteBuild==release.BazziteBuild &&
            (await feeds.Check(current)).Name==file, "Keep pinned and dated Bazzite releases in one folder after a rescan");
        host.IgnoreRanges=true;
        Assert((await feeds.Check(old.Product,file)).BazziteBuild==null,"An ignored range cannot establish build order");
        var block=iso.AsSpan(32768,2048).ToArray();
        block[829]=unchecked((byte)-16);
        Assert(BazziteIso.Parse(block,iso.Length)==release.BazziteBuild?.AddHours(4),"Normalize ISO creation offsets to UTC");
        block[40]=(byte)'X';
        Assert(BazziteIso.Parse(block,iso.Length)==null && BazziteIso.Parse(iso.AsSpan(32768,2048),iso.Length-1)==null &&
            BazziteIso.Parse(DiskFixture.Bazzite("2026999900000000").AsSpan(32768,2048),iso.Length)==null,
            "Reject the wrong ISO label, length or impossible date");
        lib.Options=new(0,false,true);
        await Fails(()=>lib.DownloadToPc(release with { BazziteBuild=release.BazziteBuild?.AddDays(1) },sink,ct),
            "Block a different build even with full verification off");

        var raw=DiskFixture.Image();
        var zip=DiskFixture.Zip(raw,"install-user.img");
        var github=new ImageHost(zip);
        using var client=new HttpClient(github);
        var unraid=Drive(client);
        const string v="7.3.2-sp.2";
        string Asset(string suffix)=>"unraid-installer-"+v+"-"+suffix;
        var json=JsonSerializer.Serialize(new { tag_name="Installer-"+v, draft=false, prerelease=false,
            assets=new[]{"bundled.img.zip","online.img.zip","online.iso"}.Select(s=>new {
                name=Asset(s),browser_download_url=UnraidInstaller.Site+"/download/Installer-"+v+"/"+Asset(s),
                digest="sha256:"+Sha(zip),state="uploaded",size=zip.Length }) });
        var feed=new Feeds(ct,(url,_)=>Task.FromResult(url==UnraidInstaller.Api ? json : throw new Exception(url)),client);
        var legacy=Path.Combine(disk,"unraid-installer-7.3.2-sp.1.vhd");
        File.WriteAllText(legacy,"prior persistent installer");
        var existing=DiskFile.Read(legacy);
        var update=await feed.Check(existing.Product,existing.Name);
        Assert(Catalog.Compare(update.Version,existing.Version)>0 && update.TargetName==Asset("bundled.vhd") &&
            update.DiskBytes==raw.Length && update.Hash==Sha(zip),"Track Unraid service packs and upgrade a legacy VHD to bundled");
        var online=await feed.Discover(Catalog.Identify(Asset("online.vhd")));
        Assert(online.TargetName==Asset("online.vhd") && (await feed.Check(existing.Product,update.Name)).TargetName==update.Name &&
            (await feed.Check(Catalog.Identify(Asset("online.iso")),Asset("online.iso"))).TargetName==Asset("online.iso"),
            "Retain explicit online, ZIP and ISO editions");
        await Fails(()=>unraid.Download(existing,online,false,sink,ct),"Never substitute the online disk for a bundled installer");
        await Fails(()=>unraid.Download(existing,update with {Url="https://example.com/"+update.Name},false,sink,ct),
            "Reject a mismatched Unraid release asset");
        await Fails(()=>unraid.DownloadToPc(online,sink,ct),"Reject a bundled IMG inside an online ZIP");
        var installed=await unraid.Download(existing,update,false,sink,ct);
        Assert(File.ReadAllText(installed.TrashPath!)=="prior persistent installer" &&
            File.ReadAllBytes(installed.Path).AsSpan(0,raw.Length).SequenceEqual(raw) &&
            DiskFile.Read(installed.Path).Product==existing.Product, "Unraid retains the old VHD even in a batch without backups");
        foreach(var bad in new[]{json.Replace("Installer-"+v,"Installer-7.4.0-rc1"),json.Replace("sha256:","md5:"),
            json.Replace("\"prerelease\":false","\"prerelease\":true"),json.Replace("bundled.img.zip","other.img.zip")})
            await Fails(()=>new Feeds(ct,(_,_)=>Task.FromResult(bad),client).Check(existing.Product,existing.Name),
                "Reject ambiguous or untrusted Unraid metadata");
    }
}
