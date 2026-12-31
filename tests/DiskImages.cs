using DiscShelf;
using System.Buffers.Binary;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseDiskImages(string root)
    {
        var ct=CancellationToken.None;
        var sink=new Sink();
        var raw=DiskFixture.Image();
        var zip=DiskFixture.Zip(raw);
        var bz=DiskFixture.Bzip(raw);
        string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
        var zName=DiskFixture.Fyde;
        var sName=DiskFixture.Steam;
        var steamUri="https://steamdeck-images.steamos.cloud/recovery/"+sName;
        var zipUri="https://download.fydeos.io/v23.2/"+zName;
        Release Fyde(byte[] data)=>new Release("23.2",zName,zipUri,Hash(data),Size:data.Length)
            { ExploreId="fyde-iris",AsVhd=true, DiskBytes=raw.Length };
        Release Deck(byte[] data)=>new Release(Catalog.Identify(sName).VersionOf(sName),sName,steamUri,"",SingleOnly:true,Size:data.Length)
            { ExploreId="steamdeck",AsVhd=true,Accepted=true,Review=new("steamdeck",steamUri,sName,data.Length,"\"release1\"",null,"test terms") };
        var fyde=Fyde(zip);
        var steam=Deck(bz);
        var disk=Directory.CreateDirectory(Path.Combine(root,"Convert")).FullName;
        var cache=Path.Combine(root,"DiskCache");
        string mount="original";
        Library Test(HttpClient http)=>new(disk,()=>mount){Client=http,DownloadFolder=cache,SpeedMiB=0};
        var mock=new PublisherMock(zip);
        using var client=new HttpClient(mock);
        var lib=Test(client);
        void AssertVhd(string path,string label)
        {
            var bytes=File.ReadAllBytes(path);
            var footer=bytes.AsSpan(raw.Length);
            Assert(bytes.Length==raw.Length+512 && bytes.AsSpan(0,raw.Length).SequenceEqual(raw) &&
                footer.StartsWith("conectix"u8) && BinaryPrimitives.ReadInt64BigEndian(footer[48..])==raw.Length &&
                BinaryPrimitives.ReadInt32BigEndian(footer[60..])==2,label);
        }
        Assert(fyde.TargetName=="FydeOS_for_PC_iris_v23.2-io.vhd" && steam.TargetName=="steamdeck-oobe-repair-20260707.10-3.8.14.vhd" &&
            Catalog.Identify(fyde.TargetName).Id=="fyde-iris" && Catalog.Identify(steam.TargetName).Id=="steamdeck",
            "Versioned VHD names preserve hardware and edition");
        Assert(DiskImage.ZipDiskLength(zip.AsSpan(0,512),zName)==raw.Length && DiskImage.ZipDiskLength(zip,"wrong.zip")==null,
            "Read a ZIP size only for the requested BIN");
        var big=zip[..512];
        big.AsSpan(22,4).Fill(255);
        BinaryPrimitives.WriteUInt16LittleEndian(big.AsSpan(28),12);
        int offset=30+BinaryPrimitives.ReadUInt16LittleEndian(big.AsSpan(26));
        BinaryPrimitives.WriteUInt16LittleEndian(big.AsSpan(offset),1);
        BinaryPrimitives.WriteUInt16LittleEndian(big.AsSpan(offset+2),8);
        BinaryPrimitives.WriteInt64LittleEndian(big.AsSpan(offset+4),7314946560);
        Assert(DiskImage.ZipDiskLength(big,zName)==7314946560,"Recognize the publisher’s large ZIP64 length");
        Assert(!ExploreCatalog.CanAdd(fyde with {Name=fyde.TargetName,Url=zipUri.Replace(zName,fyde.TargetName)}) &&
            !ExploreCatalog.CanAdd(steam with {ExploreId="fyde-iris"}),"Do not accept a remote VHD as a publisher archive");
        await Fails(()=>lib.DownloadToPc(steam with {Accepted=false},sink,ct),"VHD conversion preserves the SteamOS license gate");
        Assert(mock.Downloads==0,"Consent is checked before fetching the compressed disk");
        var steps=new List<string>();
        var cached=await lib.DownloadToPc(fyde,new Sink{Tick=m=>steps.Add(m.Step)},ct);
        AssertVhd(cached,"The VHD contains each original FydeOS sector followed by a fixed footer");
        Assert(steps.Contains("Creating fixed VHD") && steps.Contains("Verifying fixed VHD") &&
            File.ReadAllText(cached+".sha256")==Hash(File.ReadAllBytes(cached)) && lib.Scan().Images.Count==0 &&
            !File.Exists(lib.PcFile(fyde with {AsVhd=false})),"PC-only conversion retains just the VHD and its local checksum");
        var backup=File.ReadAllBytes(cached);
        {
            var storage=Directory.CreateDirectory(Path.Combine(root,"EditVHD")).FullName;
            var edits=new Library(storage,()=>"EditVHD");
            var renamed=Path.Combine(storage,"recovery.vhd");
            File.WriteAllBytes(renamed,backup);
            var diskFile=edits.Scan().Images.Single();
            var choice=new ImageSettings(ExploreCatalog.ImageEdition("fyde-iris"),true,"23.2");
            edits.SaveSettings(diskFile,choice);
            var fixedDisk=edits.Scan().Images.Single();
            Assert(fixedDisk.Settings==choice && fixedDisk.Product.Id=="fyde-iris" && fixedDisk.Version=="" &&
                fixedDisk.Modified==diskFile.Modified && File.ReadAllBytes(renamed).SequenceEqual(backup),
                "Match and pin a fixed VHD without rewriting the disk");
            await Fails(()=>{edits.SaveSettings(fixedDisk,new(ExploreCatalog.IsoEdition("ubuntu")));return Task.CompletedTask;},
                "Refuse ISO editions for a fixed VHD");
            edits.SaveSettings(fixedDisk,ImageSettings.Default);
            File.WriteAllBytes(renamed,new byte[1024]);
            await Fails(()=>{edits.SaveSettings(edits.Scan().Images.Single(),choice);return Task.CompletedTask;},
                "Check the disk layout before assigning a fixed VHD edition");
        }
        using(var damage=File.OpenWrite(cached)){damage.Position=12000; damage.WriteByte((byte)(backup[12000]^1));}
        await Fails(()=>lib.InstallRelease(disk,null,fyde,true,sink,ct),"Reject a damaged cached VHD before a drive write");
        File.WriteAllBytes(cached,backup);
        var paused=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldName=Path.Combine(disk,"FydeOS_for_PC_iris_v22.1-io.vhd");
        File.WriteAllBytes(oldName,backup);
        var old=DiskFile.Read(oldName);
        var installed=await lib.InstallRelease(disk,old,fyde,true,sink,ct);
        AssertVhd(installed.Path,"VHD updates preserve the decoded bytes on the drive");
        Assert(mock.Downloads==1 && installed.Digest==null && installed.TrashPath!=null &&
            File.Exists(installed.TrashPath) && !File.Exists(cached) && !File.Exists(cached+".sha256"),
            "Reuse a prepared VHD, keep the old disk in Trash and separate publisher and local digests");
        await Fails(()=>lib.InstallRelease(disk,null,fyde,true,sink,ct),"Never overwrite an existing converted disk");
        var valve=new PublisherMock(bz);
        using var h=new HttpClient(valve);
        var st=Test(h);
        var original=await st.DownloadToPc(steam with {AsVhd=false},sink,ct);
        var token=new CancellationTokenSource();
        var pending=st.DownloadToPc(steam,new Sink { Tick=m=>{
            if(m.Step=="Creating fixed VHD"){st.Pause.Pause();paused.TrySetResult();}
        }},token.Token);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert(!pending.IsCompleted,"An extraction can be paused");
        token.Cancel();
        await Fails(()=>pending,"Cancellation works while the extraction is paused");
        st.Pause.Resume();
        Assert(!File.Exists(st.PcFile(steam)) && !Directory.EnumerateFiles(cache,"*.part",SearchOption.AllDirectories).Any(),
            "Canceling a conversion removes incomplete files");
        var converted=await st.DownloadToPc(steam,sink,ct);
        AssertVhd(converted,"Decode concatenated bzip2 members into one sector-exact SteamOS VHD");
        Assert(File.Exists(original) && valve.Downloads==1,"Keep an existing PC archive and convert without another download");
        var alternate=Directory.CreateDirectory(Path.Combine(disk,"Local")).FullName;
        var local=await st.ConvertArchive(original,alternate,Hash(bz),sink,ct);
        AssertVhd(local.Path,"Convert an existing local SteamOS archive without a network connection");
        Assert(File.Exists(original) && valve.Downloads==1,"Local conversion keeps the source and never requests an image");
        var temp=Directory.CreateDirectory(Path.Combine(disk,"LocalFyde")).FullName;
        var path=Path.Combine(temp,zName);
        File.WriteAllBytes(path,zip);
        await Fails(()=>lib.ConvertArchive(path,temp,new string('0',64),sink,ct),"Check a manually supplied digest against the source ZIP");
        var added=await lib.ConvertArchive(path,temp,Hash(zip),sink,ct);
        AssertVhd(added.Path,"Convert a ZIP in place without modifying it");
        Assert(File.Exists(path) && lib.Scan().Images.Count(i=>i.DirectoryName==temp)==2,"Both formats can coexist in one folder");
        async Task Bad(byte[] data,Release r,string label)
        {
            using var testClient=new HttpClient(new PublisherMock(data));
            var check=Test(testClient);
            check.Options=new(0,false,false);
            await Fails(()=>check.DownloadToPc(r,sink,ct),label);
        }
        var broken=zip.ToArray();
        broken[broken.AsSpan().IndexOf("PK\x01\x02"u8)+16]^=1;
        await Bad(broken,Fyde(broken),"Require an intact ZIP CRC even when optional read-back is disabled");
        var badGpt=raw.ToArray(); badGpt[528]^=1;
        var wrong=DiskFixture.Zip(badGpt);
        await Bad(wrong,Fyde(wrong),"Reject a damaged GPT header");
        var unaligned=DiskFixture.Zip(raw[..^1]);
        await Bad(unaligned,Fyde(unaligned) with { DiskBytes=null },"Reject a partial trailing sector");
        var brokenBz=bz[..^12];
        await Bad(brokenBz,Deck(brokenBz),"Reject a truncated bzip2 stream");
        Assert(!Directory.EnumerateFiles(cache,"*.part",SearchOption.AllDirectories).Any(),"Failed conversions leave no partial disk");
        var disconnected=Test(h);
        var disconnectedFolder=Directory.CreateDirectory(Path.Combine(disk,"Lost")).FullName;
        await Fails(()=>disconnected.InstallRelease(disconnectedFolder,null,steam,true,new Sink {Tick=m=>{
            if(m.Step.StartsWith("Copying to")) mount="replacement";
        }},ct),"Stop a converted disk transfer if the destination remounts");
        Assert(!File.Exists(Path.Combine(disconnectedFolder,steam.TargetName)) && File.Exists(converted),
            "Keep the cached VHD for a retry and leave the replacement volume alone");
    }
}
