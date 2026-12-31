using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiscShelf;

internal sealed class ExploreCard
{
    public ExploreEntry Entry { get; }
    public string EditionText { get; }
    public string Action => Entry.LocalOnly ? "View project" : Entry.MemTest ? "Choose format" : Entry.Editions.Length == 1 ? "View details" : "View editions";
    public string Arrow => "\uE72A";
    public ProjectStats Stats => Entry.Stats;
    public Rect BarClip => new(0, 0, Stats.Bars * 6, 14);
    public string RatingStar => Stats.Rating == null ? "☆" : "★";
    public string Status { get; }
    public Visibility Badge => Status == "" ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CategoryVisibility => Status == "" ? Visibility.Visible : Visibility.Collapsed;
    public Brush Brand { get; }
    public Brush Tint { get; }
    public Geometry? Symbol { get; }
    public ImageSource? Picture { get; }
    public string Initials { get; } = "";
    static readonly string[] Colors = ["257472","3A64AF","9E4B33","704AA6","9B4168","3C773E"];

    public ExploreCard(ExploreEntry entry, int owned, bool cached, Product? selection)
    {
        Entry = entry;
        EditionText = entry.LocalOnly ? "Local import" : selection!=null ? ExploreEntry.Label(selection) : entry.MemTest ? "Free · UEFI ISO or fixed VHD" : entry.Editions.Length + " editions";
        Status = owned == 0 ? (cached ? "Saved on PC" : "") :
            entry.Editions.Length == 1 ? "On drive" : $"{owned} of {entry.Editions.Length} on drive";
        var logo = entry.Icon=="catalog" ? null : BrandIcon.Find(entry.Icon);
        if (logo==null) Initials=string.Concat(entry.Title.Where(char.IsLetterOrDigit).Take(2)).ToUpperInvariant();
        Symbol = logo?.Shape; Picture = logo?.Picture;
        var color = Palette.Logo((Color)ColorConverter.ConvertFromString("#" + (logo?.Color ?? Colors[entry.Title.Sum(ch=>(int)ch)%Colors.Length])));
        Brand = new SolidColorBrush(color);
        Tint = new SolidColorBrush(Palette.Dark && entry.Icon is "bunsen" or "aurora" or "zimaos" or "kdelinux"
            or "pikaos" or "biglinux" or "q4os" or "gnomeos" or "fydeos" or "memtest86"
            ? Color.FromRgb(222,233,244) : Color.FromArgb((byte)(Palette.Dark ? 35 : 24),color.R,color.G,color.B));
    }
}

public partial class MainWindow
{
    string category = "All";
    readonly Dictionary<string, Release> explored = new();
    ScrollViewer? ExploreScroll => ExploreCards.Template?.FindName("ExploreScroll",ExploreCards) as ScrollViewer;
    internal Func<Product,CancellationToken,Task<Release>>? ExploreLookup { get; set; }

    void ExploreFilterChanged(object sender, RoutedEventArgs e)
    {
        if (view == "explore" && !resettingCatalog) RefreshExplore(true);
    }
    void ExploreClearClick(object sender, RoutedEventArgs e) { ExploreSearch.Clear(); ExploreSearch.Focus(); }
    void ExploreResetClick(object sender, RoutedEventArgs e)
    {
        category="All";
        ExploreCollection.SelectedIndex=0;
        ExploreFamily.SelectedIndex=0;
        ExploreMissing.IsChecked=false;
        ExploreSearch.Clear();
        RefreshExplore(true);
    }

