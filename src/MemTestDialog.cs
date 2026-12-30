using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace DiscShelf;

public partial class MainWindow
{
    void MemTestClick(object sender, RoutedEventArgs e) => ChooseMemTest();

    void ChooseMemTest(string? directory = null, bool? vhd = null)
    {
        if (Working || library == null || inventory == null) return;
        ShowDialog("Get MemTest86 Free", 570);
        Say("Choose how this computer will boot MemTest86. DiscShelf only adds an image file. It never formats the drive.");
        ComboBox Picker(string label, string[] options, int index)
        {
            Say(label, "Muted", 12, true);
            var picker = new ComboBox
            {
                ItemsSource = options, SelectedIndex = index, FontSize = 14, Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, -2, 0, 12)
            };
            AutomationProperties.SetName(picker, label);
            Body.Children.Add(picker);
            return picker;
        }
        var format = Picker("Image format", ["Fixed VHD  ·  iODD virtual USB", "UEFI ISO  ·  Other drives and ISO boot menus"],
            (vhd ?? MemTestPackage.PreferVhd(library.Label)) ? 0 : 1);
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 14) };
        Body.Children.Add(info);
        var folders = inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        directory ??= folders.FirstOrDefault(d => view == "d:" + Path.GetFileName(d)) ??
            items.FirstOrDefault(r => !r.File.Trashed && r.Product.Id is "mem" or "mem-vhd")?.File.DirectoryName ?? library.Root;
        var target = Picker("Destination folder", folders, Math.Max(0, Array.IndexOf(folders, directory)));
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 8) }.Tone("Muted");
        Body.Children.Add(notice);
        void Explain()
        {
            bool fixedDisk = format.SelectedIndex == 0;
            info.Tone(fixedDisk ? "ValueInk" : "WarnInk");
            info.Text = fixedDisk
                ? "Converts the official USB image to a fixed-size VHD on this PC. Mount it on the iODD as a removable USB disk and boot in UEFI mode."
                : "PassMark offers this UEFI ISO without support. An ordinary USB stick needs an ISO-capable boot menu. Copying the file alone won’t make it bootable.";
            notice.Text = "Checks the current " + (fixedDisk ? "USB" : "CD/DVD") +
                " ZIP from www.memtest86.com for the actual build. ISO and VHD files can coexist and update independently.";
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
            var release = await Task.Run(() => new Feeds(operation.Token, memClient: lib.Client).MemTest(vhd), operation.Token);
            if (operation.IsCancellationRequested || library != lib) return;
            previewSizes = null;
            var matches = items.Where(r => !r.File.Trashed &&
                r.Product.Id == (vhd ? "mem-vhd" : "mem") &&
                string.Equals(r.File.DirectoryName, folder, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count > 1)
            {
                Alert("Multiple MemTest86 images", "Select the individual image you want to update in the library, or choose a different folder.");
                return;
            }
            var old = matches.SingleOrDefault();
            if (old != null)
            {
                old.Set(release);
                Refresh();
                if (old.CanInstall) { ReviewUpdates([old]); return; }
            }
            ShowDialog("MemTest86 Free  ·  " + (vhd ? "Fixed VHD" : "UEFI ISO"), 580);
            Field("Image", release.Name);
            Field("Destination", folder);
            Say($"{Library.Format(release.DownloadSize!.Value)} ZIP    ·    {Library.Format(release.Size!.Value)} image", "Ink", 14, true);
            Say(release.Note, vhd ? "ValueInk" : "WarnInk", 13);
            if (old != null)
                Say(old.State == Mode.Ahead ? "This folder already contains a newer build." : "This build is already in the selected folder.", "GoodInk", 13, true);
            Say("No separate checksum is published for this package. Verification checks the ZIP and the extracted image.", "Muted", 12);
            var settings = TransferSettings(true, true);
            void StartJob(bool pcOnly)
            {
                settings();
                _ = Install([(old, release)], true, pcOnly, folder);
            }
            ActionButton("Back", () => ChooseMemTest(folder, vhd));
            ActionButton("Download to PC only", () => StartJob(true), old == null ? "" : "Primary");
            if (old == null) ActionButton("Add to drive", () => StartJob(false), "Primary");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (operation.IsCancellationRequested) return;
            ShowDialog("Couldn’t check MemTest86");
            Say(ex.Message, "ErrorInk");
            Say("No images have been changed. Retry or choose another format.");
            CancelButton();
            ActionButton("Choose format", () => ChooseMemTest(folder, vhd), "Primary");
        }
        finally { if (previewSizes == operation) previewSizes = null; }
    }
}
