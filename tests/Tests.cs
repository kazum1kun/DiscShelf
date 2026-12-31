using DiscShelf;
using System.Security.Cryptography;
using System.Text;
using System.Net;
using System.Net.Http;

partial class Tests
{
    class Sink : IProgress<Meter>
    {
        public Action<Meter>? Tick;
        public void Report(Meter m) => Tick?.Invoke(m);
    }
    sealed class Stub(byte[] data) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request, Content = new ByteArrayContent(data)
            });
        }
    }

    static async Task ExerciseDisconnect(string path)
    {
        string pc = Path.Combine(path, "Downloads");
        string usb = Directory.CreateDirectory(Path.Combine(path, "USB")).FullName;
        string old = Path.Combine(usb, "archlinux-2024.01.01-x86_64.iso");
        File.WriteAllText(old, "original");
        byte[] content = new byte[3 * 1024 * 1024];
        Encoding.ASCII.GetBytes("CD001").CopyTo(content, 32769);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var release = new Release("2026.12.01", "archlinux-2026.12.01-x86_64.iso", "https://example.com/test.iso", hash);
        var stub = new Stub(content);
        using var client = new HttpClient(stub);
        string volume = "Volume22";
        Library NewLibrary() => new(usb, () => volume) { Client = client, DownloadFolder = pc, SpeedMiB = 6 };
        var lib = NewLibrary();
        var img = lib.Scan().Images.Single();
        var progress = new Sink();
        var ct = CancellationToken.None;
        await Fails(() => lib.Download(img, release with { Hash = new string('f',64) }, false, progress, ct), "Reject incorrect publisher hash on PC");
        Assert(!Directory.Exists(Path.Combine(usb, ".DiscShelf")) && File.ReadAllText(old)=="original", "Bad download never stages on USB");
        var ready = await lib.DownloadToPc(release,progress,ct);
        Assert(File.Exists(ready) && !Directory.Exists(Path.Combine(usb, ".DiscShelf")), "PC-only download leaves USB untouched");
        int calls = stub.Calls;
        bool checkedLocal=false;
        progress.Tick = m =>
        {
            if (m.Step=="Verifying PC copy" && m.Bytes==content.Length) checkedLocal=true;
            if (m.Step.StartsWith("Copying") && m.Bytes>0 && m.Bytes<content.Length) volume="Volume24";
        };
        await Fails(()=>lib.Download(img,release,false,progress,ct),"Simulated removal during USB write");
        Assert(checkedLocal && volume=="Volume24" && File.Exists(ready) && File.ReadAllText(old)=="original" &&
               !File.Exists(Path.Combine(usb,release.Name)),"Remount cannot replace original, verified cache kept");
        volume="Volume22";
        await Fails(()=>{lib.Guard(usb);return Task.CompletedTask;},"Invalid session stays blocked even after original mapping returns");
        progress.Tick=null;
        lib=NewLibrary();
        var part=lib.Scan().Images.Single(i=>i.Partial);
        Assert(part.Length>0 && part.Length<content.Length,"Partial file shown in Trash for manual cleanup after reconnect");
        lib.Purge(part);
        var start=System.Diagnostics.Stopwatch.StartNew();
        var installed=await lib.Download(img,release,true,progress,ct);
        Assert(start.Elapsed.TotalSeconds>0.9,"Rate cap covers copy and read-back");
        Assert(installed.Digest==hash && !File.Exists(ready) && stub.Calls==calls,"Rescanned retry verifies cached file without another download");
        var download=await lib.DownloadToPc(release,progress,ct);
        using(var output=File.OpenWrite(download))output.WriteByte(1);
        await Fails(()=>lib.DownloadToPc(release,progress,ct),"Corrupt PC copy cannot be reused");
        Assert(File.ReadAllText(lib.Scan().Images.Single(i=>i.Trashed).FullName)=="original","Retry preserved the original in Trash");
    }
    static int pass;
    static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL " + label);
        Console.WriteLine("PASS " + label);
        pass++;
    }
    static async Task Fails(Func<Task> attempt, string label)
    {
        try { await attempt(); }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException)
        { Assert(true, label + " (" + e.Message + ")"); return; }
        throw new Exception("Expected rejection for " + label);
    }
    public static async Task Run()
    {
        var path = Path.Combine(Environment.CurrentDirectory, "work", "temp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            var library = new Library(path, () => "TestVolume");
            string folder = Directory.CreateDirectory(Path.Combine(path, "Linux")).FullName;
            string original = Path.Combine(folder, "archlinux-2024.01.01-x86_64.iso");
            byte[] data = new byte[2 * 1024 * 1024];
            Encoding.ASCII.GetBytes("CD001").CopyTo(data, 32769);
            File.WriteAllBytes(original, data);
            File.WriteAllText(Path.Combine(folder, "README.txt"), "test");
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(path, "backup")).FullName, "backup.iso"), data);
            var item = library.Scan().Images.Single();
            var progress = new Sink();
            var token = CancellationToken.None;
            Assert(item.Name == Path.GetFileName(original) && item.Product.Id == "arch", "Filter backups and unrelated files");
            string digest = await library.Digest(item, false, progress, token);
            Assert(digest == Convert.ToHexStringLower(SHA256.HashData(data)), "Local checksum");
            await Fails(() => { library.CheckSpace(long.MaxValue / 2); return Task.CompletedTask; }, "Space preflight");
            await Fails(() => { library.Guard(Path.GetDirectoryName(path)!); return Task.CompletedTask; }, "Outside root");
            await Fails(() => { library.Purge(item); return Task.CompletedTask; }, "No direct purge of active files");
            var source = Path.Combine(path, "archlinux-2025.01.01-x86_64.iso");
            File.WriteAllBytes(source, new byte[data.Length]);
            await Fails(() => library.Import(source, folder, item, null, true, progress, token), "Invalid ISO rejected");
            data[^1] = 123;
            File.WriteAllBytes(source, data);
            await Fails(() => library.Import(source, folder, item, digest, true, progress, token), "Bad checksum rejected");
            var cancel = new CancellationTokenSource();
            progress.Tick = m => { if (m.Step == "Verifying on disk") cancel.Cancel(); };
            await Fails(() => library.Import(source, folder, item, null, false, progress, cancel.Token), "Cancel before publish");
            progress.Tick = null;
            Assert(Directory.GetFiles(folder, "*.part", SearchOption.AllDirectories).Length == 0 && digest == await library.Digest(item, false, progress, token), "Clean staging, original intact");
            var expected = Convert.ToHexStringLower(SHA512.HashData(data));
            var result = await library.Import(source, folder, item, expected, true, progress, token);
            var images = library.Scan().Images;
            var backup = images.Single(i => i.Trashed);
            var active = images.Single(i => i.DirectoryName == folder);
            Assert(backup.Name == item.Name && !File.Exists(original) && result.Digest == expected && active.Version == "2025.01.01", "Verified versioned replacement with rollback copy");
            library.Restore(backup);
            item = library.Scan().Images.Single(i => i.FullName == original);
            Assert(digest == await library.Digest(item, false, progress, token), "Restore intact");
            await Fails(() => library.Import(source, folder, item, null, true, progress, token), "Destination collision");
            library.Trash(item);
            library.Purge(library.Scan().Images.Single(i => i.Trashed));
            Assert(!File.Exists(original) && !library.Scan().Images.Any(i => i.Trashed), "Delete, then purge");
            data[^1] = 95;
            File.WriteAllBytes(source, data);
            await library.Import(source, folder, active, null, true, progress, token);
            var archived = library.Scan().Images.Single(i => i.Trashed);
            Assert(expected == await library.Digest(archived, true, progress, token), "Same-name backup kept");
            await Fails(() => { library.Restore(archived); return Task.CompletedTask; }, "Restore collision");
            library.Purge(archived);
            active = library.Scan().Images.Single(i => i.DirectoryName == folder);
            data[^1] = 104; File.WriteAllBytes(source, data);
            var installed = await library.Import(source, folder, active, null, false, progress, token);
            Assert(installed.Warning == null && !library.Scan().Images.Any(i => i.Trashed), "Discard old version after verification");
            File.WriteAllText(active.FullName, "changed");
            await Fails(() => { library.Trash(active); return Task.CompletedTask; }, "Reject stale selection");
            Assert(Catalog.Compare("1.10", "1.9") > 0 && Catalog.Compare("26.04.1", "26.04") > 0 && Catalog.Compare("25H2", "26H2") < 0, "Numeric versions");
            Assert(Catalog.Identify("pop-os_24.04_amd64_generic_9.iso").Id != "popnv" &&
                   Catalog.Identify("ubuntu-26.04-desktop-arm64.iso").Id == "other", "Do not cross hardware variants");
            string name = "archlinux-2026.12.01-x86_64.iso";
            Assert(Feeds.Sum(new string('b', 64) + "  " + name + ".sig\n" + digest + " *" + name + "\n", name) == digest, "Pair exact name and checksum");
            var fixture = new Feeds(token, (_, _) => Task.FromResult(new string('a', 64) + "  kali-linux-2026.2-installer-arm64.iso\n" + digest + "  kali-linux-2026.2-installer-amd64.iso"));
            var kali = await fixture.Check(Catalog.Known.Single(x => x.Id == "kali"), "kali-linux-2024.1-installer-amd64.iso");
            Assert(kali.Hash == digest && kali.Name == "kali-linux-2026.2-installer-amd64.iso", "Release selection");
            await ExerciseDisconnect(path);
            await ExerciseTransfers(path);
            await ExerciseRanges(path);
            await ExerciseMemTest(path);
            await ExerciseWindows(path);
            await ExerciseExplore(path);
            await ExerciseMatches(path);
            await ExerciseVersions(path);
            await ExerciseDefinitions(path);
            Console.WriteLine(pass + " tests passed");
        }
        finally
        {
            var tmp = Path.GetFullPath(path);
            if (Path.GetDirectoryName(tmp) == Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "work")) &&
                System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(tmp), "^temp-[a-f0-9]{32}$"))
                Directory.Delete(tmp, true);
        }
    }
}