    void RefreshExplore(bool top=false)
    {
        if (ExploreTabs.Children.Count==0)
        {
            foreach (var name in ExploreCatalog.Categories)
            {
                var chip = new Button { Content=name, Padding=new Thickness(13,7,13,7), Margin=new Thickness(0,0,7,0),
                    FontSize=13, MinHeight=34 };
                chip.Click += (_,_) => { category = name; RefreshExplore(true); };
                ExploreTabs.Children.Add(chip);
            }
            ExploreCollection.ItemsSource=ExploreCatalog.Collections;
            ExploreCollection.SelectedIndex=0;
            ExploreFamily.ItemsSource=ExploreCatalog.Families;
            ExploreFamily.SelectedIndex=0;
        }
        foreach (Button chip in ExploreTabs.Children)
        {
            bool current=(string)chip.Content==category;
            chip.SetResourceReference(Control.BackgroundProperty,current ? "Teal" : "Surface");
            chip.SetResourceReference(Control.BorderBrushProperty,current ? "Teal" : "Line");
            chip.Tone(current ? "OnTeal" : "ValueInk");
        }
        var owned=items.Where(i=>!i.File.Trashed).Select(i=>i.Product.Id).ToHashSet();
        var cards = new List<ExploreCard>();
        var family=ExploreFamily.SelectedItem as string;
        var collection=ExploreCollection.SelectedItem as string;
        bool missing=library!=null && ExploreMissing.IsChecked==true;
        foreach (var entry in ExploreCatalog.Browse(collection))
        {
            if (category!="All" && entry.Category!=category || ExploreFamily.SelectedIndex>0 && entry.Family!=family) continue;
            var match=entry.Match(ExploreSearch.Text);
            if (match==null) continue;
            int onDrive = entry.Editions.Count(p=>owned.Contains(p.Id));
            if (onDrive>0 && missing) continue;
            bool cached=library!=null && entry.Editions.Any(p=>explored.TryGetValue(p.Id,out var r) && File.Exists(library.PcFile(r)));
            var selection=entry.Editions.Length==1 || entry.IsEditionSearch(ExploreSearch.Text) ? match : null;
            cards.Add(new(entry,onDrive,cached,selection));
        }
        int vhds=cards.Sum(c=>c.Entry.Editions.Count(ExploreEntry.FixedVhd));
        int isos=cards.Where(c=>!c.Entry.LocalOnly).Sum(c=>c.Entry.Editions.Length)-vhds;
        ExploreCount.Text=$"{cards.Count} {(cards.Count==1 ? "project" : "projects")}" +
            (isos==0 ? "" : $"   ·   {isos} {(isos==1 ? "ISO" : "ISOs")}") +
            (vhds==0 ? "" : $"   ·   {vhds} {(vhds==1 ? "fixed VHD" : "fixed VHDs")}");
        ExploreContext.Text=collection switch
        {
            "Popular"=>ExploreCatalog.PopularSource,
            "New to Explore"=>"Recent additions to the catalog",
            "Fixed VHDs"=>"Mount as a virtual USB disk on iODD.",
            _=>""
        };
        ExploreContext.Visibility=Visible(ExploreContext.Text.Length>0);
        ExploreHint.Visibility=Visible(ExploreSearch.Text.Length==0);
        ExploreClear.Visibility=Visible(ExploreSearch.Text.Length>0);
        ExploreEmpty.Visibility=Visible(cards.Count==0);
        ExploreMissing.IsEnabled=library!=null;
        var previous=ExploreCards.ItemsSource as ExploreCard[][];
        if (previous==null || previous.Sum(row=>row.Length)!=cards.Count || !previous.SelectMany(row=>row).Zip(cards).All(pair=>
            pair.First.Entry==pair.Second.Entry && pair.First.Status==pair.Second.Status && pair.First.EditionText==pair.Second.EditionText &&
            pair.First.Brand.ToString()==pair.Second.Brand.ToString()))
            ExploreCards.ItemsSource=cards.Chunk(3).ToArray();
        if (top && ExploreCards.IsLoaded) ExploreScroll?.ScrollToTop();
    }

