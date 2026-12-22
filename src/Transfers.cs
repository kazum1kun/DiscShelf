using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;

namespace DiscShelf;

public partial class MainWindow
{
    void StopClick(object sender, RoutedEventArgs e)
    {
        transfer?.Cancel();
        Stop.IsEnabled = false;
        Rate.Text = "Finishing the current step safely…";
    }

    CancellationTokenSource BeginTransfer()
    {
        StopChecks();
        transfer = new CancellationTokenSource();
        ProgressCard.Visibility = Visibility.Visible;
        Stop.IsEnabled = true;
        Controls();
        return transfer;
    }
    void EndTransfer()
    {
        transfer?.Dispose(); transfer = null;
        ProgressCard.Visibility = Visibility.Collapsed;
        Controls(); ShowDrive(); Refresh(); Ready();
    }
    IProgress<Meter> Progress(string title)
    {
        var current = transfer;
        Job.Text = title;
        Rate.Text = "Preparing…";
        Bar.IsIndeterminate = true;
        return new Progress<Meter>(m =>
        {
            if (current != transfer || current?.IsCancellationRequested == true) return;
            Job.Text = m.Step + "    ·    " + title;
            Bar.IsIndeterminate = m.Total == null;
            Bar.Value = m.Total is > 0 ? 100d * m.Bytes / m.Total.Value : 0;
            Rate.Text = Library.Format(m.Bytes) + (m.Total is > 0 ? " of " + Library.Format(m.Total.Value) + $"   ({Bar.Value:0}%)" : "")
                + (m.Rate > 0 ? "    ·    " + Library.Format((long)m.Rate) + "/s" : "");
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
        Field("Published " + release.Algorithm, release.Hash);
        Say(equal ? "The local file matches the published image." : "The local copy differs from the publisher’s image. It may be older, modified or incomplete.");
        ActionButton("Close", () => { });
        if (!equal) ActionButton("Review update", () => ReviewUpdates([row]), "Primary");
    }

    async Task CopyLocal(Row? row, string path, string folder, string expected, bool keep)
    {
        if (Working || library == null) return;
        var lib = library;
        var op = BeginTransfer();
        var progress = Progress(Path.GetFileName(path));
        string? error = null;
        Installed? result = null;
        try
        {
            result = await Task.Run(() => lib.Import(path, folder, row?.File, expected, keep, progress, op.Token));
        }
        catch (OperationCanceledException) { error = "Copy canceled before installation."; }
        catch (Exception ex) { error = ex.Message; }
        finally { EndTransfer(); }
        if (result != null) { view = "all"; ResetFilters(); }
        await RefreshAfterTransfer(lib);
        if (error != null) Alert("Copy not completed", error);
        else if (result!.Warning != null) Alert("Copy completed", result.Warning);
        else Note("Copied and verified    ·    " + Path.GetFileName(path));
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

    async Task Install(List<(Row row, Release release)> queue, bool keep, bool pcOnly = false)
    {
        if (Working || library == null || queue.Count == 0) return;
        var lib = library;
        var op = BeginTransfer();
        var issues = new List<string>();
        var completed = new List<Installed>();
        var downloaded = new List<string>();
        bool driveFault = false;
        bool stopped = false;
        try
        {
            for (int ix = 0; ix < queue.Count; ix++)
            {
                if (op.IsCancellationRequested) { stopped = true; break; }
                var (row, release) = queue[ix];
                var progress = Progress($"{ix + 1} of {queue.Count}    ·    {release.Name}");
                try
                {
                    if (pcOnly)
                    {
                        downloaded.Add(await Task.Run(() => lib.DownloadToPc(release, progress, op.Token)));
                        continue;
                    }
                    var installed = await Task.Run(() => lib.Download(row.File, release, keep, progress, op.Token));
                    completed.Add(installed);
                    if (installed.Warning != null)
                    {
                        issues.Add(row.Title + " — " + installed.Warning);
                        stopped = true; break;
                    }
                }
                catch (OperationCanceledException) when (op.IsCancellationRequested) { stopped = true; break; }
                catch (Exception ex)
                {
                    issues.Add(row.Title + " — " + (ex is OperationCanceledException ? "The server took too long. Try again." : ex.Message));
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
                ShowDrive();
            }
        }
        finally { EndTransfer(); }
        if (!pcOnly) await RefreshAfterTransfer(lib);
        foreach (var result in completed)
        {
            var updated = items.FirstOrDefault(r => string.Equals(r.File.FullName, result.Path, StringComparison.OrdinalIgnoreCase));
            if (updated != null)
            {
                updated.LastDigest = result.Digest;
                if (updated.Remote != null) updated.Set(updated.Remote);
            }
        }
        ShowDialog(driveFault ? "Drive connection lost" : pcOnly ? "PC download report" : stopped ? "Updates stopped" : issues.Count > 0 ? "Update report" : "Update complete");
        if (pcOnly) Say($"Verified {downloaded.Count} of {queue.Count} on this PC. No library files were changed.", "#1A4053", 15, true);
        else Say($"Installed and verified {completed.Count} of {queue.Count} {(queue.Count == 1 ? "image" : "images")}.", "#1A4053", 15, true);
        if (completed.Count > 0)
            Say(string.Join("\n", completed.Select(i => Path.GetFileName(i.Path))), "#087963", 13);
        foreach (var issue in issues) Say(issue, "#A44135", 13);
        if (keep && completed.Count > 0) Say("The previous copies are in Trash. Empty it to free space.");
        if (driveFault) Say("Check the cable and USB port. Reconnect and rescan before retrying. The queue will not restart on its own.");
        else if (stopped) Say("The queue has stopped. Completed items were kept.");
        if (Directory.Exists(lib.DownloadFolder) && (pcOnly || stopped || issues.Count > 0))
        {
            Say("When you retry, DiscShelf checks and reuses matching PC downloads. It removes each cached copy after installation.", "#52677C", 13);
            Link("Open PC downloads  ↗", () => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + lib.DownloadFolder + "\"") { UseShellExecute = true }));
        }
        ActionButton("Done", () => { }, "Primary");
    }
}
