using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DiscShelf;

public partial class MainWindow
{
    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token,
        [MarshalAs(UnmanagedType.LPWStr)] out string path);

    internal string? BrowserDownloads { get; set; }
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();
    internal Func<uint> ClipboardSequence { get; set; } = GetClipboardSequenceNumber;
    internal Func<string> ReadLink { get; set; } = () => Clipboard.GetText();
    internal Action<string>? WindowsBrowser { get; set; }
    Action? onBrowserReturn;

    protected override void OnActivated(EventArgs e)
    {
        var capture=onBrowserReturn;
        onBrowserReturn=null;
        base.OnActivated(e);
        capture?.Invoke();
    }

    // One control per ISO. A temporary link is scoped to this dialog and never
    // replaces the canonical release on the row or in the PC cache key.
    sealed class WindowsLinkBox : StackPanel
    {
        internal readonly TextBox Input=new() { FontSize=13, MaxLength=8192, Padding=new Thickness(8,6,8,6),
            IsUndoEnabled=false, VerticalContentAlignment=VerticalAlignment.Center };
        internal readonly Button Paste=new() { Content="Paste link", Margin=new Thickness(6,0,0,0) };
        internal readonly Button Reset=new() { Margin=new Thickness(6,0,0,0), Visibility=Visibility.Collapsed };
        internal readonly Button Capture;
        internal string? Url { get; private set; }
        internal bool Ready { get; private set; }
        internal event Action? Changed;
        internal WindowsLinkBox(MainWindow owner,Release release)
        {
            var source=release.Windows!;
            bool direct=release.Url!="";
            var page=source.BrowserPage(release.Name);
            var host=new Uri(page).Host;
            string site=host switch { "zerofs.link"=>"ZeroFS", "massgrave.dev"=>"Massgrave", _=>host };
            var status=new TextBlock { FontSize=13,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6) };
            Children.Add(status);
            string original=direct ? new Uri(release.Url).Host : "";
            if (original=="archive.org") original="Internet Archive (archive.org)";
            bool waiting=false;
            void Refresh(string? warning=null)
            {
                Url=null;
                var text=Input.Text.Trim();
                if(text!="")
                {
                    try { Url=WindowsMedia.DirectLink(text,source,release.Name); }
                    catch (InvalidDataException ex) { warning=ex.Message; }
                }
                Ready=Url!=null || text=="" && direct && !waiting;
                Reset.Visibility=Visible(waiting || Input.Text.Length>0);
                status.Text=warning ?? (Url!=null ? "Using link from " + new Uri(Url).IdnHost :
                    waiting ? "Paste the direct file link from your browser’s Downloads list." :
                    direct ? "Direct download    ·    "+original : "Choose a local ISO or paste a direct link.");
                status.Tone(warning!=null ? "WarnInk" : Ready ? "GoodInk" : "ValueInk");
                Changed?.Invoke();
            }
            void PasteLink(bool fromBrowser)
            {
                try
                {
                    string text=owner.ReadLink().Trim();
                    var url=WindowsMedia.DirectLink(text,source,release.Name);
                    // Automatic pickup is conservative. A signed URL that hides
                    // its filename can still be supplied with an explicit paste.
                    if (fromBrowser && !WindowsMedia.NamesIso(url,release.Name))
                    {
                        Refresh("No matching filename in the copied link. Use Paste link if this is the direct download.");
                        return;
                    }
                    Input.Text=text;
                    Input.CaretIndex=0;
                }
                catch (InvalidDataException ex) { Refresh(ex.Message); }
                catch (ExternalException) { Refresh("The clipboard is busy. Copy the file link and paste it here."); }
            }

            var edit=new DockPanel();
            Reset.Content=direct ? "Use default" : "Clear";
            DockPanel.SetDock(Reset,Dock.Right); edit.Children.Add(Reset);
            DockPanel.SetDock(Paste,Dock.Right); edit.Children.Add(Paste);
            AutomationProperties.SetName(Input,"Direct HTTPS download link for "+release.Name);
            Input.ToolTip="Paste a direct HTTPS file link for "+release.Name;
            var field=new Grid();
            field.Children.Add(Input);
            var hint=new TextBlock { Text="Paste a direct HTTPS link to the ISO", IsHitTestVisible=false,
                FontSize=13, Margin=new Thickness(10,0,5,0),VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis }.Tone("Muted");
            field.Children.Add(hint);
            edit.Children.Add(field);
            Children.Add(edit);
            var links=new WrapPanel();
            Children.Add(links);
            Button WebButton(string label,Action click)
            {
                var button=new Button { Content=label+"  ↗", Style=(Style)owner.FindResource("Plain"), FontSize=13,
                    Padding=new Thickness(0,5,10,5), Margin=new Thickness(0,2,9,1), FontWeight=FontWeights.SemiBold };
                button.Tone("Teal");
                button.Click+=(_,_)=>click();
                links.Children.Add(button);
                return button;
            }
            void Open(string address) => (owner.WindowsBrowser ?? owner.OpenWeb)(address);
            Capture=WebButton("Open "+site+" & capture",()=>
            {
                Input.Clear();
                waiting=true;
                Refresh("Copy the ISO link in your browser, then return to DiscShelf.");
                uint before=owner.ClipboardSequence();
                owner.onBrowserReturn=()=>
                {
                    if(!IsVisible || !IsEnabled || !waiting || Input.Text!="") return;
                    uint after=owner.ClipboardSequence();
                    if (before!=0 && after!=0 && before!=after) PasteLink(true);
                    else Refresh("No new link detected. Paste a file link or finish the download in your browser.");
                };
                Open(page);
            });
            Capture.ToolTip="Open the exact listing for "+release.Name+" and check for a newly copied link once on return.";
            if (source.FilePage!="") WebButton("Massgrave list",()=>Open(source.Listing(release.Name)));
            WebButton("NTriver",()=>Open(source.LinkGenerator(release.Name)));
            Input.TextChanged+=(_,_)=>{ hint.Visibility=Visible(Input.Text.Length==0); Refresh(); };
            Reset.Click+=(_,_)=>{ waiting=false; Input.Clear(); Refresh(); };
            Paste.Click+=(_,_)=>{ waiting=true; Input.Clear(); PasteLink(false); };
            Refresh();
        }
    }

    static string DefaultDownloads()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        return SHGetKnownFolderPath(downloads, 0x4000, IntPtr.Zero, out var path) == 0
            ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    bool SharesWindowsTarget(Row row, Release release) => items.Any(r => r != row && !r.File.Trashed &&
        r.File.DirectoryName.Equals(row.File.DirectoryName, StringComparison.OrdinalIgnoreCase) &&
        r.Remote?.Name.Equals(release.Name, StringComparison.OrdinalIgnoreCase) == true);

    void ReviewWindows(Row row, bool alongside = false)
    {
        if (Working || library == null || row.Remote is not { Windows: { } source, Available: true } release) return;
        var lib = library;
        bool current = row.State == Mode.Current;
        bool cached = File.Exists(lib.PcFile(release));
        var folder = row.File.DirectoryName;
        var destination = Path.Combine(folder, release.Name);
        bool conflict = !row.File.FullName.Equals(destination, StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(destination) || Directory.Exists(destination));
        bool shared = SharesWindowsTarget(row, release);

        ShowDialog(current ? "Download " + row.Title : alongside ? "Add another version" : "Update " + row.Title, 635);
        Say(row.Detail + "    ·    " + (current ? row.Latest : row.Local + "  →  " + row.Latest) +
            "    ·    " + Library.Format(release.Size!.Value), "ValueInk", 14, true);
        ComboBox? target = alongside ? VersionFolder(row) : null;
        if (!alongside && !current) Say(folder,"Muted",13);
        if (alongside) conflict = false;
        if (conflict) Say("That filename is already in use.", "WarnInk", 13, true);
        else if (shared && !current && !alongside) Say("Other copies will be kept.", "ValueInk", 13);
        var details=More("Advanced options",out var section);
        if (!current) Field("Selected image", row.File.FullName, details);
        ReleaseFields(release, details);
        if (source.Reference != "") Link("View checksum record  ↗", () => OpenWeb(source.Reference), details);

        string? file = null;
        var downloads = BrowserDownloads ?? DefaultDownloads();
        WindowsLinkBox? link = null;
        if (cached) Say("Saved on this PC", "GoodInk", 13);
        else
        {
            link=new WindowsLinkBox(this,release);
            if (release.Url=="") Body.Children.Insert(Body.Children.IndexOf(section),link);
            else details.Children.Insert(0,link);
        }
        var selectedFile = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Margin = new Thickness(0,0,0,6), Visibility = Visibility.Collapsed }.Tone("ValueInk");
        Body.Children.Add(selectedFile);
        Say("Third-party source · indexed SHA-256 required", "Muted", 13);
        bool canWrite = !current && !conflict && (alongside ? row.CanAddVersion : row.CanInstall);
        if (canWrite)
        {
            try { lib.CheckSpace(release.Size.Value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Say(ex.Message,"WarnInk",13); canWrite = false; }
        }
        var settings = canWrite ? TransferSettings(details,false) : null;
        var keep = canWrite && !alongside ? KeepBackup(details) : null;
        var conflictHint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Visibility=Visibility.Collapsed }.Tone("WarnInk");
        Body.Children.Add(conflictHint);
        void StartJob(bool pcOnly)
        {
            if (row.Remote != release || library != lib) { Alert("Release changed", "Reopen the image to review its current release."); return; }
            if (!pcOnly) settings?.Invoke();
            Dismiss();
            var urls=file==null && link?.Url is { } url ? new Dictionary<Row,string> { [row]=url } : null;
            _ = Install([(row, release)], keep?.IsChecked != false, pcOnly, target?.SelectedItem as string,
                windowsLinks:urls, windowsFile:file, alongside:alongside);
        }
        CancelButton();
        var browse = MenuChoice("Choose ISO…",()=>{ });
        var pc = DownloadChoice(()=>StartJob(true));
        var apply = ActionButton(canWrite ? alongside ? "Add alongside" : "Update" : cached ? "Open PC downloads" : "Download to PC",
            () =>
            {
                if (!canWrite && cached) { Dismiss(); OpenDownloads(lib.DownloadFolder); }
                else StartJob(!canWrite);
            }, "Primary",false);
        TransferActions(apply, false, canWrite ? pc : null, canWrite ? browse : null,
            !alongside && row.CanAddVersion ? MenuChoice("Keep both versions…",()=>ReviewWindows(row,true)) : null);
        void RefreshSource()
        {
            bool ready = cached || link?.Ready==true;
            pc.IsEnabled = ready && !cached && file == null;
            var problem = target == null ? null : VersionConflict(target, release);
            conflictHint.Text = problem ?? "";
            conflictHint.Visibility = Visible(problem != null);
            apply.IsEnabled = problem == null && (ready || file != null);
            selectedFile.Text = file == null ? "" : "Selected ISO on this PC   ·   " + file;
            selectedFile.Visibility = file == null ? Visibility.Collapsed : Visibility.Visible;
            browse.Header = file == null ? "Choose ISO…" : "Clear selection";
            if (link!=null && release.Url!="") section.Header=link.Url!=null ? "Advanced options · Custom source" : "Advanced options";
            if (link!=null) link.Visibility = Visible(file==null);
        }
        if (link!=null) link.Changed += RefreshSource;
        if (target!=null) target.SelectionChanged += (_,_) => RefreshSource();
        bool ignoreDownloads = false;
        browse.Click += (_, _) =>
        {
            ignoreDownloads = true;
            if (file != null) { file = null; RefreshSource(); return; }
            var picker = new OpenFileDialog { Filter = "Windows ISO (*.iso)|*.iso", CheckFileExists = true,
                Title = "Choose the downloaded Windows ISO", FileName = release.Name };
            if (Directory.Exists(downloads)) picker.InitialDirectory = downloads;
            if (picker.ShowDialog(this) != true) return;
            file = picker.FileName;
            RefreshSource();
        };
        // Only inspect the exact public filename on return from the browser.
        // An exact size enables review. The SHA-256 comparison still runs before staging.
        void FindDownload(object? sender, EventArgs args)
        {
            if (ignoreDownloads || file != null || link?.Input.Text.Trim().Length>0 || !Path.IsPathFullyQualified(downloads) ||
                downloads.StartsWith(@"\\", StringComparison.Ordinal)) return;
            try
            {
                var candidate = new FileInfo(Path.Combine(downloads, release.Name));
                if (candidate.Exists && candidate.Length == release.Size && !candidate.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    !candidate.FullName.Equals(destination, StringComparison.OrdinalIgnoreCase))
                {
                    file = candidate.FullName;
                    RefreshSource();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (!cached && canWrite)
        {
            Activated += FindDownload;
            selectedFile.Unloaded += (_, _) => Activated -= FindDownload;
            FindDownload(null, EventArgs.Empty);
        }
        RefreshSource();
    }
}
