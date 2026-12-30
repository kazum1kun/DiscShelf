using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiscShelf;

internal sealed class ExploreCard
{
    public ExploreEntry Entry { get; }
    public string EditionText { get; }
    public string Action => Entry.Editions.Length == 1 ? "View details" : "View editions";
    public string Arrow => "\uE72A";
    public string Status { get; }
    public Visibility Badge => Status == "" ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CategoryVisibility => Status == "" ? Visibility.Visible : Visibility.Collapsed;
    public Brush Brand { get; }
    public Brush Tint { get; }
    public Geometry? Symbol { get; }
    public ImageSource? Picture { get; }

    public ExploreCard(ExploreEntry entry, int owned, bool cached, Product? selection)
    {
        Entry = entry;
        EditionText = selection!=null ? ExploreEntry.Label(selection) : entry.Editions.Length + " editions";
        Status = owned == 0 ? (cached ? "Saved on PC" : "") :
            entry.Editions.Length == 1 ? "On drive" : $"{owned} of {entry.Editions.Length} on drive";
        var logo = BrandIcon.Find(entry.Icon);
        Symbol = logo?.Shape; Picture = logo?.Picture;
        var color = Palette.Logo((Color)ColorConverter.ConvertFromString("#" + (logo?.Color ?? "456584")));
        Brand = new SolidColorBrush(color);
        Tint = new SolidColorBrush(Palette.Dark && entry.Icon is "bunsen" or "aurora" or "zimaos" or "kdelinux"
            or "pikaos" or "biglinux" or "q4os" or "gnomeos" or "fydeos"
            ? Color.FromRgb(222,233,244) : Color.FromArgb((byte)(Palette.Dark ? 35 : 24),color.R,color.G,color.B));
    }
}

public partial class MainWindow
{
    string category = "All";
    readonly Dictionary<string, Release> explored = new();
    internal Func<Product,CancellationToken,Task<Release>>? ExploreLookup { get; set; }

    void ExploreFilterChanged(object sender, RoutedEventArgs e)
    {
        if (view == "explore") RefreshExplore(true);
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
        int archives=cards.Where(c=>c.Entry.Archive).Sum(c=>c.Entry.Editions.Length);
        int isos=cards.Sum(c=>c.Entry.Editions.Length)-archives;
        ExploreCount.Text=$"{cards.Count} {(cards.Count==1 ? "project" : "projects")}" +
            (isos==0 ? "" : $"   ·   {isos} {(isos==1 ? "ISO" : "ISOs")}") +
            (archives==0 ? "" : $"   ·   {archives} {(archives==1 ? "fixed VHD" : "fixed VHDs")}");
        ExploreContext.Text=collection switch
        {
            "Popular"=>ExploreCatalog.PopularSource,
            "New to Explore"=>"Recent additions to the catalog. Choose a project to check the latest release.",
            "Now direct"=>"These eight projects now download in DiscShelf. Review any verification limits before saving.",
            "Fixed VHDs"=>"DiscShelf creates a virtual USB disk on your PC. Choose Original archive to skip conversion.",
            _=>""
        };
        ExploreContext.Visibility=Visible(ExploreContext.Text.Length>0);
        ExploreHint.Visibility=Visible(ExploreSearch.Text.Length==0);
        ExploreClear.Visibility=Visible(ExploreSearch.Text.Length>0);
        ExploreEmpty.Visibility=Visible(cards.Count==0);
        ExploreMissing.IsEnabled=library!=null;
        var previous=ExploreCards.ItemsSource as List<ExploreCard>;
        if (previous==null || previous.Count!=cards.Count || !previous.Zip(cards).All(pair=>
            pair.First.Entry==pair.Second.Entry && pair.First.Status==pair.Second.Status && pair.First.EditionText==pair.Second.EditionText &&
            pair.First.Brand.ToString()==pair.Second.Brand.ToString()))
            ExploreCards.ItemsSource=cards;
        if (top) ExploreScroll.ScrollToTop();
    }