    void ExploreCardClick(object sender, RoutedEventArgs e)
    {
        if (Working || sender is not Button { DataContext: ExploreCard card }) return;
        var entry=card.Entry;
        if (entry.LocalOnly)
        {
            var local=entry.Editions[0];
            var existing=items.FirstOrDefault(i=>!i.File.Trashed && i.Product.Id==local.Id);
            ShowDialog(entry.Title);
            Say(entry.Summary);
            Say(entry.Stats.Description,"Muted",13);
            if (local.Site!=entry.Stats.Page)
                Link("Project website  ↗",()=>OpenWeb(local.Site));
            Link("DistroWatch  ↗",()=>OpenWeb(entry.Stats.Page));
            if (existing!=null)
                ActionButton("Show in library",()=>ShowInLibrary(existing),"Primary");
            else if (library!=null)
            {
                CancelButton();
                ActionButton("Add local ISO…",()=>Pick(null,local),"Primary");
            }
            else ActionButton("Close",()=>{ },"Primary");
            return;
        }
        if (entry.MemTest)
        {
            var selected = entry.Editions.Length == 1 ? entry.Editions[0] :
                entry.IsEditionSearch(ExploreSearch.Text) ? entry.Match(ExploreSearch.Text) : null;
            ChooseMemTest(vhd: selected == null ? null : ExploreEntry.FixedVhd(selected));
            return;
        }
        var match=!entry.IsEditionSearch(ExploreSearch.Text) ?
            entry.Editions.FirstOrDefault(p=>items.Any(i=>!i.File.Trashed && i.Product.Id==p.Id)) :
            entry.Match(ExploreSearch.Text);
        _ = ExploreDetails(entry,match ?? entry.Editions[0]);
    }

    void ShowInLibrary(Row row)
    {
        view="all";
        ResetFilters();
        Search.Text=items.Any(i=>i!=row && !i.File.Trashed && i.Product.Id==row.Product.Id)
            ? row.Title+" "+row.Product.Edition : row.File.Name;
        Refresh(true);
    }

    ComboBox ExplorePicker(string title, string[] labels, int selected)
    {
        Say(title,"Muted",12,true);
        var box=new ComboBox { ItemsSource=labels, SelectedIndex=Math.Max(0,selected), Padding=new Thickness(9,6,9,6),
            Margin=new Thickness(0,-3,0,12), FontSize=14 };
        AutomationProperties.SetName(box,title);
        Body.Children.Add(box);
        return box;
    }

    enum ExploreIntent { Browse, Copy, Reinstall, PcOnly }

