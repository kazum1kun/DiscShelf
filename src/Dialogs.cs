using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DiscShelf;

public partial class MainWindow
{
    CancellationTokenSource? previewSizes;
    readonly Dictionary<string, long> volumes = new();
    void ShowDialog(string title, double width = 530)
    {
        onBrowserReturn=null;
        previewSizes?.Cancel();
        DialogTitle.Text = title;
        Dialog.Width = width;
        Body.Children.Clear(); Actions.Children.Clear();
        BodyScroll.ScrollToTop();
        Shell.IsEnabled = false;
        Shade.Visibility = Visibility.Visible;
        Keyboard.Focus(Shade);
    }
    void Dismiss()
    {
        onBrowserReturn=null;
        previewSizes?.Cancel();
        Shade.Visibility = Visibility.Collapsed;
        Shell.IsEnabled = true;
        Actions.Children.Clear(); Body.Children.Clear();
    }
    void CloseDialog(object sender, RoutedEventArgs e) => Dismiss();
    void BackdropClick(object sender, MouseButtonEventArgs e) { if (e.OriginalSource == Shade) Dismiss(); }
    void Say(string message, string ink = "ValueInk", int size = 14, bool bold = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Body.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontSize = size,
            Margin = new Thickness(0, 0, 0, 9)
        }.Tone(ink));
    }
    void Field(string label, string value)
    {
        Say(label, "Muted", 12, true);
        var t = new TextBox
        {
            Text = value,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            FontSize = 13,
            Padding = new Thickness(0)
        };
        var field = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 7, 8, 7), Child = t, Margin = new Thickness(0, -3, 0, 12) };
        field.SetResourceReference(Border.BackgroundProperty, "Panel");
        Body.Children.Add(field);
    }
    Button ActionButton(string text, Action? action, string style = "", bool close = true)
    {
        var b = new Button { Content = text, Margin = new Thickness(7, 4, 0, 0), MinHeight = 35 };
        if (style != "") b.Style = (Style)FindResource(style);
        if (action != null) b.Click += (_, _) => { if (close) Dismiss(); action(); };
        Actions.Children.Add(b);
        return b;
    }
    void CancelButton() => ActionButton("Cancel", () => { });
    Button Link(string text, Action action)
    {
        var b = new Button
        {
            Content = text,
            Style = (Style)FindResource("Plain"),
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(0, 6, 8, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 2)
        };
        b.Tone("Teal");
        b.Click += (_, _) => action(); Body.Children.Add(b); return b;
    }
    CheckBox Option(string text, bool initial)
    {
        var c = new CheckBox { Content = text, IsChecked = initial, Margin = new Thickness(0, 6, 0, 5), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
        Body.Children.Add(c); return c;
    }
    void ArchiveNotice(Release r)
    {
        if(!r.AsVhd) { Say("Saves the original compressed archive for a separate imaging tool.","Muted",13); return; }
        string space=r.TargetSize is long size
            ? $"The VHD needs {Library.Format(size)}. Allow {Library.Format(size+(r.Size ?? 0))} on your PC while converting."
            : "The expanded size is checked during extraction. Allow space for both the download and the VHD on your PC.";
        Say("DiscShelf extracts the disk on this PC. Mount the VHD as a virtual USB drive on iODD. "+space,"Muted",13);
    }

    CheckBox ConfirmSource(Release release, ReviewedSource source)
    {
        Say(release.Note,"WarnInk",13);
        Say("A local SHA-256 protects reuse of the PC copy. This download stays out of Update all.","Muted",13);
        if (source.License is { } terms)
        {
            Say("Steam End User License Agreement","ValueInk",13,true);
            var body=new TextBox { IsReadOnly=true, Text=terms, TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Height=112, Padding=new Thickness(8), FontSize=12 };
            body.Tone("ValueInk");
            body.SetResourceReference(Control.BackgroundProperty,"Panel");
            Body.Children.Add(body);
            return Option("I agree to Valve’s terms above and accept the limited verification.",false);
        }
        return Option("I understand the verification limits for this download.",false);
    }

    void Alert(string title, string message)
    {
        ShowDialog(title);
        Say(message);
        ActionButton("Close", () => { }, "Primary");
    }

    Action TransferSettings(bool downloads, bool memTest = false, bool windows = false)
    {
        var panel = new StackPanel();
        var row = new DockPanel();
        int[] options = [6, 12, 24, 48, 0];
        var box = new ComboBox
        {
            ItemsSource = options.Select(i => i == 0 ? "Unlimited" : i + " MiB/s").ToArray(),
            SelectedIndex = Array.IndexOf(options, transferOptions.SpeedMiB),
            FontSize = 13, Padding = new Thickness(8, 4, 8, 4), MinWidth = 120,
            ToolTip = "Applies to drive copies and read-back. Downloads already use your full network speed."
        };
        System.Windows.Automation.AutomationProperties.SetName(box, "Drive speed limit");
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = "Drive speed limit", FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(row);
        var choices = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(choices);
        CheckBox CheckOption(string label, bool enabled, string hint)
        {
            var c = new CheckBox { Content = label, IsChecked = enabled, ToolTip = hint, FontSize = 13,
                Margin = new Thickness(0, 2, 20, 3), VerticalContentAlignment = VerticalAlignment.Center };
            choices.Children.Add(c);
            return c;
        }
        var checkDownload = downloads ? CheckOption(windows ? "Verify non-Windows downloads" : "Verify download", transferOptions.VerifyDownload,
            memTest ? "Check the MemTest86 ZIP CRC and compare the PC file to the extracted image. Other images use publisher checksums."
                    : "Check downloaded and cached PC files against the publisher’s checksum.") : null;
        var checkDrive = CheckOption("Verify drive copy", transferOptions.VerifyCopy,
            "Read the saved image back from the drive and compare it to the source before replacement.");
        var hint = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        panel.Children.Add(hint);
        void Explain()
        {
            bool skipDownload = checkDownload?.IsChecked == false;
            bool skipCopy = checkDrive.IsChecked == false;
            hint.Tone(skipDownload || skipCopy ? "WarnInk" : "Muted");
            hint.Text = (skipDownload, skipCopy) switch
            {
                (true, true) when windows => "Only Windows downloads are verified. Drive read-back is off.",
                (true, false) when windows => "Only Windows downloads are verified. All drive copies are checked.",
                (true, true) => "Both checks are off. Corrupted images may go undetected. Consider keeping the old copy.",
                (true, false) => "Only the drive copy is checked against the PC file. Download checks are skipped.",
                (false, true) => "No drive read-back. Write errors may go undetected.",
                _ => memTest ? "Check the MemTest86 ZIP CRC and PC image, then read back the drive copy." :
                     downloads ? "Check the publisher’s checksum on this PC and read back the drive copy."
                               : "Read the saved file back and compare it with the source."
            };
        }
        if (checkDownload != null) checkDownload.Click += (_, _) => Explain();
        checkDrive.Click += (_, _) => Explain();
        Explain();
        var card = new Border { Child = panel, Padding = new Thickness(12, 9, 12, 10),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 4, 0, 6) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        Body.Children.Add(card);
        return () =>
        {
            transferOptions = new(options[box.SelectedIndex], checkDownload?.IsChecked ?? transferOptions.VerifyDownload,
                checkDrive.IsChecked == true);
            library!.Options = transferOptions;
        };
    }
    void RowClick(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled && !Working && Shade.Visibility != Visibility.Visible && sender is FrameworkElement { DataContext: Row r })
            Details(r);
    }
    void StatusClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (Working) return;
        var r = (Row)((Button)sender).DataContext;
        if (r.State == Mode.Update) ReviewUpdates([r]);
        else if (r.State == Mode.Trashed) Restore(r);
        else if (r.State == Mode.Partial) ConfirmRemove([r]);
        else if (r.State == Mode.Error && checks == null) _ = CheckRows([r]);
        else Details(r);
    }
    void MenuClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!Working) RowOptions((FrameworkElement)sender, false);
    }
    void RowMenu(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!Working) RowOptions((FrameworkElement)sender, true);
    }
    void RowOptions(FrameworkElement anchor, bool mouse)
    {
        var r = (Row)anchor.DataContext;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = mouse ? PlacementMode.MousePoint : PlacementMode.Bottom, MinWidth = 198 };
        void AddOption(string title, Action action) => menu.Items.Add(MenuChoice(title, action));
        AddOption("Image details", () => Details(r));
        if (!r.File.Trashed)
        {
            if (DiskImage.IsSource(r.File.Name)) AddOption("Convert to fixed VHD…",()=>ReviewFile(null,r.File.FullName));
            if (r.CanInstall) AddOption("Update…", () => ReviewUpdates([r]));
            if (r.Product.Check && checks == null) AddOption("Check for updates", () => _ = CheckRows([r]));
            if (r.Product.Site != "") AddOption("Publisher’s site", () => Site(r));
            AddOption("Replace from file…", () => Pick(r));
            AddOption(r.CanVerify ? "Verify checksum" : "Calculate SHA-256", () => _ = Verify(r));
            AddOption("Show in Explorer", () => Explorer(r.File.FullName, true));
        }
        else if (!r.File.Partial) AddOption("Restore…", () => Restore(r));
        menu.Items.Add(new Separator());
        var del = MenuChoice(r.File.Trashed ? "Delete permanently…" : "Delete…", () => ConfirmRemove([r]));
        del.Tone("ErrorInk"); menu.Items.Add(del); menu.IsOpen = true;
    }
    void Details(Row r)
    {
        ShowDialog(r.Title);
        Say(r.Detail + "    ·    " + r.Size + "    ·    " + r.File.Modified.ToLocalTime().ToString("d MMM yyyy"), "Muted", 13);
        Field(r.File.Trashed ? "Stored in Trash" : r.File.Folder, r.File.FullName);
        if (r.File.Trashed)
        {
            if (!r.File.Partial) Field("Original filename", r.File.Name);
            Say("Items in Trash still use space on the drive.");
            ActionButton("Delete permanently", () => ConfirmRemove([r]), "Danger");
            if (!r.File.Partial) ActionButton("Restore", () => Restore(r), "Primary");
            return;
        }
        Say("On drive   " + r.Local + "      /      Latest   " + r.Latest, r.InkKey, 14, true);
        Say(r.Tip);
        if (r.Remote is { } remote)
        {
            if (remote.Note != "" && !r.Tip.Contains(remote.Note)) Say(remote.Note, "WarnInk", 13);
            if (remote.Available)
            {
                Field(remote.AsVhd ? "Fixed VHD" : "Release file", remote.TargetName);
                if(remote.AsVhd) Field("Publisher archive",remote.Name);
                if (remote.Windows != null) Field("Indexed SHA-256", remote.Hash);
                else if (remote.Review?.Md5 is { } md5) Field("Published MD5 · error detection only",md5);
                else if (remote.Package == null && remote.Review == null && (r.LastDigest != null || r.CanVerify)) Field("Published " + remote.Algorithm, remote.Hash);
            }
            if (remote.Windows is { } win)
            {
                Link("Massgrave media catalog  ↗", () => OpenWeb(remote.Name=="" ? win.CatalogPage : win.Listing(remote.Name)));
                if (win.Reference != "") Link("Check file details on files.rg-adguard.net  ↗", () => OpenWeb(win.Reference));
                if (!remote.Available && win.FilePage != "") Link("Open the listed download page  ↗", () => OpenWeb(win.FilePage));
                if (r.State == Mode.Current) Link("Download this Windows ISO to PC…", () => ReviewWindows(r));
            }
        }
        if (r.LastDigest != null) Field("Local " + (r.LastDigest.Length == 128 ? "SHA-512" : "SHA-256"), r.LastDigest);
        if (r.Product.Site != "") Link("Open " + new Uri(r.Product.Site).Host + "  ↗", () => Site(r));
        if (DiskImage.IsSource(r.File.Name)) Link("Convert to fixed VHD…",()=>ReviewFile(null,r.File.FullName));
        if (r.Product.Id is "mem" or "mem-vhd")
            Link(r.Product.Id == "mem" ? "Get a fixed VHD for iODD…" : "Get the UEFI ISO instead…",
                () => ChooseMemTest(r.File.DirectoryName, r.Product.Id == "mem"));
        Link("Show in Explorer  ↗", () => Explorer(r.File.FullName, true));
        Link(r.CanVerify ? "Compare with the reference checksum" : "Calculate local SHA-256", () => { Dismiss(); _ = Verify(r); });
        if (r.Product.Check && checks == null) Link("Recheck this image", () => { Dismiss(); _ = CheckRows([r]); });
        ActionButton("Delete…", () => ConfirmRemove([r]), "Plain").Tone("ErrorInk");
        ActionButton("Replace from file…", () => Pick(r), r.CanInstall ? "" : "Primary");
        if (r.CanInstall) ActionButton("Review update", () => ReviewUpdates([r]), "Primary");
    }

    void ConfirmRemove(List<Row> rows)
    {
        if (Working || rows.Count == 0) return;
        bool purge = rows.All(i => i.File.Trashed);
        string label = rows.Count == 1 ? "this image" : rows.Count + " items";
        ShowDialog(purge ? "Permanently delete " + label + "?" : "Move " + label + " to Trash?");
        string size = Library.Format(rows.Sum(i => i.File.Length));
        if (rows.Count == 1) Field(rows[0].File.Folder, rows[0].File.Name);
        else
        {
            var t = new TextBlock { Text = string.Join("\n", rows.Select(r => r.File.Folder + @"\" + r.File.Name)), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
            Body.Children.Add(new ScrollViewer { MaxHeight = 185, Content = t, Margin = new Thickness(0, 0, 0, 12) });
        }
        Say(purge ? $"This frees {size} on {library!.Display}. These files cannot be restored from DiscShelf." :
            $"You can restore this file from Trash. It will still use {size} on {library!.Display} until you delete it permanently.");
        CancelButton();
        ActionButton(purge ? "Delete permanently" : "Move to Trash", () => _ = Modify(rows, purge ? library!.Purge : library!.Trash, purge ? "Deleted permanently" : "Moved to Trash"), "Danger");
    }
    void Restore(Row row)
    {
        if (Working) return;
        ShowDialog("Restore image?");
        Field("Restore to", Path.Combine(Directory.GetParent(row.File.DirectoryName)!.FullName, row.File.Name));
        Say("An existing file with this name will be left untouched.");
        CancelButton(); ActionButton("Restore", () => _ = Modify([row], library!.Restore, "Restored"), "Primary");
    }
    async Task Modify(List<Row> rows, Action<DiskFile> operation, string result)
    {
        if (Working || library == null) return;
        StopChecks(); scanning = true; Controls();
        var issues = new List<string>();
        var path = library.Root;
        try
        {
            await Task.Run(() =>
            {
                foreach (var r in rows)
                {
                    try { operation(r.File); }
                    catch (Exception e) { issues.Add(r.File.Name + " — " + e.Message); break; }
                }
            });
        }
        finally { scanning = false; Controls(); }
        await Start(path, preserve: true);
        if (issues.Count > 0) Alert("Some changes failed", string.Join("\n\n", issues));
        else Note(result + "    ·    " + (rows.Count == 1 ? rows[0].File.Name : rows.Count + " images"));
    }
    void BatchClick(object sender, RoutedEventArgs e)
    {
        if (view == "trash") ConfirmRemove(visible.ToList());
        else ReviewUpdates(BulkRows());
    }

    void ReviewUpdates(List<Row> proposed)
    {
        if (Working || library == null || proposed.Count == 0) return;
        var rows = proposed.Where(r => r.CanInstall && r.Remote?.Available == true && (proposed.Count == 1 || r.Bulk)).ToList();
        if (rows.Count == 0) return;
        if (rows.Count == 1 && rows[0].Remote!.Windows != null) { ReviewWindows(rows[0]); return; }
        bool many = rows.Count > 1;
        bool windows = rows.Any(r => r.Remote!.Windows != null);
        ShowDialog(many ? "Choose updates" : "Review update", many ? 650 : 565);
        CheckBox? confirm=null;
        var reviewed=rows[0].Remote;
        var selected = new List<(Row row, CheckBox pick)>();
        var windowsSources = new Dictionary<Row,WindowsLinkBox>();
        if (!many)
        {
            var r = rows[0]; var release = r.Remote!;
            Say(r.Title + "   ·   " + r.Detail, "Ink", 15, true);
            Field("Current file", r.File.FullName);
            Field("New file  ·  " + new Uri(release.Url).Host, release.TargetName);
            if (r.Product.Archive) ArchiveNotice(release);
            if (release.Review==null && release.Note != "") Say(release.Note, "WarnInk", 13);
            if (r.Product.Site != "") Link("Publisher’s download page  ↗", () => Site(r));
            if (release.Review is { } source) confirm=ConfirmSource(release,source);
            else if (release.Package == null) Field((release.AsVhd ? "Publisher archive · " : "Published ") + release.Algorithm, release.Hash);
            else
            {
                Say("PassMark provides no separate image checksum. Verification checks the ZIP and PC file.", "Muted", 13);
                Link(release.Package.Vhd ? "Get the ISO instead…" : "Get a fixed VHD instead…",
                    () => ChooseMemTest(r.File.DirectoryName, !release.Package.Vhd));
            }
            selected.Add((r, new CheckBox { IsChecked = true }));
        }
        else
        {
            Say("DiscShelf downloads each image to this PC, then copies it to the drive. A drive error stops the queue.");
            if (windows) Say("Windows ISOs may use third-party mirrors. DiscShelf always checks their size and indexed SHA-256.", "Muted", 13);
            var master = Option("Select all", true);
            var list = new StackPanel();
            foreach (var row in rows)
            {
                var check = new CheckBox
                {
                    IsChecked = true,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(7, 0, 0, 0),
                    Margin = new Thickness(2, 6, 5, 6),
                    ToolTip = row.File.FullName + "\n→ " + row.Remote!.TargetName
                };
                var line = new DockPanel();
                var versions = new TextBlock { Text = row.Local + "  →  " + row.Latest, FontSize = 13 }.Tone("InfoInk");
                DockPanel.SetDock(versions, Dock.Right); line.Children.Add(versions);
                var description = new StackPanel();
                description.Children.Add(new TextBlock { Text = row.Title + "   ·   " + row.Detail, FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis });
                var choice = new DockPanel();
                WindowsLinkBox? picker=null;
                if (row.Remote.Windows != null)
                {
                    var release=row.Remote;
                    bool cached=File.Exists(library.PcFile(release));
                    var suffix=SharesWindowsTarget(row,release) ? "   ·   Other copies will be kept" : "";
                    var caption=new TextBlock { Text=(cached ? "Saved on PC" : new Uri(release.Url).Host)+suffix,
                        FontSize=12, TextWrapping=TextWrapping.Wrap }.Tone("Muted");
                    description.Children.Add(caption);
                    if (!cached)
                    {
                        picker=new WindowsLinkBox(this,release) { Visibility=Visibility.Collapsed, Margin=new Thickness(24,4,4,6) };
                        picker.Children.Insert(0,new TextBlock { Text=release.Name,FontSize=12,TextWrapping=TextWrapping.Wrap,
                            Margin=new Thickness(0,0,0,6) }.Tone("Muted"));
                        windowsSources.Add(row,picker);
                        var change=new Button { Content="Change source",Style=(Style)FindResource("Plain"),FontSize=12,
                            Padding=new Thickness(8,4,5,4),VerticalAlignment=VerticalAlignment.Center }.Tone("Teal");
                        DockPanel.SetDock(change,Dock.Right);
                        choice.Children.Add(change);
                        change.Click+=(_,_)=>{
                            bool expand=picker.Visibility==Visibility.Collapsed;
                            change.Content=expand ? "Hide options" : "Change source";
                            picker.Visibility=Visible(expand);
                            if(expand) { picker.UpdateLayout(); picker.BringIntoView(); }
                        };
                        picker.Changed+=()=>caption.Text=(!picker.Ready ? "Link needed" :
                            new Uri(picker.Url ?? release.Url).IdnHost)+suffix;
                        check.Unchecked+=(_,_)=>picker.IsEnabled=false;
                        check.Checked+=(_,_)=>picker.IsEnabled=true;
                    }
                }
                line.Children.Add(description);
                check.Content = line; choice.Children.Add(check); list.Children.Add(choice);
                if (picker!=null) list.Children.Add(picker);
                selected.Add((row, check));
            }
            var listFrame = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 2, 4),
                Margin = new Thickness(0, 5, 0, 9),
                Child = new ScrollViewer { MaxHeight = windows ? 270 : 210, Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            };
            listFrame.SetResourceReference(Border.BorderBrushProperty, "Line");
            Body.Children.Add(listFrame);
            master.Click += (_, _) => { foreach (var (_, check) in selected) check.IsChecked = master.IsChecked; };
        }
        long free;
        try { free = library.Drive.AvailableFreeSpace; }
        catch (IOException ex) { Alert("Drive unavailable", ex.Message); return; }
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 4, 0, 7) }.Tone("Ink");
        Body.Children.Add(summary);
        var applySettings = TransferSettings(confirm==null && rows.Any(r => r.Remote!.Windows == null),
            rows.Any(r => r.Remote?.Package != null), windows);
        var keep = Option("Keep previous " + (many ? "images" : "image") + " in Trash", !many);
        bool Protected(Row row) => row.Product.Feed=="unraid" && row.Remote!.AsVhd;
        if (!many && Protected(rows[0])) keep.IsEnabled=false;
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), FontSize = 13 }.Tone("WarnInk");
        Body.Children.Add(warning);
        CancelButton();
        void Run(bool pc)
        {
            if (confirm!=null && (confirm.IsChecked!=true || rows[0].Remote!=reviewed)) return;
            applySettings();
            var chosen=selected.Where(x => x.pick.IsChecked == true).Select(x=>x.row).ToList();
            var links=chosen.Where(row=>windowsSources.GetValueOrDefault(row)?.Url!=null)
                .ToDictionary(row=>row,row=>windowsSources[row].Url!);
            _ = Install(chosen.Select(row => ((Row?)row,
                row.Remote! with { Accepted=confirm?.IsChecked==true })).ToList(), keep.IsChecked == true, pc, windowsLinks:links);
        }
        var pcOnly = ActionButton("Download to PC only", () => Run(true));
        pcOnly.ToolTip = "Save images in " + library.DownloadFolder + ". Only the download check applies. No changes to the drive.";
        var ok = ActionButton("Update", () => Run(false), "Primary");
        bool loading = true;
        void Update()
        {
            var choices = selected.Where(s => s.pick.IsChecked == true).ToList();
            int count = choices.Count;
            ok.IsEnabled = pcOnly.IsEnabled = count > 0 && (confirm==null || confirm.IsChecked==true) &&
                choices.All(x=>windowsSources.GetValueOrDefault(x.row)?.Ready!=false);
            ok.Content = many ? $"Update {count}" : "Update drive";
            long total = 0, extra = 0, required = 0;
            int known = 0;
            bool expandedUnknown=false;
            foreach (var (r, _) in choices)
            {
                if (!volumes.TryGetValue(r.Remote!.Url, out var bytes)) continue;
                known++; total += r.Remote.DownloadSize ?? bytes;
                if (r.Remote.AsVhd && r.Remote.TargetSize==null) { expandedUnknown=true; continue; }
                bytes=r.Remote.TargetSize ?? bytes;
                required = Math.Max(required, extra + bytes + 32L * 1024 * 1024);
                extra += bytes - (keep.IsChecked == true || Protected(r) ? 0 : r.File.Length);
            }
            string sizeText = known == count ? Library.Format(total) + " download" : loading ? $"Checking sizes ({known} of {count})…" :
                known == 0 ? "Download size unavailable" : "At least " + Library.Format(total) + " to download";
            int cached = choices.Count(x => File.Exists(library.PcFile(x.row.Remote!)));
            if (cached > 0) sizeText = $"{cached} of {count} already on PC";
            summary.Text = sizeText + (expandedUnknown ? "    ·    VHD size pending" :
                known==count && (count>1 || choices.Any(x=>x.row.Remote!.Package!=null || x.row.Remote.AsVhd))
                ? "    ·    "+Library.Format(required)+" needed at once" : "")+"    ·    "+Library.Format(free)+" free on "+library.Drive.Name[..2];
            if (known == count && required > free)
            {
                warning.Text = "This selection needs " + Library.Format(required) + " free during installation. Select fewer images or free up space.";
                ok.IsEnabled = false;
                return;
            }
            int protectedDisks=choices.Count(x=>Protected(x.row));
            warning.Text = protectedDisks>0
                ? "Unmount the Unraid installer first. Its old VHD is always saved in Trash. The new installer starts with fresh settings." +
                    (protectedDisks==count ? "" : keep.IsChecked==true ? " Other originals go to Trash too." :
                     " DiscShelf permanently removes the other selected originals after installation.")
                : keep.IsChecked == true ? "Updating keeps previous copies in Trash. Download to PC only leaves the drive untouched." :
                    "After installation, DiscShelf permanently removes the selected originals. Download to PC only leaves the drive untouched.";
        }
        foreach (var (_, box) in selected) { box.Checked += (_, _) => Update(); box.Unchecked += (_, _) => Update(); }
        foreach(var picker in windowsSources.Values) picker.Changed+=Update;
        keep.Click += (_, _) => Update();
        if (confirm!=null) { confirm.Checked+=(_,_)=>Update(); confirm.Unchecked+=(_,_)=>Update(); }
        foreach (var r in rows) if (r.Remote?.Size is long bytes) volumes[r.Remote.Url] = bytes;
        Update();
        async Task ReadSizes()
        {
            using var stop = new CancellationTokenSource();
            previewSizes = stop;
            using var gate = new SemaphoreSlim(5);
            try
            {
                await Task.WhenAll(rows.Select(async r =>
                {
                    string link = r.Remote!.Url;
                    if (volumes.ContainsKey(link)) return;
                    await gate.WaitAsync(stop.Token);
                    try
                    {
                        var length = await Web.Size(link, stop.Token);
                        if (length.HasValue && !stop.IsCancellationRequested)
                        {
                            volumes[link] = length.Value;
                            Update();
                        }
                    }
                    finally { gate.Release(); }
                }));
                if (!stop.IsCancellationRequested) { loading = false; Update(); }
            }
            catch (OperationCanceledException) { }
            finally { if (previewSizes == stop) previewSizes = null; }
        }
        _ = ReadSizes();
    }

    void AddClick(object sender, RoutedEventArgs e) => Pick(null);
    void Pick(Row? row)
    {
        if (Working || library == null) return;
        string pattern = row == null ? "*.iso;*.vhd;*.vhdx;*.img;FydeOS_for_PC_*.bin.zip;steamdeck-*repair-*.img.bz2;unraid-installer-*.img.zip" : "*" + Path.GetExtension(row.File.Name);
        var dialog = new OpenFileDialog { Title = row == null ? "Add disk image" : "Choose a replacement image", Filter = "Disk images|" + pattern, Multiselect = false };
        if (dialog.ShowDialog(this) == true) ReviewFile(row, dialog.FileName);
    }
    void OnDrag(object sender, DragEventArgs e)
    {
        e.Effects = !Working && library != null && Shade.Visibility != Visibility.Visible && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } file && Library.IsImage(file[0]) ?
            DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    void OnDrop(object sender, DragEventArgs e)
    {
        if (Working || library == null || Shade.Visibility == Visibility.Visible) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } file && Library.IsImage(file[0]))
            ReviewFile(null, file[0]);
    }

    void ReviewFile(Row? row, string path)
    {
        if (Working || library == null || inventory == null) return;
        var info = new FileInfo(path);
        if (!info.Exists) { Alert("Cannot read image", "Choose a local file."); return; }
        bool convertible=row==null && DiskImage.IsSource(info.Name);
        ShowDialog(convertible ? "Add a disk archive" : row == null ? "Add image" : "Replace from file", 565);
        if (row != null) Field("Current file", row.File.FullName);
        Field("New file  ·  " + Library.Format(info.Length), path);
        CheckBox? convert=convertible ? Option("Extract and create a fixed VHD for iODD",true) : null;
        if (convertible) Say("The original archive stays in place. The VHD is prepared on this PC before copying.","Muted",13);
        string folder = row?.File.DirectoryName ?? library.Root;
        if (row == null)
        {
            Say("Destination folder", "Muted", 12, true);
            var folders = inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToList();
            var combo = new ComboBox { ItemsSource = folders, SelectedIndex = 0, FontSize = 14, Padding = new Thickness(7), Margin = new Thickness(0, -2, 0, 13) };
            var initial = convertible ? folders.FindIndex(dir=>dir.Equals(info.DirectoryName,StringComparison.OrdinalIgnoreCase)) :
                folders.FindIndex(dir => view == "d:" + Path.GetFileName(dir));
            if (initial >= 0) combo.SelectedIndex = initial;
            Body.Children.Add(combo);
            folder = (string)combo.SelectedItem;
            combo.SelectionChanged += (_, _) => folder = (string)combo.SelectedItem;
        }
        else if (row.Product.Id != "other" && (!row.Product.Matcher.IsMatch(info.Name) ||
            row.Product.Icon == "windows" && !WindowsMedia.Compatible(row.Product, row.File.Name, info.Name)))
            Say("The new filename does not match this edition. Confirm the hardware, language and format before proceeding.", "WarnInk", 13, true);
        Say(convertible ? "Original archive SHA-256 or SHA-512 (optional)" : "Expected SHA-256 or SHA-512 (optional)", "Muted", 12, true);
        var digest = new TextBox { FontSize = 13, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(7), MinHeight = 34, MaxHeight = 75, Margin = new Thickness(0, -2, 0, 10) };
        if (row?.Remote is { Available: true } remote && remote.Name.Equals(info.Name, StringComparison.OrdinalIgnoreCase)) digest.Text = remote.Hash;
        Body.Children.Add(digest);
        Say("A checksum entered here is always checked. The original source file stays in place.", "Muted", 13);
        var applySettings = TransferSettings(false);
        CheckBox? keep = row != null ? Option("Keep the previous file in Trash (uncheck to permanently delete)", true) : null;
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 }.Tone("ErrorInk");
        Body.Children.Add(warning);
        CancelButton();
        ActionButton(row == null ? "Copy to library" : "Replace image", () =>
        {
            var expected = digest.Text.Trim();
            try
            {
                if (expected != "" && !Regex.IsMatch(expected, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z"))
                    throw new IOException("Enter 64 or 128 hex digits, or leave the checksum field empty.");
                bool create=convert?.IsChecked==true;
                library.Destination(folder, create ? DiskImage.VhdName(info.Name) : info.Name, row?.File);
                if(!create) library.CheckSpace(info.Length);
                bool save = keep?.IsChecked == true;
                applySettings();
                Dismiss();
                _ = CopyLocal(row, path, folder, expected, save, create);
            }
            catch (Exception e) { warning.Text = e.Message; }
        }, "Primary", false);
    }
}