    void ExploreCardClick(object sender, RoutedEventArgs e)
    {
        if (Working || sender is not Button { DataContext: ExploreCard card }) return;
        var entry=card.Entry;
        var match=!entry.IsEditionSearch(ExploreSearch.Text) ?
            entry.Editions.FirstOrDefault(p=>!items.Any(i=>!i.File.Trashed && i.Product.Id==p.Id)) :
            entry.Match(ExploreSearch.Text);
        _ = ExploreDetails(entry,match ?? entry.Editions[0]);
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

    async Task ExploreDetails(ExploreEntry entry, Product product, string? folder = null, bool vhd=true, Release? resolved=null)
    {
        if (Working) return;
        var lib=library;
        ShowDialog(entry.Title,595);
        Say(entry.Family+"   ·   "+entry.Category,"Muted",12,true);
        Say(entry.Summary,"ValueInk",14);
        var owned=items.Where(i=>!i.File.Trashed).ToLookup(i=>i.Product.Id);
        var picker=ExplorePicker("Edition",entry.Editions.Select(p=>ExploreEntry.Label(p).Replace(" · Fixed VHD","") +
            (owned.Contains(p.Id) ? "    ·    On drive" : "")).ToArray(),Array.IndexOf(entry.Editions,product));
        ComboBox? format=entry.Archive ? ExplorePicker("Save as",
            ["Fixed VHD · iODD virtual USB",product.Feed switch { "steamdeck"=>"Original archive · IMG.BZ2",
                "unraid"=>"Original archive · IMG.ZIP", _=>"Original archive · BIN.ZIP" }],vhd ? 0 : 1) : null;
        var existing=owned[product.Id].FirstOrDefault(i=>!entry.Archive || DiskImage.IsVhd(i.File.Name)==vhd);
        if(entry.Archive && vhd && existing==null && owned[product.Id].FirstOrDefault(i=>DiskImage.IsSource(i.File.Name)) is { } saved)
            Link("Convert the archive on this drive instead…",()=>ReviewFile(null,saved.File.FullName));
        ComboBox? target=null;
        if (lib!=null && inventory!=null)
        {
            var folders=inventory.Folders.Order(StringComparer.OrdinalIgnoreCase).ToArray();
            string defaultFolder=entry.Category=="Recovery" ? "Utilities" : "Linux";
            folder ??= folders.FirstOrDefault(d=>Path.GetFileName(d).Equals(defaultFolder,StringComparison.OrdinalIgnoreCase)) ?? lib.Root;
            if(existing==null)
            {
                target=ExplorePicker("Destination folder",folders,Array.IndexOf(folders,folder));
                target.ToolTip=target.SelectedItem;
                target.SelectionChanged+=(_,_)=>target.ToolTip=target.SelectedItem;
            }
            else Say("This edition is already on the drive. Open it in your library to check for updates.\n"+existing.File.FullName,"GoodInk",13);
        }
        string? SelectedFolder()=>target?.SelectedItem as string ?? folder;
        picker.SelectionChanged += (_,_) =>
        {
            if (picker.SelectedIndex>=0 && picker.IsLoaded)
                _=ExploreDetails(entry,entry.Editions[picker.SelectedIndex],SelectedFolder(),vhd);
        };
        if(format!=null) format.SelectionChanged+=(_,_)=>{
            if(format.SelectedIndex>=0 && format.IsLoaded)
                _=ExploreDetails(entry,product,SelectedFolder(),format.SelectedIndex==0,resolved);
        };
        Link("Visit "+new Uri(product.Site).Host+"  ↗",()=>OpenWeb(product.Site));
        if (lib==null)
        {
            Say("Choose a library folder to save images to your PC or drive.","WarnInk",13);
            CancelButton();
            ActionButton("Choose folder…",()=>BrowseClick(this,new RoutedEventArgs()),"Primary");
            return;
        }
        var loading=new TextBlock{Text="Checking the publisher’s current download…",Margin=new Thickness(0,8,0,6)}.Tone("Muted");
        Body.Children.Add(loading);
        CancelButton();
        if (existing!=null)
            ActionButton("Show in library",()=>{ view="all"; ResetFilters(); Search.Text=existing.File.Name; Refresh(true); });
        using var operation = new CancellationTokenSource();
        previewSizes=operation;
        var ct=operation.Token;
        try
        {
            var release=resolved ?? await Task.Run(async () =>
            {
                if(ExploreLookup!=null) return await ExploreLookup(product,ct);
                var found=await new Feeds(ct,client:lib.Client).Discover(product);
                return found.Size!=null ? found : found with { Size=await Web.Size(found.Url,ct) };
            },ct);
            if (ct.IsCancellationRequested || lib!=library) return;
            if (!ExploreCatalog.CanAdd(release) || release.ExploreId!=product.Id) throw new InvalidDataException("Edition mismatch.");
            resolved=release;
            if(entry.Archive) release=release with { AsVhd=vhd };
            previewSizes=null;
            explored[product.Id]=release;
            Body.Children.Remove(loading);
            string size=release.Size is long bytes ? Library.Format(bytes) : "Size unavailable";
            string host=Web.Https(release.Url).Host;
            var build=release.BazziteBuild?.ToString("yyyy-MM-dd") ?? Catalog.Pretty(product,release.Version);
            Say(build+"    ·    "+size+(release.AsVhd ? " download" : "")+"    ·    "+host,"Ink",15,true);
            Field(release.AsVhd ? "Fixed VHD" : entry.Archive ? "Disk archive" : "ISO image",release.TargetName);
            if (entry.Archive) ArchiveNotice(release);
            var cached=File.Exists(lib.PcFile(release));
            if(cached) Say("Saved on this PC. DiscShelf can use the cached file.","GoodInk",13);
            else if(release.AsVhd && File.Exists(lib.PcFile(release with { AsVhd=false })))
                Say("DiscShelf can convert the archive already saved on this PC. The original will be kept.","GoodInk",13);
            void OpenDownloads() => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + lib.DownloadFolder + "\"") { UseShellExecute=true });
            if (cached) Link("Open PC downloads  ↗",OpenDownloads);
            if (existing!=null && cached) return;
            var confirm=release.Review is { } source ? ConfirmSource(release,source) : null;
            if (confirm==null && release.Snapshot) Say(release.Note,"WarnInk",13);
            if (confirm==null && !cached) Say("The publisher provides a "+release.Algorithm+
                (release.AsVhd ? " checksum for the original archive." : " checksum."),"Muted",13);
            var apply=TransferSettings(confirm==null);
            var notice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,3,0,0)}.Tone("WarnInk");
            Body.Children.Add(notice);
            void StartDownload(bool pcOnly)
            {
                if (library!=lib || Working) return;
                if (confirm!=null && confirm.IsChecked!=true) return;
                apply();
                _=Install([(null,release with { Accepted=confirm?.IsChecked==true })],true,pcOnly,SelectedFolder());
            }
            var pc=cached ? null : ActionButton("Download to PC only",()=>StartDownload(true),existing!=null ? "Primary" : "");
            var add=existing!=null ? null : ActionButton("Add to drive",()=>StartDownload(false),"Primary");
            void ValidateTarget()
            {
                bool accepted=confirm==null || confirm.IsChecked==true;
                if(pc!=null) pc.IsEnabled=accepted;
                if(add==null) return;
                add.IsEnabled=false;
                try
                {
                    if (SelectedFolder() is not { } path) return;
                    lib.Destination(path,release.TargetName,null);
                    if (release.TargetSize is long length) lib.CheckSpace(length);
                    notice.Text="";
                    add.IsEnabled=accepted;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                { notice.Text=e.Message; }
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
            Say(e.Message,"ErrorInk",13);
            Say("No files were changed. Retry or choose another edition.","Muted",13);
            ActionButton("Retry",()=>_=ExploreDetails(entry,product,SelectedFolder(),vhd),"Primary");
        }
        finally { if (previewSizes==operation) previewSizes=null; }
    }
}