    async Task ExploreDetails(ExploreEntry entry, Product product, string? folder = null, bool vhd=true,
        Release? resolved=null, ExploreIntent intent=ExploreIntent.Browse)
    {
        if (Working) return;
        var lib=library;
        ShowDialog(entry.Title,530);
        var owned=items.Where(i=>!i.File.Trashed).ToLookup(i=>i.Product.Id);
        string Edition(Product p) => ExploreEntry.Label(p).Replace(" · Fixed VHD","") +
            (p!=product && owned.Contains(p.Id) ? "    ·    On drive" : "");
        var picker=entry.Editions.Length > 1
            ? ExplorePicker("Edition",entry.Editions.Select(Edition).ToArray(),Array.IndexOf(entry.Editions,product)) : null;
        if (picker == null) Say(Edition(product),"ValueInk",14);
        ComboBox? format=entry.Archive ? ExplorePicker("Image format",
            ["Fixed VHD · iODD virtual USB",product.Feed switch { "steamdeck"=>"Original archive · IMG.BZ2",
                "unraid"=>"Original archive · IMG.ZIP", _=>"Original archive · BIN.ZIP" }],vhd ? 0 : 1) : null;
        var copies=owned[product.Id].Where(i=>!entry.Archive || DiskImage.IsVhd(i.File.Name)==vhd).ToArray();
        var existing=copies.FirstOrDefault();
        ComboBox? target=null;
        string? SelectedFolder()=>target?.SelectedItem as string ?? folder;
        if (picker != null) picker.SelectionChanged += (_,_) =>
        {
            if (picker.SelectedIndex>=0 && picker.IsLoaded)
                _=ExploreDetails(entry,entry.Editions[picker.SelectedIndex],SelectedFolder(),vhd);
        };
        if(format!=null) format.SelectionChanged+=(_,_)=>{
            if(format.SelectedIndex>=0 && format.IsLoaded)
                _=ExploreDetails(entry,product,SelectedFolder(),format.SelectedIndex==0,resolved);
        };
        void Publisher(Panel? panel = null) =>
            Link("Visit "+new Uri(product.Site).Host+"  ↗",()=>OpenWeb(product.Site),panel);
        if (lib==null || inventory==null)
        {
            Publisher();
            Say("Choose a library folder to download images.","Muted",13);
            CancelButton();
            ActionButton("Choose folder…",()=>BrowseClick(this,new RoutedEventArgs()),"Primary");
            return;
        }
        var loading=new TextBlock { Text="Checking release…",Margin=new Thickness(0,8,0,6) }.Tone("Muted");
        Body.Children.Add(loading);
        CancelButton();
        using var operation = new CancellationTokenSource();
        previewSizes=operation;
        var ct=operation.Token;
        try
        {
            var release=resolved ?? await Task.Run(async () =>
            {
                if(ExploreLookup!=null) return await ExploreLookup(product,ct);
                var feeds=new Feeds(ct,client:lib.Client);
                // Preserve the installed release channel when offering an in-place update.
                var found=copies.Length==1 ? (await feeds.Check(copies[0].File)) with { ExploreId=product.Id }
                    : await feeds.Discover(product);
                return found.Size!=null ? found : found with { Size=await Web.Size(found.Url,ct) };
            },ct);
            if (ct.IsCancellationRequested || lib!=library) return;
            if (!ExploreCatalog.CanAdd(release) || release.ExploreId!=product.Id) throw new InvalidDataException("Edition mismatch.");
            resolved=release;
            if(entry.Archive) release=release with { AsVhd=vhd };
            previewSizes=null;
            explored[product.Id]=release;
            Body.Children.Remove(loading);
            Actions.Children.Clear();
            var size=release.Size is long bytes ? Library.Format(bytes) : "Size unavailable";
            var build=release.BazziteBuild?.ToString("yyyy-MM-dd") ?? Catalog.Pretty(product,release.Version);
            var cached=File.Exists(lib.PcFile(release));
            bool pcOnly=intent==ExploreIntent.PcOnly;
            bool copy=intent==ExploreIntent.Copy;
            bool reinstall=intent==ExploreIntent.Reinstall;
            // A fresh lookup must not overwrite the state of a concurrent library scan.
            Mode Compare(Row row)
            {
                var probe=new Row(row.File) { LastDigest=row.LastDigest };
                probe.Set(release);
                if (probe.State==Mode.Current && release.TargetSize is long expected && row.File.Length!=expected)
                    return Mode.Different;
                return probe.State;
            }
            var current=copies.FirstOrDefault(i=>Compare(i)==Mode.Current);
            existing=current ?? existing;
            var state=existing==null ? Mode.Manual : Compare(existing);
            bool single=copies.Length==1 && existing is { Pinned:false } && !existing.File.ManualMatch;
            bool update=single && (state==Mode.Update ||
                state==Mode.Review && !release.Snapshot && !product.CompareContent &&
                Catalog.Compare(release.Version,existing!.File.Version)>0);
            bool replace=(update || reinstall && single) && !copy && !pcOnly;
            bool installed=existing!=null && !replace && !copy && !pcOnly;
            string label=build+"   ·   "+size+(release.AsVhd ? " download" : "");
            void Open(ExploreIntent next) => _=ExploreDetails(entry,product,SelectedFolder(),vhd,resolved,next);

            if (installed)
            {
                var status = copies.Length>1 ? $"{copies.Length} copies on drive" : state switch
                {
                    Mode.Current => "✓  Up to date",
                    Mode.Ahead => "Newer version on drive",
                    Mode.Compare => "Compare checksums to confirm this version",
                    Mode.Different => "The installed image differs from this release",
                    Mode.Site when release.Snapshot => "Saved catalog build",
                    _ => "On drive"
                };
                Say(status+(existing!.Pinned ? "   ·   Pinned" : ""),state==Mode.Current ? "GoodInk" : "ValueInk",14,true);
                Say(state==Mode.Current && copies.Length==1 ? label :
                    (copies.Length==1 ? existing.Local+" on drive   ·   " : "")+"Available   "+label, "Ink",14);
                if(copies.Length==1) Say(existing.File.DirectoryName,"Muted",13);
            }
            else
            {
                if (replace && !reinstall) label=existing!.Local+"  →  "+label;
                Say(label,"Ink",15,true);
                if (replace)
                {
                    Say(existing!.File.DirectoryName,"Muted",13);
                    if (reinstall) Say("Replace "+existing.File.Name+"?", "WarnInk",13);
                    if (product.Feed=="unraid" && release.AsVhd)
                        Say("Unmount Unraid first. Settings reset. The original VHD goes to Trash.","WarnInk",13);
                }
                else if (!pcOnly)
                {
                    var folders=inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToArray();
                    string preferred=entry.Category=="Recovery" ? "Utilities" : "Linux";
                    folder ??= existing?.File.DirectoryName ?? folders.FirstOrDefault(d=>Path.GetFileName(d).Equals(preferred,StringComparison.OrdinalIgnoreCase)) ?? lib.Root;
                    target=ExplorePicker(copy ? "Save another copy to" : "Save to",folders,Array.IndexOf(folders,folder));
                    target.ToolTip=target.SelectedItem;
                }
                DriveFilename(release);
                if (entry.Archive) ArchiveNotice(release);
                if (cached) Say("Saved on this PC","GoodInk",13);
                else if(release.AsVhd && File.Exists(lib.PcFile(release with { AsVhd=false })))
                    Say("Converts the saved archive on this PC.","GoodInk",13);
            }
            var details=More(installed || pcOnly ? "Details" : "Advanced options");
            Say(entry.Summary,"ValueInk",13,inPanel:details);
            if (product.Definition is { } rule)
            {
                Field("Catalog edition",product.Id,details);
                Field("Release source",rule.GitHub!="" ? "github.com/"+rule.GitHub : rule.Checksum,details);
            }
            if (existing!=null) Field("On drive",string.Join("\n", copies.Select(i=>i.File.FullName)),details);
            ReleaseFields(release,details);
            Publisher(details);
            if (entry.Stats.Id!="")
            {
                Say(entry.Stats.Description,"ValueInk",13,inPanel:details);
                Link("View on DistroWatch  ↗",()=>OpenWeb(entry.Stats.Rating==null ? entry.Stats.Page : entry.Stats.Reviews),details);
            }
            if (cached) Link("Open PC downloads  ↗",()=>OpenDownloads(lib.DownloadFolder),details);
            if (installed)
            {
                InstalledActions(existing!,
                    cached ? MenuChoice("Open PC downloads",()=>OpenDownloads(lib.DownloadFolder)) :
                        DownloadChoice(()=>
                        {
                            if (release.Review!=null || release.SingleOnly || !transferOptions.VerifyDownload)
                                Open(ExploreIntent.PcOnly);
                            else { Dismiss(); _=Install([(null,release)],true,true); }
                        }),
                    MenuChoice("Add another copy…",()=>Open(ExploreIntent.Copy)),
                    single && state is Mode.Current or Mode.Different or Mode.Compare
                        ? MenuChoice("Reinstall…",()=>Open(ExploreIntent.Reinstall)) : null);
                return;
            }

            var confirm=release.Review is { } source ? ConfirmSource(release,source) : null;
            if (confirm==null && (release.SingleOnly || product.Feed=="unraid" && !replace)) Say(release.Note,"WarnInk",13);
            if (release.DistroScope!=null) Say("DistroScope · indexed SHA-256 required","Muted",13);
            var apply=TransferSettings(details,confirm==null && !release.IndexedHash,pcOnly:pcOnly);
            var keep=replace && !(product.Feed=="unraid" && release.AsVhd) ? KeepBackup(details) : null;
            var notice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,3,0,0),
                Visibility=Visibility.Collapsed}.Tone("WarnInk");
            Body.Children.Add(notice);
            void StartDownload(bool pc)
            {
                if (library!=lib || Working || confirm!=null && confirm.IsChecked!=true) return;
                if (replace && (existing!.Pinned || !items.Contains(existing))) return;
                apply();
                Dismiss();
                _=Install([(replace ? existing : null,release with { Accepted=confirm?.IsChecked==true })],
                    keep?.IsChecked!=false,pc,SelectedFolder());
            }
            CancelButton();
            var pc=cached || pcOnly ? null : DownloadChoice(()=>StartDownload(true));
            var caption=pcOnly ? "Download to PC" : replace ? reinstall ? "Reinstall" : "Update" :
                copy ? "Add another copy" : cached ? "Add to drive" : "Download & install";
            var add=ActionButton(caption,()=>StartDownload(pcOnly),"Primary",false);
            var alternate=replace && !reinstall ? MenuChoice("Keep both versions…",()=>Open(ExploreIntent.Copy)) : null;
            var convert=entry.Archive && vhd && existing==null && owned[product.Id].FirstOrDefault(i=>DiskImage.IsSource(i.File.Name)) is { } saved
                ? MenuChoice("Convert existing archive…",()=>ReviewFile(null,saved.File.FullName)) : null;
            TransferActions(add,confirm!=null,pc,alternate,convert,existing!=null ? MenuChoice("Show in library",()=>{ Dismiss(); ShowInLibrary(existing); }) : null);
            void ValidateTarget()
            {
                bool accepted=confirm==null || confirm.IsChecked==true;
                if (pc!=null) pc.IsEnabled=accepted;
                add.IsEnabled=accepted;
                if (pcOnly) return;
                try
                {
                    string path=replace ? existing!.File.DirectoryName : SelectedFolder() ?? throw new IOException("Choose a folder.");
                    if (target!=null) target.ToolTip=path;
                    lib.Destination(path,release.TargetName,replace ? existing!.File : null);
                    if (release.TargetSize is long length) lib.CheckSpace(length);
                    notice.Visibility=Visibility.Collapsed;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {
                    add.IsEnabled=false;
                    notice.Text=copy && SelectedFolder() is { } path &&
                        copies.Any(i=>i.File.FullName.Equals(Path.Combine(path,release.TargetName),StringComparison.OrdinalIgnoreCase))
                        ? "Choose another folder for this copy." : e.Message;
                    notice.Visibility=Visibility.Visible;
                }
            }
            if (confirm!=null)
            {
                confirm.Checked+=(_,_)=>ValidateTarget();
                confirm.Unchecked+=(_,_)=>ValidateTarget();
            }
            if (target!=null) target.SelectionChanged+=(_,_)=>ValidateTarget();
            ValidateTarget();
        }
        catch(Exception e)
        {
            if (ct.IsCancellationRequested || lib!=library) return;
            Body.Children.Remove(loading);
            Problem(e.Message);
            Publisher();
            if (existing!=null) ActionButton("Show in library",()=>ShowInLibrary(existing));
            ActionButton("Retry",()=>_=ExploreDetails(entry,product,SelectedFolder(),vhd),"Primary");
        }
        finally { if (previewSizes==operation) previewSizes=null; }
    }
}
