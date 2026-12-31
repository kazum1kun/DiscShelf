using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;

namespace DiscShelf;

public partial class MainWindow
{
    Meter? latestMeter;
    int progressId;
    static string Estimate(Meter? meter)
    {
        if (meter is not { Total: long total, Bytes: > 0, Rate: > 0 } || meter.Bytes >= total ||
            !double.IsFinite(meter.Rate)) return "";
        double seconds = Math.Ceiling((total - meter.Bytes) / meter.Rate);
        if (seconds >= TimeSpan.MaxValue.TotalSeconds) return "";
        var remaining = TimeSpan.FromSeconds(seconds);
        return remaining switch
        {
            { Days: > 0 } => $"ETA {remaining.Days}d {remaining.Hours:00}h",
            { Hours: > 0 } => $"ETA {remaining.Hours}h {remaining.Minutes:00}m",
            { Minutes: > 0 } => $"ETA {remaining.Minutes}m {remaining.Seconds:00}s",
            _ => $"ETA {remaining.Seconds}s"
        };
    }

    void SetEta(string text)
    {
        Eta.Text = text;
        Eta.Visibility = Visible(text.Length > 0);
        System.Windows.Automation.AutomationProperties.SetName(Eta,
            text.Length == 0 ? "" : "Estimated time left in this step " + text[4..]);
    }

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
        SetEta(paused ? "" : Estimate(m));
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
        SetEta("");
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
        SetEta("");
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
            Say(row.File.Name, "Ink", 14, true);
            Field("SHA-256", digest!);
            ActionButton("Close", () => { }, "Primary");
            return;
        }
        bool equal = digest == release!.Hash;
        ShowDialog(equal ? "Checksum matches" : "Checksums differ");
        Say(row.File.Name, "Ink", 14, true);
        if (!equal) Say("The file may be older, modified or incomplete.", "WarnInk", 13);
        var details = More("Compare checksums");
        Field("Local " + release.Algorithm, digest!, details);
        Field((release.Windows == null ? "Published " : "Indexed ") + release.Algorithm, release.Hash, details);
        ActionButton("Close", () => { }, equal ? "Primary" : "");
        if (!equal) ActionButton(row.Pinned ? "Add alongside…" : "Review update", () => ReviewUpdates([row]), "Primary");
    }

    async Task CopyLocal(Row? row, string path, string folder, string expected, bool keep, bool convert, ImageSettings settings, string previewName)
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
                : lib.ImportLocal(path, folder, row?.File, expected, keep, progress, op.Token, settings, previewName));
        }
        catch (OperationCanceledException) { error = "Copy canceled before installation."; }
        catch (Exception ex) { error = ex.Message; }
        finally { EndTransfer(); }
        if (result != null) { view = "all"; ResetFilters(); }
        await RefreshAfterTransfer(lib);
        if (error != null) Alert("Copy not completed", error);
        else if (result!.Warning != null) Alert("Copy completed", result.Warning);
        else Note((lib.Options.VerifyCopy ? "Copied and verified" : "Copied without drive verification") +
            "    ·    " + Path.GetFileName(result.Path), !lib.Options.VerifyCopy);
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
        IReadOnlyDictionary<Row,string>? windowsLinks = null, string? windowsFile = null, bool alongside = false)
    {
        if (Working || library == null || queue.Count == 0) return;
        var lib = library;
        var options = lib.Options;
        // Drive installs resume pending checks through the rescan. PC-only
        // downloads leave the library in place, so resume them explicitly.
        var interrupted = pcOnly && checks != null ? items.Where(i => i.State == Mode.Pending).ToArray() : [];
        var op = BeginTransfer();
        var issues = new List<(string title, string message)>();
        var completed = new List<(Release release, string path)>();
        bool driveFault = false, stopped = false, savedToTrash = false;
        bool singleWindows = queue.Count == 1 && queue[0].release.Windows != null;
        try
        {
            for (int ix = 0; ix < queue.Count; ix++)
            {
                if (op.IsCancellationRequested) { stopped = true; break; }
                var (row, release) = queue[ix];
                var title = row?.Title ?? Catalog.Identify(release.Name).Title;
                var progress = Progress($"{ix + 1} of {queue.Count}    ·    {(pcOnly ? release.CacheName : release.TargetName)}");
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
                        var saved = await Task.Run(() => lib.DownloadToPc(download, progress, op.Token));
                        completed.Add((release, saved));
                        row?.MarkDownloaded(release with { Accepted=false });
                        Note($"Saved on PC    ·    {completed.Count} of {queue.Count}");
                        continue;
                    }
                    string folder = (alongside ? newFolder : row?.File.DirectoryName ?? newFolder)
                        ?? throw new InvalidOperationException("Choose a destination folder.");
                    var installed = singleWindows && windowsFile != null && row != null
                        ? await Task.Run(() => lib.InstallWindowsFile(row.File, release, windowsFile, keep, progress, op.Token, alongside ? folder : null))
                        : await Task.Run(() => lib.InstallRelease(folder, row?.File, download, keep, progress, op.Token, alongside));
                    completed.Add((release, installed.Path));
                    savedToTrash |= installed.TrashPath != null;
                    if (installed.Warning != null)
                    {
                        issues.Add((title, installed.Warning));
                        stopped = true; break;
                    }
                    await ShowInstalled(lib, alongside ? null : row, release with { Accepted=false }, installed);
                    Note($"Installed    ·    {completed.Count} of {queue.Count}    ·    {title}");
                }
                catch (OperationCanceledException) when (op.IsCancellationRequested) { stopped = true; break; }
                catch (Exception ex)
                {
                    issues.Add((title, ex is OperationCanceledException ? "The server took too long. Try again." : ex.Message));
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
        bool newImage = alongside && !pcOnly || queue.Count == 1 && queue[0].row == null && queue[0].release.ExploreId != null;
        ShowReport(queue.Count, completed, issues, options, lib.DownloadFolder, stopped, driveFault, pcOnly,
            savedToTrash, newImage ? newFolder : null);
    }

    void ShowReport(int total, List<(Release release, string path)> completed, List<(string title, string message)> issues,
        TransferOptions options, string downloadFolder, bool stopped = false, bool driveFault = false,
        bool pcOnly = false, bool savedToTrash = false, string? addedTo = null)
    {
        int count = completed.Count;
        bool clean = count == total && issues.Count == 0;
        bool canceled = stopped && issues.Count == 0 && !driveFault;
        string Heading()
        {
            if (driveFault) return "Drive connection lost";
            if (canceled) return "Transfer canceled";
            if (pcOnly) return "PC download report";
            if (addedTo != null) return clean ? "Image added" : "Download report";
            if (stopped) return total == 1 ? "Update stopped" : "Updates stopped";
            return clean ? "Update complete" : "Update report";
        }
        ShowDialog(Heading());
        string progress = count == total ? $"{count} images" : $"{count} of {total} images";
        if (total == 1 && count == 1)
        {
            var product = Catalog.Identify(completed[0].release.Name);
            progress = product.Id == "other" ? "1 image" : product.Title;
        }
        if (driveFault) Say($"{count} of {total} confirmed. Check the drive before retrying.", "Ink", 15, true);
        else if (total == 1 && count == 0) Say(pcOnly ? "No image saved." : "No image installed.", "Ink", 15, true);
        else if (pcOnly) Say($"Saved {progress} on this PC.", "Ink", 15, true);
        else if (addedTo != null && clean) Say("Added to " + addedTo, "Ink", 15, true);
        else Say($"Installed {progress}.", "Ink", 15, true);

        if (driveFault) Say("Reconnect the drive and choose Rescan drive.", "ErrorInk");
        else if (issues.Count > 0)
        {
            var (title, message) = issues[0];
            Say(title + " — " + BriefProblem(message), "ErrorInk");
            if (issues.Count > 1) Say($"{issues.Count - 1} more in transfer details.", "Muted", 13);
        }
        else if (canceled && count == 0)
        {
            if (Directory.Exists(downloadFolder)) Link("Open PC downloads  ↗", () => OpenDownloads(downloadFolder));
            ActionButton("Done", () => { }, "Primary");
            return;
        }

        var checks = new List<string>();
        var warnings = new List<string>();
        if (count > 0)
        {
            var releases = completed.Select(item => item.release).ToList();
            int windows = releases.Count(r => r.Windows != null);
            bool package = releases.Any(r => r.Package != null);
            bool checksum = releases.Any(r => r.Windows == null && r.Package == null && r.Review == null);
            if (windows > 0) checks.Add(windows == 1 ? "Windows ISO matched the indexed SHA-256" :
                $"{windows} Windows ISOs matched their indexed SHA-256 checksums");
            bool skipBoth = !pcOnly && !options.VerifyCopy && !options.VerifyDownload && windows == 0 && (checksum || package);
            if (skipBoth) warnings.Add("Download and drive verification skipped");
            else if (!options.VerifyDownload && (checksum || package))
                warnings.Add(windows > 0 ? "Verification skipped for other downloads" : "Download verification skipped");
            else
            {
                if (checksum) checks.Add("Publisher checksum verified");
                if (package) checks.Add("MemTest86 ZIP CRC and PC image verified");
            }
            if (releases.FirstOrDefault(r => r.Review != null)?.Review is { } limited)
            {
                warnings.Add(limited.Md5 != null ? "Limited verification (MD5)" : "No publisher checksum");
                checks.Add(limited.Md5 != null ? "MD5 matched for transfer errors only. Local SHA-256 calculated."
                    : "Size and format checked. Local SHA-256 calculated without a publisher checksum.");
            }
            if (releases.Any(r => r.AsVhd)) checks.Add("Archive integrity and fixed VHD layout checked");
            if (!pcOnly && !skipBoth)
            {
                if (options.VerifyCopy) checks.Add("Drive copy verified");
                else warnings.Add("Drive verification skipped");
            }
        }
        Say(string.Join("   ·   ", warnings), "WarnInk", 13);

        var details = More("Transfer details");
        foreach (var (title, message) in issues) Field(title, message, details);
        if (count > 0)
        {
            Field(pcOnly ? "Saved on PC" : "Installed", string.Join("\n", completed.Select(i => Path.GetFileName(i.path))), details);
            Say(string.Join("\n", checks), "GoodInk", 13, inPanel: details);
        }
        if (savedToTrash) Say("Previous copies are in Trash.", "Muted", 13, inPanel: details);
        if (pcOnly) Say("The drive was left unchanged.", "Muted", 13, inPanel: details);
        if (stopped && count > 0 && count < total) Say("Completed transfers were kept.", "Muted", 13, inPanel: details);
        if (Directory.Exists(downloadFolder) && (pcOnly || stopped || issues.Count > 0))
        {
            Say("DiscShelf reuses PC downloads and removes them after installation.", "Muted", 13, inPanel: details);
            Link("Open PC downloads  ↗", () => OpenDownloads(downloadFolder), pcOnly ? null : details);
        }
        ActionButton("Done", () => { }, "Primary");
    }

    void OpenDownloads(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true }); }
        catch (Exception e) { Alert("Couldn’t open folder", e.Message); }
    }
}
