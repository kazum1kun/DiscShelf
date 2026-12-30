using DiscShelf;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;

partial class Tests
{
    sealed class PublisherMock(byte[] data) : HttpMessageHandler
    {
        internal string? Redirect;
        internal string Tag="\"release1\"";
        internal int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if(req.Method==HttpMethod.Get) Downloads++;
            var r=new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content=new ByteArrayContent(data),
                RequestMessage=Redirect==null ? req : new HttpRequestMessage(req.Method,Redirect)
            };
            r.Headers.ETag=new(Tag);
            return Task.FromResult(r);
        }
    }

    static async Task ExercisePublisherDownloads(string root)
    {
        Product Of(string id)=>Catalog.Known.Single(p=>p.Id==id);
        var ct=CancellationToken.None;
        var sink=new Sink();
        var image=new byte[2*1024*1024];
        "CD001"u8.CopyTo(image.AsSpan(32769));
        var mock=new PublisherMock(image);
        using var client=new HttpClient(mock);
        var lib=new Library(Directory.CreateDirectory(Path.Combine(root,"DirectDisk")).FullName,()=>"mock"){
            Client=client,DownloadFolder=Path.Combine(root,"DirectCache"),Options=new(0,false,true)};
        Task<Installed> Add(Release r)=>lib.InstallRelease(lib.Root,null,r,true,sink,ct);
        const string iso="q4os-6.11-x64.r2.iso";
        string md5=Convert.ToHexStringLower(MD5.HashData(image));
        string hash=Convert.ToHexStringLower(SHA256.HashData(image));
        Feeds Q4(string sum)=>new(ct,(_,_)=>Task.FromResult(md5+" q4os-6.11-x64-tde.r3.iso<br />\n"+sum+" "+iso+"<br />"),client);
        var q4=await Q4(md5).Discover(Of("q4"));
        Assert(q4 is { Name:iso, Version:"6.11-2",SingleOnly:true,Hash:"" } && q4.Review?.Md5==md5,
            "Keep Q4OS Plasma separate from Trinity and preserve the revision");
        await Fails(()=>Add(q4),"Limited verification requires a separate decision");
        Assert(mock.Downloads==0 && !Directory.Exists(lib.DownloadFolder),"Cancellation before a download creates no files");
        var accepted=q4 with { Accepted=true };
        await Fails(()=>Add(accepted with { Url="https://example.org/"+iso }),"Reject an unrelated mirror");
        await Fails(()=>Add(accepted with { Review=null }),"An empty hash cannot enter the normal ISO path");
        await Fails(()=>Add(accepted with { SingleOnly=false }),"Review cannot be disabled for a limited release");
        await Fails(()=>Add(accepted with { Hash=new string('b',64) }),"A review record cannot masquerade as a published SHA-256");
        var bad=await Q4(new string('0',32)).Discover(Of("q4"));
        await Fails(()=>Add(bad with { Accepted=true }),"Reject an MD5 mismatch even with optional checks off");
        Assert(!lib.Scan().Images.Any() && !Directory.Exists(Path.Combine(lib.Root,".DiscShelf")),
            "Publisher mismatch stops before any library writes");
        var cached=await lib.DownloadToPc(accepted,sink,ct);
        Assert(File.ReadAllText(cached+".sha256")==hash,"Record a separate SHA-256 fingerprint of the PC copy");
        File.WriteAllText(cached+".sha256",new string('0',64));
        await Fails(()=>Add(accepted),"A changed cache fingerprint stops installation");
        File.WriteAllText(cached+".sha256",hash);
        var saved=await Add(accepted);
        Assert(saved.Digest==null && mock.Downloads==2 && File.Exists(saved.Path) && !File.Exists(cached+".sha256") &&
            lib.Scan().Images.Single().Product.Id=="q4","Reuse a checked cache and never report its SHA-256 as a publisher hash");
        var gnome=Of("gnomeos");
        const string portal="<a href=\"https://os.gnome.org/download/stable/51/gnome_os_x86_64.iso\">";
        mock.Redirect="https://example.org/tag/51.2/gnome_os_51.2-x86_64.iso";
        var feed=new Feeds(ct,(_,_)=>Task.FromResult(portal),client);
        await Fails(()=>feed.Discover(gnome),"Reject a GNOME redirect to an unrelated site");
        mock.Redirect="https://1270333429.rsc.cdn77.org/tag/51.2/gnome_os_51.2-x86_64.iso";
        var preview=await feed.Discover(gnome);
        Assert(preview.SingleOnly && preview.Hash=="" && preview.Version=="51.2","GNOME preview uses the versioned file");
        mock.Tag="\"release2\"";
        await Fails(()=>Add(preview with { Accepted=true }),"Reject a changed ETag before staging unverified content");
        mock.Tag="\"release1\"";
        var local=await lib.DownloadToPc(preview with {Accepted=true},sink,ct);
        using(var modified=File.OpenWrite(local)) modified.WriteByte(1);
        await Fails(()=>Add(preview with {Accepted=true}),"Reject changed data at the same size when no publisher hash exists");
        mock.Redirect=null;
        const string pika="PikaOS-Nest-Minimal-4.0-amd64-v3-26.12.30-53";
        var metadata="\"https://iso.pika-os.com/"+pika+".iso?v="+image.Length+"\",\"https://iso.pika-os.com/"+pika+".sha256\"";
        Feeds Pika(string digest)=>new(ct,(url,_)=>Task.FromResult(url.EndsWith(".json") ? metadata : digest),client);
        var pk=await Pika(hash+"  "+pika+".iso").Discover(Of("pika-minimal"));
        Assert(pk.Review==null && pk.Hash==hash && !pk.Snapshot,"PikaOS prefers its live SHA-256 when available");
        await Fails(()=>Pika(hash+"  wrong.iso").Discover(Of("pika-minimal")),"A mismatched PikaOS checksum never downgrades verification");
        var denied=new Feeds(ct,(_,_)=>throw new IOException("403",new HttpRequestException("403",null,HttpStatusCode.Forbidden)),client);
        await Fails(()=>denied.Discover(Of("pika-minimal")),"The saved PikaOS release rejects an unexpected file size");
        Assert(!Library.IsImage("arbitrary.zip") && !Library.IsImage("backup.img.bz2") && !Library.IsImage("other.bin.zip"),
            "Do not scan unrelated archives");
        const string steamName="steamdeck-oobe-repair-20260707.10-3.8.14.img.bz2";
        var archive=new byte[image.Length];
        "BZh91AY&SY"u8.CopyTo(archive);
        var valve=new PublisherMock(archive){Redirect="https://steamdeck-images.steamos.cloud/recovery/"+steamName};
        using var valveHttp=new HttpClient(valve);
        const string steamLink="'https://steamdeck-images.steamos.cloud/recovery/steamdeck-repair-latest.img.bz2'";
        await Fails(()=>new Feeds(ct,(_,_)=>Task.FromResult(steamLink),valveHttp).Discover(Of("steamdeck")),
            "SteamOS stops when the license cannot be displayed");
        var steamFeed=new Feeds(ct,(_,_)=>Task.FromResult(steamLink+"<div id=\"ssa_body\">END USER LICENSE AGREEMENT FOR STEAMOS<p>"+
            "By downloading or installing [test fixture]</p></div><input id=\"eula_check\">"),valveHttp);
        var steam=await steamFeed.Discover(Of("steamdeck"));
        var steamDisk=new Library(lib.Root,()=>"mock"){Client=valveHttp, DownloadFolder=lib.DownloadFolder,SpeedMiB=0};
        await Fails(()=>steamDisk.DownloadToPc(steam,sink,ct),"SteamOS requires explicit consent before a PC download");
        Assert(valve.Downloads==0 && steam.Review!.License!.Contains("[test fixture]"),"Only the current terms and metadata load before consent");
        var testSteam=steam with { Accepted=true, AsVhd=false };
        await steamDisk.InstallRelease(lib.Root,null,testSteam,true,sink,ct);
        var identified=lib.Scan().Images.Single(i=>i.Product.Id=="steamdeck");
        Assert(identified.Name==steamName && identified.Version==steam.Version,"A simulated SteamOS recovery archive survives rescan");
        lib.Trash(identified);
        Assert(lib.Scan().Images.Single(i=>i.Trashed).Name==steamName,"Trash recognizes the full compound extension");
        archive[0]=0;
        await Fails(()=>steamDisk.DownloadToPc(testSteam,sink,ct),"Reject a bogus recovery archive header");
        const string zipName="FydeOS_for_PC_iris_v23.2-io.bin.zip";
        byte[] ZipImage(string entry)
        {
            using var data=new MemoryStream();
            using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true))
            using(var output=zip.CreateEntry(entry,CompressionLevel.NoCompression).Open()) output.Write(image);
            return data.ToArray();
        }
        async Task InstallFyde(string entry)
        {
            var bytes=ZipImage(entry);
            using var http=new HttpClient(new Stub(bytes));
            var test=new Library(lib.Root,()=>"mock"){ Client=http, DownloadFolder=lib.DownloadFolder,SpeedMiB=0 };
            string url="https://download.fydeos.io/v23.2/"+zipName;
            string index="<a href=\""+url+"\"><h3>SHA-256 (<span data-release-field=\"file-name\">"+zipName+
                "</span>)</h3><p><code data-release-field=\"checksum\">"+Convert.ToHexStringLower(SHA256.HashData(bytes))+"</code>";
            var item=await new Feeds(ct,(_,_)=>Task.FromResult(index),http).Discover(Of("fyde-iris"));
            await test.InstallRelease(lib.Root,null,item with { AsVhd=false },true,sink,ct);
        }
        await Fails(()=>InstallFyde("../wrong.bin"),"A FydeOS ZIP must contain exactly the expected disk image");
        await InstallFyde(Path.GetFileNameWithoutExtension(zipName));
        Assert(lib.Scan().Images.Single(i=>i.Name==zipName).Product.Id=="fyde-iris","Save and rescan a verified FydeOS ZIP without extracting it");
        var s=new Feeds(ct,(url,_)=>Task.FromResult(url.EndsWith(".sha256") ? hash+"  slackware64-15.0-install-dvd.iso" :
            "href=\"slackware64-14.2-iso/\" href=\"slackware64-15.0-iso/\""));
        var slack=await s.Discover(Of("slack"));
        Assert(slack.Hash==hash && slack.Version=="15.0" && !slack.SingleOnly,"Slackware uses its publisher SHA-256 and latest DVD");
    }
}
