using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;

namespace DiscShelf;

public partial class MainWindow
{
    Meter? latestMeter;
    int progressId;
    void PauseClick(object sender, RoutedEventArgs e)
    {
        if (transfer == null || transfer.IsCancellationRequested || library == null) return;
        var gate = library.Pause;
        if (gate.Paused) gate.Resume(); else gate.Pause();
        RenderProgress();
    }

    void RenderProgress()
    {
        bool paused = library?.Pause.Paused == true;
        PauseLabel.Text = paused ? "Resume" : "Pause";
        PauseIcon.Text = paused ? "\uE768" : "\uE769";
        PauseTransfer.ToolTip = paused ? "Continue this transfer and the queue" : "Pause after the current I/O operation";
        var m = latestMeter;
        Bar.IsIndeterminate = !paused && m?.Total == null;
        Bar.Value = m?.Total is > 0 ? 100d * m.Bytes / m.Total.Value : 0;
        string position = m == null ? "Preparing…" : Library.Format(m.Bytes) +
            (m.Total is > 0 ? " of " + Library.Format(m.Total.Value) + $"   ({Bar.Value:0}%)" : "");
        Rate.Text = paused ? "Paused    ·    " + position + "    ·    Keep the drive connected" :
            position + (m?.Rate > 0 ? "    ·    " + Library.Format((long)m.Rate) + "/s" : "");
    }

    void StopClick(object sender, RoutedEventArgs e)
    {
        transfer?.Cancel();
        Stop.IsEnabled = PauseTransfer.IsEnabled = false;
        Rate.Text = "Finishing the current step safely…";
    }

    CancellationTokenSource BeginTransfer()
    {
        StopChecks();
        transfer = new CancellationTokenSource();
        ProgressCard.Visibility = Visibility.Visible;
        Stop.IsEnabled = PauseTransfer.IsEnabled = true;
        Controls();
        return transfer;
    }
    void EndTransfer()
    {
        library?.Pause.Resume();
        transfer?.Dispose(); transfer = null;
        ProgressCard.Visibility = Visibility.Collapsed;
        Controls(); ShowDrive(); Refresh(); Ready();
    }
    IProgress<Meter> Progress(string title)
    {
        var current = transfer;
        var id = ++progressId;
        latestMeter = null;
        Job.Text = title;
        RenderProgress();
        return new Progress<Meter>(m =>
        {
            if (id != progressId || current != transfer || current?.IsCancellationRequested == true) return;
            latestMeter = m;
            Job.Text = m.Step + "    ·    " + title;
            RenderProgress();
        });
    }

    async Task Verify(Row row)
    {
        if (Working || library == null) return;
        var lib = library;
        bool compare = row.CanVerify;
        var release = compare ? row.Remote : null;
        var interrupted = checks != null ? items.Where(i => i.State == Mode.Pending).ToArray() : [];
        var op = BeginTransfer();
        var progress = Progress(row.File.Name);
        string? digest = null, issue = null;
        try
        {
            digest = await Task.Run(() => lib.Digest(row.File, release?.Hash.Length == 128, progress, op.Token));
            if (compare && row.Remote == release) { row.LastDigest = digest; row.Set(release); }
        }
        catch (OperationCanceledException) { issue = "Comparison stopped. No files changed."; }
        catch (Exception e) { issue = e.Message; }
        finally { EndTransfer(); }
        if (interrupted.Length > 0) _ = CheckRows(interrupted);
        if (issue != null) { Alert("Couldn’t finish comparison", issue); return; }
        if (!compare)
        {
            ShowDialog("Local checksum");
            Field("File", row.File.Name); Field("SHA-256", digest!);
            Say("Compare this value with the one provided by the publisher for this exact file.");
            ActionButton("Close", () => { }, "Primary");
            return;
        }
        bool equal = digest == release!.Hash;
        ShowDialog(equal ? "Checksum matches" : "Checksums differ");
        Field("Local " + release.Algorithm, digest!);
        Field((release.Windows == null ? "Published " : "Indexed ") + release.Algorithm, release.Hash);
        Say(equal ? "The local file matches the reference image." : "The local copy differs from the reference. It may be older, modified or incomplete.");
        ActionButton("Close", () => { });
        if (!equal) ActionButton("Review update", () => ReviewUpdates([row]), "Primary");
    }

