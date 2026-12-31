using System.Windows;
using System.Windows.Controls;

namespace DiscShelf;

public partial class MainWindow
{
    void MemTestNotice(Release release)
    {
        bool vhd = release.Package!.Vhd;
        Say(vhd ? "Mount as a virtual USB disk on iODD and boot in UEFI mode."
            : "PassMark’s unsupported UEFI ISO needs an ISO-capable boot menu.", vhd ? "ValueInk" : "WarnInk", 13);
        Say("Verification covers the ZIP and image. PassMark publishes no separate checksum.", "Muted", 13);
    }

    void ChooseMemTest(string? directory = null, bool? vhd = null)
    {
        if (Working) return;
        ShowDialog("Get MemTest86 Free", 570);
        if (library == null || inventory == null)
        {
            Say("Choose a library folder to download or install MemTest86.");
            Link("Visit PassMark  ↗", () => OpenWeb(MemTestPackage.UsbPage));
            CancelButton();
            ActionButton("Choose folder…", () => BrowseClick(this, new RoutedEventArgs()), "Primary");
            return;
        }
        Say("Adds one image file without formatting the drive.");
        var format = ExplorePicker("Image format", ["Fixed VHD  ·  iODD virtual USB", "UEFI ISO  ·  Other drives and ISO boot menus"],
            (vhd ?? MemTestPackage.PreferVhd(library.Label)) ? 0 : 1);
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 14) };
        Body.Children.Add(info);
        var folders = inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var installed = items.Where(r => !r.File.Trashed && r.Product.Id is "mem" or "mem-vhd").ToList();
        directory ??= folders.FirstOrDefault(d => view == "d:" + Path.GetFileName(d)) ??
            installed.FirstOrDefault(r => r.Product.Id == (format.SelectedIndex == 0 ? "mem-vhd" : "mem"))?.File.DirectoryName ??
            installed.FirstOrDefault()?.File.DirectoryName ??
            folders.FirstOrDefault(d => Path.GetFileName(d).Equals("Utilities", StringComparison.OrdinalIgnoreCase)) ?? library.Root;
        var target = ExplorePicker("Destination folder", folders, Array.IndexOf(folders, directory));
        void Explain()
        {
            bool fixedDisk = format.SelectedIndex == 0;
            info.Tone(fixedDisk ? "ValueInk" : "WarnInk");
            info.Text = fixedDisk
                ? "Mount the VHD as a removable USB disk on iODD and boot in UEFI mode."
                : "PassMark’s unsupported ISO needs a UEFI boot menu that can load ISOs. Copying it alone won’t make an ordinary USB stick bootable.";
            target.ToolTip = target.SelectedItem;
        }
        format.SelectionChanged += (_, _) => Explain();
        target.SelectionChanged += (_, _) => Explain();
        Explain();
        CancelButton();
        ActionButton("Check release", () => _ = CheckMemTest((string)target.SelectedItem, format.SelectedIndex == 0), "Primary");
    }

    async Task CheckMemTest(string folder, bool vhd)
    {
        if (Working || library == null) return;
        var lib = library;
        ShowDialog("Checking MemTest86 Free");
        Say("Reading the build from PassMark’s " + (vhd ? "USB" : "ISO") + " package…");
        using var operation = new CancellationTokenSource();
        previewSizes = operation;
        CancelButton();
        try
        {
            var product = Catalog.Known.Single(p => p.Id == (vhd ? "mem-vhd" : "mem"));
            var release = await Task.Run(() => new Feeds(operation.Token, client: lib.Client).Discover(product), operation.Token);
            if (operation.IsCancellationRequested || library != lib) return;
            previewSizes = null;
            explored[product.Id] = release;
            var matches = items.Where(r => !r.File.Trashed && r.Product == product &&
                string.Equals(r.File.DirectoryName, folder, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var item in matches) item.Set(release);
            // Never pick an arbitrary older installer to replace when the
            // folder holds several builds. Offer a separate copy instead.
            var old = matches.FirstOrDefault(i => i.File.Name.Equals(release.Name, StringComparison.OrdinalIgnoreCase))
                ?? matches.FirstOrDefault(i => i.State == Mode.Current) ?? matches.FirstOrDefault();
            if (old != null)
            {
                Refresh();
                if (old.CanAddVersion) { ReviewUpdates([old], old.Pinned || matches.Count > 1); return; }
            }
            ShowDialog("MemTest86 Free  ·  " + (vhd ? "Fixed VHD" : "UEFI ISO"), 580);
            Say($"{Catalog.Pretty(product,release.Version)}   ·   {Library.Format(release.DownloadSize!.Value)} ZIP   ·   {Library.Format(release.Size!.Value)} image", "Ink", 14, true);
            Say("Destination   " + folder, "ValueInk", 13);
            MemTestNotice(release);
            var details = More("Download details");
            Field("Image", release.Name, details);
            Link("PassMark download page  ↗", () => OpenWeb(product.Site), details);
            bool cached = File.Exists(lib.PcFile(release));
            if (cached)
            {
                Say("Saved on this PC. Ready to reuse.", "GoodInk", 13);
                Link("Open PC downloads  ↗", () => OpenDownloads(lib.DownloadFolder));
            }
            if (old != null)
                Say(old.State == Mode.Ahead ? "This folder already contains a newer build." : "This build is already in the selected folder.", "GoodInk", 13, true);
            var settings = old != null && cached ? null : TransferSettings(true, true);
            void StartJob(bool pcOnly)
            {
                settings?.Invoke();
                _ = Install([(old, release)], true, pcOnly, folder);
            }
            ActionButton("Back", () => ChooseMemTest(folder, vhd));
            if (!cached) ActionButton("Download to PC only", () => StartJob(true));
            if (old == null) ActionButton("Add to drive", () => StartJob(false), "Primary");
            else ActionButton("Show in library", () => ShowInLibrary(old), "Primary");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (operation.IsCancellationRequested) return;
            ShowDialog("Couldn’t check MemTest86");
            Problem(ex.Message);
            CancelButton();
            ActionButton("Choose format", () => ChooseMemTest(folder, vhd), "Primary");
        }
        finally { if (previewSizes == operation) previewSizes = null; }
    }
}
