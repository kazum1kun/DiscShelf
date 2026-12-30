using DiscShelf;
using System.Security.Cryptography;
using System.Text;

partial class Tests
{
    static async Task ExerciseTransfers(string root)
    {
        var data = new byte[4 * 1024 * 1024];
        Encoding.ASCII.GetBytes("CD001").CopyTo(data, 32769);
        var sha = Convert.ToHexStringLower(SHA256.HashData(data));
        var release = new Release("2026.12.01", "archlinux-2026.12.01-x86_64.iso",
            "https://example.com/arch.iso", sha, Size: data.Length);
        var bad = release with { Hash = new string('c', 64) };
        const string original = "archlinux-2024.11.01-x86_64.iso";
        string volume = "mount-a";
        var stub = new Stub(data);
        using var client = new HttpClient(stub);
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = watchdog.Token;
        Library NewDrive()
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
            File.WriteAllText(Path.Combine(folder, original), "original");
            return new Library(folder, () => volume) { Client = client, DownloadFolder = folder + "-cache" };
        }
        var progress = new Sink();
        var lib = NewDrive();
        Assert(lib.Options == new TransferOptions(0, true, true), "Drive defaults to unlimited with both checks on");
        foreach (bool download in new[] { false, true })
        foreach (bool copy in new[] { false, true })
        {
            lib = NewDrive();
            lib.Options = new(0, download, copy);
            var stages = new HashSet<string>();
            progress.Tick = m => stages.Add(m.Step);
            var start = System.Diagnostics.Stopwatch.StartNew();
            var installed = await lib.Download(lib.Scan().Images.Single(), download ? release : bad, true, progress, ct);
            Assert(stages.Contains("Verifying PC copy") == download && stages.Contains("Verifying on disk") == copy &&
                stages.Contains("Downloading to PC") && File.ReadAllBytes(installed.Path).SequenceEqual(data) &&
                File.ReadAllText(installed.TrashPath!) == "original" && installed.Digest == (download && copy ? sha : null),
                $"Independent checks (download {download}, copy {copy}) and honest result");
            if (!download && !copy) Assert(start.Elapsed < TimeSpan.FromSeconds(2.5), "Unlimited bypasses minimum-rate clamp");
        }
        lib = NewDrive();
        var img = lib.Scan().Images.Single();
        lib.Options = new(0, true, false);
        await Fails(() => lib.Download(img, bad, false, progress, ct), "Drive check off still rejects a wrong publisher checksum");
        lib.Options = new(0, false, false);
        var ready = await lib.DownloadToPc(bad, progress, ct);
        int calls = stub.Calls;
        await lib.DownloadToPc(bad, progress, ct);
        Assert(calls == stub.Calls, "Cached PC file can be reused with checking disabled");
        await Fails(() => lib.DownloadToPc(bad with { Size = data.Length + 1 }, progress, ct), "Size check still applies to unchecked cache");
        lib.Options = new(0, true, false);
        await Fails(() => lib.DownloadToPc(bad, progress, ct), "Re-enabling checks verifies a previously unchecked cache");
        lib.Options = new(0, false, false);
        await Fails(() => lib.Import(ready, lib.Root, img, bad.Hash, true, progress, ct), "Explicit manual checksum always applies");
        var invalid = Path.Combine(root, "broken.iso");
        File.WriteAllBytes(invalid, new byte[100000]);
        await Fails(() => lib.Import(invalid, lib.Root, img, null, false, progress, ct), "Even with both checks off malformed images are rejected");
        var local = await lib.Import(ready, lib.Root, img, null, true, progress, ct);
        Assert(local.Digest == null && File.Exists(ready) && File.Exists(local.Path), "Local copy can skip read-back without deleting its source");

        lib = NewDrive();
        img = lib.Scan().Images.Single();
        lib.Options = new(6, true, true);
        var checkpoints = new[] { "Downloading to PC", "Verifying PC copy", "Copying", "Verifying on disk" };
        var paused = checkpoints.Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        int index = 0;
        progress.Tick = m =>
        {
            if (index < checkpoints.Length && m.Step.StartsWith(checkpoints[index]) &&
                (index != 2 || m.Bytes > 0 && m.Bytes < data.Length))
            {
                lib.Pause.Pause();
                paused[index++].SetResult();
            }
        };
        var job = lib.Download(img, release, true, progress, ct);
        for (int i = 0; i < checkpoints.Length; i++)
        {
            await paused[i].Task.WaitAsync(ct);
            await Task.Delay(90, ct);
            Assert(lib.Pause.Paused && !job.IsCompleted && index == i + 1 &&
                File.ReadAllText(img.FullName) == "original", "Pause holds before publication during " + checkpoints[i]);
            lib.Pause.Resume();
        }
        Assert((await job).Digest == sha, "Resume across all stages preserves content");
        lib = NewDrive();
        img = lib.Scan().Images.Single();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        progress.Tick = m => { if (m.Step.StartsWith("Copying")) lib.Pause.Pause(); };
        var cancel = lib.Import(ready, lib.Root, img, null, false, progress, stop.Token);
        Assert(lib.Pause.Paused, "Local transfer paused");
        stop.Cancel();
        await Fails(() => cancel.WaitAsync(TimeSpan.FromSeconds(3)), "Cancel wakes a paused job");
        Assert(!lib.Scan().Images.Any(i => i.Partial) && File.ReadAllText(img.FullName) == "original", "Cancel while paused cleans up safely");
        lib.Pause.Resume();
        progress.Tick = m => { if (m.Step == "Comparing checksum") lib.Pause.Pause(); };
        var compare = lib.Digest(img, false, progress, ct);
        Assert(lib.Pause.Paused && !compare.IsCompleted, "Standalone checksum supports pause");
        volume = "mount-b";
        lib.Pause.Resume();
        await Fails(() => compare, "Remount during pause still stops the job");
    }
}
