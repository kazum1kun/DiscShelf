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
    StackPanel More(string label) => More(label, out _);
    StackPanel More(string label, out Expander section)
    {
        var content = new StackPanel();
        section = new Expander { Header = label, Style = (Style)FindResource("DialogDetails"), Content = content };
        System.Windows.Automation.AutomationProperties.SetName(section, label);
        Body.Children.Add(section);
        return content;
    }
    void Say(string message, string ink = "ValueInk", int size = 14, bool bold = false, Panel? inPanel = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        (inPanel ?? Body).Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontSize = size,
            Margin = new Thickness(0, 0, 0, 9)
        }.Tone(ink));
    }
    void Field(string label, string value, Panel? inPanel = null)
    {
        Say(label, "Muted", 12, true, inPanel);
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
        System.Windows.Automation.AutomationProperties.SetName(t, label);
        (inPanel ?? Body).Children.Add(field);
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
    Button Link(string text, Action action, Panel? inPanel = null)
    {
        var b = new Button
        {
            Content = text,
            Style = (Style)FindResource("Plain"),
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(0, 6, 16, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 2)
        };
        b.Tone("Teal");
        b.Click += (_, _) => action(); (inPanel ?? Body).Children.Add(b); return b;
    }
    CheckBox Option(string text, bool initial, Panel? panel = null)
    {
        var c = new CheckBox { Content = text, IsChecked = initial, Margin = new Thickness(0, 6, 0, 5), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
        (panel ?? Body).Children.Add(c); return c;
    }
    CheckBox KeepBackup(Panel advanced)
    {
        var keep = Option("Keep previous image in Trash", true, advanced);
        var warning = new TextBlock { Text = "Replacing the image permanently deletes the original.",
            FontSize = 13, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed }.Tone("WarnInk");
        Body.Children.Add(warning);
        keep.Unchecked += (_, _) => warning.Visibility = Visibility.Visible;
        keep.Checked += (_, _) => warning.Visibility = Visibility.Collapsed;
        return keep;
    }
    void ArchiveNotice(Release r)
    {
        if(!r.AsVhd) { Say("Use an imaging tool to write this archive.","Muted",13); return; }
        string space=r.TargetSize is long size
            ? $"{Library.Format(size)} VHD · {Library.Format(size+(r.Size ?? 0))} needed on your PC"
            : "Allow PC space for the archive and VHD.";
        Say(space + "\nMount the VHD as a virtual USB drive on iODD.","Muted",13);
    }

    CheckBox ConfirmSource(Release release, ReviewedSource source)
    {
        Say(release.Note,"WarnInk",13);
        if (source.License is { } terms)
        {
            Say("Steam End User License Agreement","ValueInk",13,true);
            var body=new TextBox { IsReadOnly=true, Text=terms, TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Height=112, Padding=new Thickness(8), FontSize=12 };
            body.Tone("ValueInk");
            body.SetResourceReference(Control.BackgroundProperty,"Panel");
            Body.Children.Add(body);
            return Option("I agree to Valve’s terms and accept limited verification.",false);
        }
        return Option("I understand the verification limits for this download.",false);
    }

    static string BriefProblem(string message)
    {
        if (message.Contains("response ended prematurely", StringComparison.OrdinalIgnoreCase) ||
            message.EndsWith("(ResponseEnded)", StringComparison.Ordinal))
            return "The download was interrupted. Try again.";
        if (message.StartsWith("New file installed. The original could not be moved to Trash."))
            return "Installed, but the original could not be moved to Trash.";
        if (message.StartsWith("New image installed. Check Trash for the previous copy."))
            return "Installed. Check Trash for the previous copy.";
        if (message.StartsWith("Installed. The PC copy could not be removed."))
            return "Installed, but the PC copy could not be removed.";
        if (message.Length <= 130 && !message.Contains('\n')) return message;
        var end = message.IndexOf(". ", StringComparison.Ordinal);
        return end is > 0 and < 125 ? message[..(end+1)] : "See details for the full error.";
    }
    void Problem(string message)
    {
        var brief = BriefProblem(message);
        Say(brief, "ErrorInk");
        if (brief != message) Field("Message", message, More("Error details"));
    }
    void Alert(string title, string message)
    {
        ShowDialog(title);
        Problem(message);
        ActionButton("Close", () => { }, "Primary");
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
        if (r.Pinned) Details(r);
        else if (r.State == Mode.Update) ReviewUpdates([r]);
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
            AddOption("Edit image…", () => EditImage(r));
            AddOption(r.Pinned ? "Unpin version" : "Pin version", () => TogglePin(r));
            if (DiskImage.IsSource(r.File.Name)) AddOption("Convert to fixed VHD…",()=>ReviewFile(null,r.File.FullName));
            if (r.CanInstall) AddOption("Update…", () => ReviewUpdates([r]));
            if (r.CanAddVersion) AddOption("Add alongside…", () => ReviewUpdates([r], true));
            if (r.Product.Check && checks == null) AddOption("Check for updates", () => _ = CheckRows([r]));
            if (r.Product.Site != "") AddOption("Publisher’s site", () => Site(r));
            if (!r.Pinned) AddOption("Replace from file…", () => Pick(r));
            AddOption(r.CanVerify ? "Verify checksum" : "Calculate SHA-256", () => _ = Verify(r));
            AddOption("Show in Explorer", () => Explorer(r.File.FullName, true));
        }
        else if (!r.File.Partial) AddOption("Restore…", () => Restore(r));
        menu.Items.Add(new Separator());
        var del = MenuChoice(r.File.Trashed ? "Delete permanently…" : "Delete…", () => ConfirmRemove([r]));
        del.Tone("ErrorInk"); menu.Items.Add(del); menu.IsOpen = true;
    }
    void DriveFilename(Release release)
    {
        if (release.TargetName != release.CacheName) Say("Save as   " + release.TargetName, "Muted", 13);
    }

    void ReleaseFields(Release release, Panel details)
    {
        if (release.Url != "") Field("Download source", Web.Https(release.Url).Host, details);
        Field(release.AsVhd ? "Fixed VHD" : DiskImage.IsSource(release.Name) ? "Disk archive" : "Release file", release.TargetName, details);
        if (release.AsVhd) Field("Publisher archive", release.Name, details);
        else if (release.CacheName != release.TargetName) Field("Publisher filename", release.CacheName, details);
        if (release.DistroScope is { } scope)
            Link("View on DistroScope  ↗",()=>OpenWeb("https://www.distroscope.com/en/distro/"+scope+"/"),details);
        if (release.IndexedHash) Field("Indexed SHA-256", release.Hash, details);
        else if (release.Review?.Md5 is { } md5) Field("Published MD5 · error detection only", md5, details);
        else if (release.Hash != "")
            Field((release.AsVhd ? "Checksum of original archive · " : "Published ") + release.Algorithm, release.Hash, details);
        if (release.Review != null)
            Say("Excluded from Update all.", "Muted", 13, inPanel: details);
    }

    void Details(Row r)
    {
        ShowDialog(r.Title);
        Say(r.Detail + "    ·    " + r.Size + "    ·    " + r.File.Modified.ToLocalTime().ToString("d MMM yyyy"), "Muted", 13);
        if (r.File.Trashed)
        {
            Say(r.File.Partial ? "Incomplete transfers can only be deleted." : "This image still uses space on the drive.");
            Field("Stored in Trash", r.File.FullName, More("File location"));
            ActionButton("Delete permanently", () => ConfirmRemove([r]), "Danger");
            if (!r.File.Partial) ActionButton("Restore", () => Restore(r), "Primary");
            return;
        }
        Say(r.File.Name, "Ink", 14, true);
        if (r.Remote != null || r.File.VersionLabel != "")
            Say(r.State==Mode.Current ? r.Local+"   ·   Up to date" :
                r.Remote==null || r.Local==r.Latest ? r.Local : r.Local+"  →  "+r.Latest, r.InkKey, 14, true);
        string note = r.State switch
        {
            _ when r.Pinned => r.Tip,
            Mode.Manual => "",
            Mode.Update when r.Remote is { Windows: not null, Url: "" } => r.Tip,
            Mode.Update => r.Remote is { SingleOnly: true } single ? single.Note : "",
            Mode.Current => "",
            _ => r.Tip
        };
        if (r.State == Mode.Error) Problem(note);
        else Say(note, r.Review || r.Remote?.SingleOnly == true ? "WarnInk" : "ValueInk", 13);
        var details = More("File and source details");
        Field("Location", r.File.FullName, details);
        if (r.Product.Id != "other")
        {
            var siblings = items.Where(i => i != r && !i.File.Trashed && i.Product.Id == r.Product.Id &&
                (i.Product.Icon != "windows" || i.Detail == r.Detail)).ToArray();
            if (siblings.Length > 0) Say("Other copies on this drive", "Muted", 12, true, details);
            foreach (var other in siblings)
                Link((other.Pinned ? "Pinned   ·   " : "") + other.Local + "   ·   " + other.File.Name,
                    () => Details(other), details).ToolTip = other.File.FullName;
        }
        if (r.Remote is { } remote)
        {
            if (remote.Available) ReleaseFields(remote, details);
            if (remote.Note != "" && !note.Contains(remote.Note))
                Say(remote.Note, "Muted", 13, inPanel: details);
            if (remote.Windows is { } win)
            {
                Link("Massgrave media catalog  ↗", () => OpenWeb(remote.Name=="" ? win.CatalogPage : win.Listing(remote.Name)), details);
                if (win.Reference != "") Link("View checksum record  ↗", () => OpenWeb(win.Reference), details);
                if (!remote.Available && win.FilePage != "") Link("Open download page  ↗", () => OpenWeb(win.FilePage));
                if (r.State == Mode.Current) Link("Download this Windows ISO to PC…", () => ReviewWindows(r));
            }
        }
        if (r.LastDigest != null) Field("Local " + (r.LastDigest.Length == 128 ? "SHA-512" : "SHA-256"), r.LastDigest, details);
        if (r.Product.Site != "") Link("Open " + new Uri(r.Product.Site).Host + "  ↗", () => Site(r), r.Remote?.Available == true ? details : null);
        if (DiskImage.IsSource(r.File.Name)) Link("Convert to fixed VHD…",()=>ReviewFile(null,r.File.FullName));
        if (r.Product.Id is "mem" or "mem-vhd")
            Link(r.Product.Id == "mem" ? "Get a fixed VHD for iODD…" : "Get the UEFI ISO instead…",
                () => ChooseMemTest(r.File.DirectoryName, r.Product.Id == "mem"));
        var delete = MenuChoice("Delete…",()=>ConfirmRemove([r]));
        delete.Tone("ErrorInk");
        MoreActions(MenuChoice("Edit image…",()=>EditImage(r)),
            MenuChoice("Show in Explorer",()=>Explorer(r.File.FullName,true)),
            MenuChoice(r.CanVerify ? "Verify checksum" : "Calculate SHA-256",()=>{ Dismiss(); _=Verify(r); }),
            r.Product.Check && checks==null ? MenuChoice("Recheck",()=>{ Dismiss(); _=CheckRows([r]); }) : null,
            r.Pinned ? MenuChoice("Unpin version",()=>{ Dismiss(); TogglePin(r); }) :
                MenuChoice("Replace from file…",()=>Pick(r)),delete);
        if (r.CanInstall) ActionButton("Review update", () => ReviewUpdates([r]), "Primary");
        else if (r.CanAddVersion) ActionButton("Add alongside…", () => ReviewUpdates([r], true), "Primary");
        else ActionButton("Close",()=>{ },"Primary");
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
        Say(purge ? $"Frees {size} on {library!.Display}. This can’t be undone." :
            $"Trash will still use {size} on {library!.Display}.", purge ? "WarnInk" : "ValueInk");
        CancelButton();
        ActionButton(purge ? "Delete permanently" : "Move to Trash", () => _ = Modify(rows, purge ? library!.Purge : library!.Trash, purge ? "Deleted permanently" : "Moved to Trash"), "Danger");
    }
    void Restore(Row row)
    {
        if (Working) return;
        ShowDialog("Restore image?");
        Field("Restore to", Path.Combine(Directory.GetParent(row.File.DirectoryName)!.FullName, row.File.Name));
        Say("Existing files will be kept.");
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

    void ReviewUpdates(List<Row> proposed, bool alongside = false)
    {
        if (Working || library == null || proposed.Count == 0) return;
        if (proposed.Count == 1 && proposed[0].Pinned) alongside = true;
        if (alongside && proposed.Count != 1) return;
        var rows = proposed.Where(r => alongside ? r.CanAddVersion :
            r.CanInstall && r.Remote?.Available == true && (proposed.Count == 1 || r.Bulk)).ToList();
        if (rows.Count == 0) return;
        if (rows.Count == 1 && rows[0].Remote!.Windows != null) { ReviewWindows(rows[0], alongside); return; }
        bool many = rows.Count > 1;
        bool windows = rows.Any(r => r.Remote!.Windows != null);
        ShowDialog(many ? "Choose updates" : alongside ? "Add another version" : rows[0].Title, many ? 650 : 530);
        StackPanel? advanced = null;
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 14,
            Margin = new Thickness(0, 2, 0, 8) }.Tone("Ink");
        ComboBox? target = null;
        CheckBox? confirm=null;
        var reviewed=rows.ToDictionary(row=>row,row=>row.Remote!);
        var reviewedLibrary=library;
        var selected = new List<(Row row, CheckBox pick)>();
        var windowsSources = new Dictionary<Row,WindowsLinkBox>();
        if (!many)
        {
            var r = rows[0]; var release = r.Remote!;
            Say(alongside ? r.Title+"   ·   "+r.Detail : r.Detail,"ValueInk",14);
            Body.Children.Add(summary);
            if (alongside) target=VersionFolder(r);
            else Say(r.File.DirectoryName,"Muted",13);
            DriveFilename(release);
            if (r.File.ManualMatch && !alongside)
                Say("Check the edition before replacing " + r.File.Name + ". The installed version could be newer.", "WarnInk", 13);
            else if (r.Local == r.Latest || r.State is Mode.Different or Mode.Compare)
                Say(r.File.Name, "Muted", 13);
            var details = advanced = More("Advanced options");
            Field("Current file", r.File.FullName, details);
            ReleaseFields(release, details);
            if (r.Product.Site != "") Link("Publisher’s download page  ↗", () => Site(r), details);
            if (r.Product.Archive) ArchiveNotice(release);
            if (release.Review is { } source) confirm=ConfirmSource(release,source);
            else if (release.Package != null)
            {
                MemTestNotice(release);
                Link(release.Package.Vhd ? "Get the ISO instead…" : "Get a fixed VHD instead…",
                    () => ChooseMemTest(r.File.DirectoryName, !release.Package.Vhd));
            }
            else if (release.SingleOnly || r.State is Mode.Compare or Mode.Different) Say(release.Note,"WarnInk",13);
            else Say(release.Note,"Muted",13,inPanel:details);
            selected.Add((r, new CheckBox { IsChecked = true }));
        }
        else
        {
            if (windows) Say("Windows · Third-party downloads · indexed SHA-256 required", "Muted", 13);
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
                    bool shared=SharesWindowsTarget(row,release);
                    string Caption(string source) => shared ? (source=="" ? "" : source+"   ·   ")+"Other copies kept" : source;
                    var caption=new TextBlock { Text=Caption(cached ? "Saved on PC" : ""),
                        FontSize=12, TextWrapping=TextWrapping.Wrap }.Tone("Muted");
                    caption.Visibility=Visible(caption.Text!="");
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
                        picker.Changed+=()=>
                        {
                            caption.Text=Caption(!picker.Ready ? "Link needed" : picker.Url!=null ? "Custom source" : "");
                            caption.Visibility=Visible(caption.Text!="");
                        };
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
        if (many) Body.Children.Add(summary);
        advanced ??= More("Advanced options");
        bool indexed=rows.Any(r=>r.Remote!.DistroScope!=null);
        if (indexed) Say("DistroScope · indexed SHA-256 required", "Muted", 13);
        var applySettings = TransferSettings(advanced, confirm==null && rows.Any(r => !r.Remote!.IndexedHash),
            rows.Any(r => r.Remote?.Package != null), windows, indexed:indexed);
        var keep = alongside ? new CheckBox { IsChecked = true } :
            Option("Keep previous " + (many ? "images" : "image") + " in Trash", !many, many ? Body : advanced);
        var storage = new TextBlock { TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,5,0,4) }.Tone("Muted");
        advanced.Children.Add(storage);
        bool Protected(Row row) => !alongside && row.Product.Feed=="unraid" && row.Remote!.AsVhd;
        if (!many && Protected(rows[0])) keep.IsEnabled=false;
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), FontSize = 13 }.Tone("WarnInk");
        Body.Children.Add(warning);
        CancelButton();
        void Run(bool pc)
        {
            if (Working || confirm!=null && confirm.IsChecked!=true) return;
            var chosen=selected.Where(x => x.pick.IsChecked == true).Select(x=>x.row).ToList();
            if (library!=reviewedLibrary || chosen.Any(row=>row.Remote!=reviewed[row]))
            {
                Alert("Updates changed", "Review the latest releases before continuing.");
                return;
            }
            Dismiss();
            applySettings();
            var links=chosen.Where(row=>windowsSources.GetValueOrDefault(row)?.Url!=null)
                .ToDictionary(row=>row,row=>windowsSources[row].Url!);
            _ = Install(chosen.Select(row => ((Row?)row,
                row.Remote! with { Accepted=confirm?.IsChecked==true })).ToList(), keep.IsChecked == true, pc,
                target?.SelectedItem as string, windowsLinks:links, alongside:alongside);
        }
        var pcOnly = DownloadChoice(()=>Run(true));
        pcOnly.ToolTip = "Save to " + library.DownloadFolder;
        var ok = ActionButton("Update", () => Run(false), "Primary", false);
        TransferActions(ok,confirm!=null,pcOnly,!many && !alongside ? MenuChoice("Keep both versions…",()=>ReviewUpdates([rows[0]],true)) : null);
        bool loading = true;
        void Update()
        {
            var choices = selected.Where(s => s.pick.IsChecked == true).ToList();
            int count = choices.Count;
            ok.IsEnabled = pcOnly.IsEnabled = count > 0 && (confirm==null || confirm.IsChecked==true) &&
                choices.All(x=>windowsSources.GetValueOrDefault(x.row)?.Ready!=false);
            ok.Content = many ? $"Update {count}" : alongside ? "Add alongside" : "Update";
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
            string sizeText = count == 0 ? "No images selected" : known == count ? Library.Format(total) + " download" : loading ? $"Checking sizes ({known} of {count})…" :
                known == 0 ? "Download size unavailable" : "At least " + Library.Format(total) + " to download";
            int cached = choices.Count(x => File.Exists(library.PcFile(x.row.Remote!)));
            if (cached > 0) sizeText = many ? $"{cached} of {count} already on PC" : "Saved on this PC";
            if (cached==count) pcOnly.IsEnabled=false;
            storage.Text=(expandedUnknown ? "VHD size pending" : known==count && count>0 ? Library.Format(required)+" needed" : "") +
                "    ·    "+Library.Format(free)+" free on "+library.Drive.Name[..2];
            var first=rows[0];
            string change = alongside ? "Keep "+first.Local+"   ·   Add "+first.Latest :
                first.Local==first.Latest ? first.Local : first.Local+"  →  "+first.Latest;
            if (!many && cached==0 && known==count && !first.Product.Archive && first.Remote!.Package==null)
                sizeText=Library.Format(total);
            summary.Text=many ? sizeText : change+(change.EndsWith(sizeText) ? "" : "   ·   "+sizeText);
            if (required > free)
            {
                warning.Visibility = Visibility.Visible;
                warning.Text = "This selection needs " + Library.Format(required) + " free during installation. Select fewer images or free up space.";
                ok.IsEnabled = false;
                return;
            }
            if (target != null && VersionConflict(target, reviewed[rows[0]]) is { } issue)
            {
                ok.IsEnabled = false;
                warning.Text = issue;
                warning.Visibility = Visibility.Visible;
                return;
            }
            int protectedDisks=choices.Count(x=>Protected(x.row));
            bool remove = count > protectedDisks && keep.IsChecked != true;
            warning.Text = protectedDisks > 0
                ? "Unmount Unraid first. Its VHD is always saved in Trash. Installer settings will reset." +
                    (remove ? " The update permanently deletes the other selected originals." : "")
                : remove ? (count == 1 ? "The original will be permanently deleted." : "Originals will be permanently deleted.") : "";
            warning.Visibility = Visible(warning.Text != "");
        }
        foreach (var (_, box) in selected) { box.Checked += (_, _) => Update(); box.Unchecked += (_, _) => Update(); }
        foreach(var picker in windowsSources.Values) picker.Changed+=Update;
        keep.Checked += (_, _) => Update();
        keep.Unchecked += (_, _) => Update();
        if (target != null) target.SelectionChanged += (_, _) => Update();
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
    void Pick(Row? row, Product? suggested = null)
    {
        if (Working || library == null) return;
        string pattern = suggested!=null ? "*.iso" : row == null ? "*.iso;*.vhd;*.vhdx;*.img;FydeOS_for_PC_*.bin.zip;steamdeck-*repair-*.img.bz2;unraid-installer-*.img.zip" : "*" + Path.GetExtension(row.File.Name);
        var dialog = new OpenFileDialog { Title = row == null ? "Add local image" : "Choose a replacement image", Filter = "Disk images|" + pattern, Multiselect = false };
        if (dialog.ShowDialog(this) == true) ReviewFile(row, dialog.FileName,suggested);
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

    void ReviewFile(Row? row, string path, Product? project = null)
    {
        if (Working || library == null || inventory == null) return;
        var info = new FileInfo(path);
        if (!info.Exists) { Alert("Cannot read image", "Choose a local file."); return; }
        bool convertible=row==null && DiskImage.IsSource(info.Name);
        ShowDialog(convertible ? "Add a local disk archive" : row == null ? "Add local image" : "Replace from file", 565);
        if (row != null) Say("Replace "+row.File.Name,"Muted",13);
        Say(info.Name + "    ·    " + Library.Format(info.Length), "Ink", 14, true);
        var match = ImportMatch.Supported(info.Name) ? new ImportMatch(info,project) : null;
        if (match != null) Body.Children.Add(match);
        string dated = IsoNames.Local(info);
        string DriveName() => match?.Choice == null ? dated : info.Name;
        var filename = new TextBlock { Text = "Save as   " + dated, TextWrapping = TextWrapping.Wrap,
            FontSize = 13, Margin = new Thickness(0,0,0,10) }.Tone("Muted");
        if (dated != info.Name) Body.Children.Add(filename);
        CheckBox? convert=convertible ? Option("Extract and create a fixed VHD for iODD",true) : null;

        string folder = row?.File.DirectoryName ?? library.Root;
        TextBlock? editionWarning = null;
        if (row == null)
        {
            Say("Save to", "Muted", 12, true);
            var folders = inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToList();
            var combo = new ComboBox { ItemsSource = folders, SelectedIndex = 0, FontSize = 14, Padding = new Thickness(7), Margin = new Thickness(0, -2, 0, 13) };
            var initial = convertible ? folders.FindIndex(dir=>dir.Equals(info.DirectoryName,StringComparison.OrdinalIgnoreCase)) :
                folders.FindIndex(dir => view == "d:" + Path.GetFileName(dir));
            if (initial >= 0) combo.SelectedIndex = initial;
            Body.Children.Add(combo);
            folder = (string)combo.SelectedItem;
            combo.SelectionChanged += (_, _) => folder = (string)combo.SelectedItem;
        }
        else if (row.Product.Id != "other")
        {
            editionWarning = new TextBlock { Text = "Different edition. Check the hardware, language and format.",
                FontWeight = FontWeights.SemiBold, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,0,0,9) }.Tone("WarnInk");
            Body.Children.Add(editionWarning);
        }
        var checks = More("Advanced options",out var section);
        var applySettings = TransferSettings(checks,false);
        CheckBox? keep = row != null ? KeepBackup(checks) : null;
        if (row!=null) Field("Current file",row.File.FullName,checks);
        Field("Source file", path, checks);
        string label = convertible ? "Original archive SHA-256 or SHA-512" : "Expected SHA-256 or SHA-512";
        Say(label, "Muted", 12, true, checks);
        var digest = new TextBox { FontSize = 13, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(7), MinHeight = 34, MaxHeight = 75, Margin = new Thickness(0, -2, 0, 10) };
        System.Windows.Automation.AutomationProperties.SetName(digest, label);
        checks.Children.Add(digest);
        TextBox? version = null;
        CheckBox? pin = null;
        if (!convertible)
        {
            var options = new StackPanel();
            (version, pin) = VersionOptions(options, ImageSettings.Default);
            checks.Children.Add(options);
        }
        string originalLabel = (string)section.Header;
        void UpdateHeader()
        {
            string summary = (pin?.IsChecked == true ? " · Pinned" : "") +
                (!string.IsNullOrWhiteSpace(version?.Text) ? " · Custom label" : "") +
                (!string.IsNullOrWhiteSpace(digest.Text) ? " · Checksum will be verified" : "");
            string title = originalLabel + summary;
            section.Header = title;
            System.Windows.Automation.AutomationProperties.SetName(section, title);
        }
        digest.TextChanged += (_, _) => UpdateHeader();
        if (version != null) version.TextChanged += (_, _) => UpdateHeader();
        if (pin != null) { pin.Checked += (_, _) => UpdateHeader(); pin.Unchecked += (_, _) => UpdateHeader(); }
        var suggested = row?.Remote is { Available: true } remote && (remote.Name.Equals(info.Name, StringComparison.OrdinalIgnoreCase)
            || row.Product.FixedIso && remote.TargetName.Equals(info.Name, StringComparison.OrdinalIgnoreCase))
            ? remote.Hash : "";
        digest.Text = suggested;
        bool edited = false, suggesting = false;
        digest.TextChanged += (_, _) => { if (!suggesting) edited = true; };
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Visibility = Visibility.Collapsed }.Tone("ErrorInk");
        Body.Children.Add(warning);
        CancelButton();
        var copy = ActionButton(row == null ? "Copy to library" : "Replace image", () =>
        {
            if (match is { Ready: false }) return;
            var expected = digest.Text.Trim();
            try
            {
                if (expected != "" && !Regex.IsMatch(expected, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z"))
                {
                    section.IsExpanded = true;
                    digest.Focus();
                    throw new IOException("Enter 64 or 128 hex digits, or leave the checksum field empty.");
                }
                bool create=convert?.IsChecked==true;
                string targetName = create ? DiskImage.VhdName(info.Name) : DriveName();
                library.Destination(folder, targetName, row?.File);
                if(!create) library.CheckSpace(info.Length);
                bool save = keep?.IsChecked == true;
                applySettings();
                Dismiss();
                _ = CopyLocal(row, path, folder, expected, save, create, new(match?.Choice, pin?.IsChecked == true, version?.Text ?? ""), targetName);
            }
            catch (Exception e) { warning.Text = e.Message; warning.Visibility = Visibility.Visible; }
        }, "Primary", false);
        void UpdateMatch()
        {
            copy.IsEnabled = match?.Ready ?? true;
            copy.Visibility = Visible(copy.IsEnabled);
            filename.Visibility = Visible(copy.IsEnabled && DriveName() != info.Name);
            if (editionWarning != null && row != null)
            {
                bool same = match?.Choice is { } choice ? choice == row.Product : row.Product.Matcher.IsMatch(IsoNames.PublisherName(info.Name)) &&
                    (row.Product.Icon != "windows" || WindowsMedia.Compatible(row.Product, row.File.Name, info.Name));
                editionWarning.Visibility = Visible(copy.IsEnabled && !same);
            }
            if (!edited && suggested != "")
            {
                suggesting = true;
                digest.Text = match?.Choice == null ? suggested : "";
                suggesting = false;
            }
        }
        if (match != null) match.Changed += UpdateMatch;
        UpdateMatch();
    }
}
