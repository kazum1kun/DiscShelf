using DiscShelf;
using System.Buffers.Binary;
using System.Diagnostics;

// Optional integration check. Stage a publisher disk in a private test
// library under the build directory, without enumerating removable drives.
partial class Tests
{
    internal static async Task FixedVhdLive(string id)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var ct=deadline.Token;
        var feeds=new Feeds(ct);
        var edition=Catalog.Known.Single(p=>p.Id==id);
        var release=await feeds.Discover(edition);
        if(!release.AsVhd || release.Size is not (>1_000_000 and <3_000_000_000) ||
            release.DiskBytes is not (>1_000_000 and <9_000_000_000) ||
            Web.Https(release.Url).Host!=(edition.Feed=="unraid" ? "github.com" : "download.fydeos.io") || release.Hash.Length!=64)
            throw new InvalidDataException("Unexpected test download or disk size.");
        var root=Path.GetFullPath(Path.Combine("work",id+"-"+Guid.NewGuid().ToString("N")));
        var pc=new DriveInfo(Path.GetPathRoot(root)!);
        if(pc.DriveType!=DriveType.Fixed || pc.AvailableFreeSpace<25_000_000_000) throw new IOException("Need a local test drive with space.");
        Directory.CreateDirectory(root);
        var lib=new Library(root,()=>"test"){DownloadFolder=Path.Combine(root,".test-cache"),SpeedMiB=0};
        Console.WriteLine($"Test {release.Name} download {release.Size} VHD {release.TargetSize} in {root}");
        string last="";
        var watch=Stopwatch.StartNew();
        var sink=new Sink{ Tick=m=>{
            if(m.Step!=last || watch.Elapsed.TotalSeconds>25)
            { Console.WriteLine($"{m.Step} {m.Bytes} of {m.Total}"); last=m.Step; watch.Restart(); }
        }};
        try
        {
            var result=await lib.InstallRelease(root,null,release,true,sink,ct);
            var item=lib.Scan().Images.Single();
            if(result.Warning!=null || result.Digest!=null || item.Name!=release.TargetName || item.Length!=release.TargetSize ||
                item.Product!=edition || !(await feeds.Check(edition,item.Name)).AsVhd)
                throw new InvalidDataException("Unexpected installation or version detection.");
            using(var saved=File.OpenRead(item.FullName))
            {
                DiskImage.CheckFixed(saved,release.DiskBytes);
                saved.Position=item.Length-1024;
                var block=new byte[512]; saved.ReadExactly(block);
                if(!block.AsSpan().StartsWith("EFI PART"u8) ||
                    BinaryPrimitives.ReadInt64LittleEndian(block.AsSpan(24))!=release.DiskBytes/512-1)
                    throw new InvalidDataException("Missing backup partition table.");
            }
            Console.WriteLine($"PASS {item.Name} {item.Length} · archive SHA-256, CRC, both GPT headers, fixed footer, read-back and update check");
        }
        finally
        {
            foreach(var f in new[]{Path.Combine(root,release.TargetName),lib.PcFile(release),lib.PcFile(release)+".sha256",
                lib.PcFile(release with { AsVhd=false })})
                if(File.Exists(f) && Path.GetFullPath(f).StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    File.Delete(f);
        }
    }
}
