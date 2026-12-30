using DiscShelf;
using System.Buffers.Binary;

partial class Tests
{
    public static async Task MemTestLive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var feeds = new Feeds(timeout.Token);
        var root = Directory.CreateDirectory(Path.Combine("work", "memtest-" + Guid.NewGuid().ToString("N"))).FullName;
        var lib = new Library(Directory.CreateDirectory(Path.Combine(root, "library")).FullName)
            { DownloadFolder = Path.Combine(root, "cache"), SpeedMiB = 0 };
        Console.WriteLine("Test output " + root);
        foreach (bool vhd in new[] { true, false })
        {
            var release = await feeds.MemTest(vhd);
            var ready = await lib.DownloadToPc(release, new Sink(), timeout.Token);
            var result = await lib.InstallRelease(lib.Root, null, release, true, new Sink(), timeout.Token);
            Assert(File.Exists(result.Path) && !File.Exists(ready) && new FileInfo(result.Path).Length == release.Size,
                $"{release.Name} from {release.Url}, {release.DownloadSize} bytes compressed, {release.Size} installed");
        }
    }

    static async Task ExerciseMemTest(string path)
    {
        byte[] runs = new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(runs, 2);
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(16), 50);
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(24), 700);
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(32), 105);
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(40), 750);
        Assert(Library.Contiguous(runs) && !Library.Contiguous(runs.AsSpan(0, 32)), "Recognize adjacent iODD file extents and reject incomplete layouts");
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(40), 752);
        Assert(!Library.Contiguous(runs), "Reject fragmented VHD before publishing to iODD");
        BinaryPrimitives.WriteInt64LittleEndian(runs.AsSpan(40), -1);
        Assert(!Library.Contiguous(runs), "Reject sparse VHD extents");
        var source = new MemTestFixture();
        using var http = new HttpClient(source);
        using var timer = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = timer.Token;
        Feeds NewCheck() => new(ct, client: http);
        var feeds = NewCheck();
        var iso = await feeds.Check(Catalog.Identify("memtest86-11.7.iso"), "memtest86-11.7.iso");
        var disk = await feeds.Check(Catalog.Identify("memtest86-12.0.1000.vhd"), "memtest86-12.0.1000.vhd");
        Assert(MemTestPackage.PreferVhd("iODD") && MemTestPackage.PreferVhd("iODD Mini") &&
            !MemTestPackage.PreferVhd("USB") && !MemTestPackage.PreferVhd(""), "Choose VHD for iODD and ISO for other media");
        Assert(disk.Name=="memtest86-12.0.1010.vhd" && iso.Name=="memtest86-12.0.1008.iso" &&
            iso.Available && disk.Available && iso.Hash=="" && disk.Hash=="" && iso.Size > iso.DownloadSize,
            "Independent MemTest86 versions and expanded sizes without invented publisher checksums");
        Assert(ReferenceEquals(disk, await feeds.MemTest(true)) && source.Packages==2, "One ZIP per format per check");
        var exploreIso = await feeds.Discover(Catalog.Identify(iso.Name));
        var exploreVhd = await feeds.Discover(Catalog.Identify(disk.Name));
        Assert(ExploreCatalog.CanAdd(exploreIso) && ExploreCatalog.CanAdd(exploreVhd) && source.Packages==2 &&
            !ExploreCatalog.CanAdd(exploreIso with { ExploreId="mem-vhd" }) &&
            !ExploreCatalog.CanAdd(exploreVhd with { Package=null }) &&
            !ExploreCatalog.CanAdd(exploreVhd with { Package=iso.Package }) &&
            !ExploreCatalog.CanAdd(exploreVhd with { AsVhd=true }) &&
            !ExploreCatalog.CanAdd(exploreIso with { Url="https://example.com/fake.zip" }),
            "Explore accepts only the inspected MemTest86 package for the chosen format");
        Assert(Catalog.Identify("memtest86-usb.vhd").Id=="mem-vhd" && Catalog.Identify("memtest86-iso.iso").Id=="mem" &&
            Catalog.Identify("memtest86+-7.20.iso").Id=="other", "Recognize unversioned PassMark images without matching Memtest86+");
        string dir = Directory.CreateDirectory(Path.Combine(path, "MemTest")).FullName;
        var lib = new Library(dir, () => "test-volume") { DownloadFolder=Path.Combine(path, "MemCache"), SpeedMiB=0, Client=http };
        var sink = new Sink();
        var data = MemTestFixture.Image(true, source.UsbBuild);
        var file = await lib.DownloadToPc(disk, sink, ct);
        var bytes = File.ReadAllBytes(file);
        Assert(!Directory.EnumerateFileSystemEntries(dir).Any() && Directory.GetFiles(lib.DownloadFolder, "*", SearchOption.AllDirectories).Length==1 &&
            bytes.Length==data.Length+512 && bytes.AsSpan(0,data.Length).SequenceEqual(data), "PC-only conversion preserves all disk sectors and ignores unrelated ZIP entries");
        var footer = bytes[^512..];
        uint sum = BinaryPrimitives.ReadUInt32BigEndian(footer.AsSpan(64));
        footer.AsSpan(64,4).Clear();
        Assert(footer.AsSpan(0,8).SequenceEqual("conectix"u8) && BinaryPrimitives.ReadInt64BigEndian(footer.AsSpan(16))==-1 &&
            BinaryPrimitives.ReadInt64BigEndian(footer.AsSpan(40))==data.Length &&
            BinaryPrimitives.ReadInt64BigEndian(footer.AsSpan(48))==data.Length &&
            BinaryPrimitives.ReadUInt32BigEndian(footer.AsSpan(60))==2 &&
            sum==~(uint)footer.Sum(x => (int)x) && footer[58]>=4 && footer[59]!=0,
            "Fixed VHD footer, geometry, checksum and exact logical capacity");
        await Fails(() => lib.DownloadToPc(disk with {Name="..\\bad.vhd"}, sink, ct), "Reject altered package destination");
        bytes[15] ^= 1;
        File.WriteAllBytes(file, bytes);
        await Fails(() => lib.DownloadToPc(disk, sink, ct), "Detect corrupt cached disk by comparing expanded bytes");
        File.Delete(file);
        var original = Path.Combine(dir, "memtest86-11.7.iso");
        File.WriteAllText(original, "old ISO");
        var old = lib.Scan().Images.Single();
        await Fails(() => lib.Download(old, disk, true, sink, ct), "Never replace ISO with a VHD");
        var installed = await lib.InstallRelease(dir, null, disk, true, sink, ct);
        Assert(File.Exists(original) && File.Exists(installed.Path) && installed.Digest==null, "VHD coexists with ISO");
        await Fails(() => lib.InstallRelease(dir, null, disk, true, sink, ct), "No overwriting a conflicting VHD");
        var updated = await lib.Download(old, iso, true, sink, ct);
        Assert(File.ReadAllBytes(updated.Path).SequenceEqual(MemTestFixture.Image(false,source.IsoBuild)) &&
            File.ReadAllText(updated.TrashPath!)=="old ISO" && File.Exists(installed.Path), "ISO update preserves publisher bytes and previous file");
        var oldDisk = lib.Scan().Images.Single(i=>i.Product.Id=="mem-vhd" && !i.Trashed);
        source.UsbBuild="1011";
        var newer = await NewCheck().MemTest(true);
        using var cancel = new CancellationTokenSource();
        sink.Tick = m => { if (m.Step=="Creating fixed VHD") cancel.Cancel(); };
        await Fails(() => lib.Download(oldDisk, newer, true, sink, cancel.Token), "Cancel automatic conversion");
        Assert(File.Exists(oldDisk.FullName) && !Directory.GetFiles(lib.DownloadFolder, "*.part", SearchOption.AllDirectories).Any(),
            "Canceled conversion leaves the drive and cache clean");
        sink.Tick=null;
        source.Corrupt=true;
        var corrupt=await NewCheck().MemTest(true);
        await Fails(() => lib.Download(oldDisk, corrupt, true, sink, ct), "Reject bad ZIP CRC before replacing the disk");
        source.Corrupt=false;
        var changed=await lib.Download(oldDisk, newer, true, sink, ct);
        Assert(File.Exists(changed.TrashPath) && File.Exists(changed.Path) && File.Exists(updated.Path), "Update VHD in place and keep the other format");
        source.Duplicate=true;
        await Fails(() => NewCheck().MemTest(false), "Reject ambiguous ZIP entries");
        source.Duplicate=false; source.NoBoot=true;
        await Fails(() => NewCheck().MemTest(true), "Reject non-bootable USB images");
        source.NoBoot=false; source.External=true;
        await Fails(() => NewCheck().MemTest(false), "Ignore off-site package links");
    }
}