    async Task CopyLocal(Row? row, string path, string folder, string expected, bool keep, bool convert=false)
    {
        if (Working || library == null) return;
        var lib = library;
        var op = BeginTransfer();
        var progress = Progress(Path.GetFileName(path));
        string? error = null;
        Installed? result = null;
        try
        {
            result = await Task.Run(() => convert ? lib.ConvertArchive(path,folder,expected,progress,op.Token)
                : lib.Import(path, folder, row?.File, expected, keep, progress, op.Token));
        }
        catch (OperationCanceledException) { error = "Copy canceled before installation."; }
        catch (Exception ex) { error = ex.Message; }
        finally { EndTransfer(); }
        if (result != null) { view = "all"; ResetFilters(); }
        await RefreshAfterTransfer(lib);
        if (error != null) Alert("Copy not completed", error);
        else if (result!.Warning != null) Alert("Copy completed", result.Warning);
        else Note((lib.Options.VerifyCopy ? "Copied and verified" : "Copied without drive verification") +
            "    ·    " + Path.GetFileName(path), !lib.Options.VerifyCopy);
    }

    async Task RefreshAfterTransfer(Library lib)
    {
        try { lib.Guard(lib.Root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            offlineNote = "The drive was disconnected or remounted. Check the connection, then click Rescan drive.";
            library = null; inventory = null; items.Clear(); view = "all";
            BuildNav(); ShowDrive(); Refresh(); Controls(); Note("Drive disconnected. Rescan to reconnect.", true);
            return;
        }
        await Start(lib.Root, preserve: true);
    }

    // Update the affected entry only. A rescan between items would also discard
    // the selected releases and could accidentally accept a remounted volume.
    async Task ShowInstalled(Library lib, Row? old, Release release, Installed result)
    {
        var file = await Task.Run(() =>
        {
            var folder = Path.GetDirectoryName(result.Path)!;
            lib.Guard(folder);
            string relative = Path.GetRelativePath(lib.Root, folder);
            return DiskFile.Read(result.Path, old?.File.Folder ?? (relative == "." ? "Drive root" : relative.Split(Path.DirectorySeparatorChar)[0]));
        });
        var row = new Row(file) { LastDigest = result.Digest };
        row.Set(release);
        if (old == null)
        {
            items.Add(row);
            inventory!.Images.Add(file);
            if (view != "explore") { view = "all"; ResetFilters(); }
            BuildNav();
        }
        else
        {
            items[items.IndexOf(old)] = row;
            inventory!.Images[inventory.Images.IndexOf(old.File)] = file;
        }
        if (old != null && result.TrashPath != null)
        {
            var saved = old.File with { FullName = result.TrashPath, Trashed = true };
            items.Add(new Row(saved));
            inventory.Images.Add(saved);
        }
        Refresh();
        ShowDrive();
    }

    async Task Install(List<(Row? row, Release release)> queue, bool keep, bool pcOnly = false, string? newFolder = null,
        IReadOnlyDictionary<Row,string>? windowsLinks = null, string? windowsFile = null)
    {
        if (Working || library == null || queue.Count == 0) return;
        var lib = library;
        var options = lib.Options;
        // Drive installs resume pending checks through the rescan. PC-only
        // downloads leave the library in place, so resume them explicitly.
        var interrupted = pcOnly && checks != null ? items.Where(i => i.State == Mode.Pending).ToArray() : [];
        var op = BeginTransfer();
        var issues = new List<string>();
        var completed = new List<Installed>();
        var downloaded = new List<string>();
        bool driveFault = false;
        bool stopped = false;
        bool usedPackage = false, usedChecksum = false, usedVhd=false;
        ReviewedSource? limited=null;
        int windowsCount = 0;
        void RecordSuccess(Release release)
        {
            usedVhd |= release.AsVhd;
            if (release.Windows != null) windowsCount++;
            else if (release.Package != null) usedPackage = true;
            else if (release.Review!=null) limited=release.Review;
            else usedChecksum = true;
        }
        bool singleWindows = queue.Count == 1 && queue[0].release.Windows != null;
        try
        {
            for (int ix = 0; ix < queue.Count; ix++)
            {
                if (op.IsCancellationRequested) { stopped = true; break; }
                var (row, release) = queue[ix];
                var title = row?.Title ?? Catalog.Identify(release.Name).Title;
                var progress = Progress($"{ix + 1} of {queue.Count}    ·    {release.TargetName}");
                try
                {
                    // Keep known lengths for basic completeness checks even if hashes are skipped.
                    var download = release.Size == null && volumes.TryGetValue(release.Url, out var length)
                        ? release with { Size = length } : release;
                    // Signed browser links can expire. Never retain them on the row or in settings.
                    if (row!=null && release.Windows is { } source && windowsLinks?.TryGetValue(row,out var windowsLink)==true)
                        download = release with { Url = WindowsMedia.DirectLink(windowsLink,source,release.Name) };
                    if (pcOnly)
                    {
                        downloaded.Add(await Task.Run(() => lib.DownloadToPc(download, progress, op.Token)));
                        RecordSuccess(release);
                        row?.MarkDownloaded(release with { Accepted=false });
                        Note($"Saved on PC    ·    {downloaded.Count} of {queue.Count}");
                        continue;
                    }
                    string folder = row?.File.DirectoryName ?? newFolder ?? throw new InvalidOperationException("Choose a destination folder.");
                    var installed = singleWindows && windowsFile != null && row != null
                        ? await Task.Run(() => lib.InstallWindowsFile(row.File, release, windowsFile, keep, progress, op.Token))
                        : await Task.Run(() => lib.InstallRelease(folder, row?.File, download, keep, progress, op.Token));
                    completed.Add(installed);
                    RecordSuccess(release);
                    if (installed.Warning != null)
                    {
                        issues.Add(title + " — " + installed.Warning);
                        stopped = true; break;
                    }
                    await ShowInstalled(lib, row, release with { Accepted=false }, installed);
                    Note($"Installed    ·    {completed.Count} of {queue.Count}    ·    {title}");
                }
                catch (OperationCanceledException) when (op.IsCancellationRequested) { stopped = true; break; }
                catch (Exception ex)
                {
                    issues.Add(title + " — " + (ex is OperationCanceledException ? "The server took too long. Try again." : ex.Message));
                    if (!pcOnly)
                    {
                        try { lib.Guard(lib.Root); }
                        catch { driveFault = true; }
                    }
                    // Failure to complete any local I/O ends this batch, even after a quick remount.
                    if (driveFault || ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        stopped = true;
                        break;
                    }
                }
            }
        }
        finally { EndTransfer(); }
        if (!pcOnly) await RefreshAfterTransfer(lib);
        else if (interrupted.Length > 0) _ = CheckRows(interrupted);
        bool newImage = queue.Count == 1 && queue[0].row == null && queue[0].release.ExploreId != null;
        ShowDialog(driveFault ? "Drive connection lost" : pcOnly ? "PC download report" :
            newImage ? (completed.Count == 1 && issues.Count == 0 ? "Image added" : "Download report") :
            stopped ? "Updates stopped" : issues.Count > 0 ? "Update report" : "Update complete");
        if (pcOnly) Say($"Saved {downloaded.Count} of {queue.Count} on this PC. No library files were changed.", "Ink", 15, true);
        else if (newImage && completed.Count == 1) Say("Added to " + newFolder, "Ink", 15, true);
        else Say($"Installed {completed.Count} of {queue.Count} {(queue.Count == 1 ? "image" : "images")}.", "Ink", 15, true);
        if (downloaded.Count + completed.Count > 0)
        {
            var checks = new List<string>();
            if (windowsCount > 0) checks.Add(windowsCount == 1 ? "Windows ISO matched the indexed SHA-256" :
                $"{windowsCount} Windows ISOs matched their indexed SHA-256 checksums");
            bool skipped = !options.VerifyDownload && (usedChecksum || usedPackage);
            if (skipped) checks.Add(windowsCount > 0 ? "Verification skipped for other downloads" : "Download verification skipped");
            else
            {
                if (usedChecksum) checks.Add(usedVhd ? "Publisher download checksum verified" : "Publisher checksum verified");
                if (usedPackage) checks.Add("MemTest86 ZIP CRC and PC image verified");
            }
            if (limited!=null) checks.Add(limited.Md5!=null
                ? "MD5 matched for transfer errors only. Local SHA-256 calculated."
                : "Size and format checked. Local SHA-256 calculated without a publisher checksum.");
            if (usedVhd) checks.Add("Archive integrity and fixed VHD layout checked");
            if (!pcOnly) checks.Add(options.VerifyCopy ? "Drive copy verified" : "Drive verification skipped");
            Say(string.Join("    ·    ", checks), limited==null && !skipped && (pcOnly || options.VerifyCopy) ? "GoodInk" : "WarnInk", 13);
        }
        if (completed.Count > 0)
            Say(string.Join("\n", completed.Select(i => Path.GetFileName(i.Path))), "GoodInk", 13);
        foreach (var issue in issues) Say(issue, "ErrorInk", 13);
        if (completed.Any(c => c.TrashPath != null)) Say("The previous copies are in Trash. Empty it to free space.");
        if ((windowsCount > 0 || usedPackage || usedVhd) && pcOnly) Say(string.Join("\n", downloaded.Select(Path.GetFileName)), "GoodInk", 13);
        if (driveFault) Say("Check the cable and USB port. Reconnect and rescan before retrying. The queue will not restart on its own.");
        else if (stopped) Say("The queue has stopped. Completed items were kept.");
        if (Directory.Exists(lib.DownloadFolder) && (pcOnly || stopped || issues.Count > 0))
        {
            Say("DiscShelf can reuse these downloads and removes each PC copy after installation. " +
                (limited!=null ? "The local SHA-256 is checked before reuse." : windowsCount > 0 ? "Cached Windows ISOs are always checked." : "Turn on Verify download to check cached files."), "Muted", 13);
            Link("Open PC downloads  ↗", () => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + lib.DownloadFolder + "\"") { UseShellExecute = true }));
        }
        ActionButton("Done", () => { }, "Primary");
    }
}
