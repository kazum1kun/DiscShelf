using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiscShelf;

internal sealed class ExploreCard
{
    public ExploreEntry Entry { get; }
    public string EditionText { get; }
    public string Action => Entry.PublisherLink!=null ? "Visit site" : Entry.Editions.Length == 1 ? "View details" : "View editions";
    public string Arrow => Entry.PublisherLink!=null ? "\uE8A7" : "\uE72A";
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
        EditionText = entry.PublisherLink!=null ? "Publisher site only" :
            selection!=null ? ExploreEntry.Label(selection) : entry.Editions.Length + " editions";
        Status = owned == 0 ? (cached ? "Saved on PC" : "") :
            entry.Editions.Length == 1 ? "On drive" : $"{owned} of {entry.Editions.Length} on drive";
        var logo = BrandIcon.Find(entry.Icon);
        Symbol = logo?.Shape; Picture = logo?.Picture;
        var color = Palette.Logo((Color)ColorConverter.ConvertFromString("#" + (logo?.Color ?? "456584")));
        Brand = new SolidColorBrush(color);
        Tint = new SolidColorBrush(Palette.Dark && entry.Icon is "bunsen" or "aurora" or "zimaos" or "kdelinux"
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
        bool sites=collection=="Publisher sites";
        bool missing=!sites && library!=null && ExploreMissing.IsChecked==true;
        foreach (var entry in ExploreCatalog.Browse(collection))
        {
            if (category!="All" && entry.Category!=category || ExploreFamily.SelectedIndex>0 && entry.Family!=family) continue;
            if (entry.PublisherLink!=null)
            {
                if (!missing && entry.SiteMatches(ExploreSearch.Text)) cards.Add(new(entry,0,false,null));
                continue;
            }
            var match=entry.Match(ExploreSearch.Text);
            if (match==null) continue;
            int onDrive = entry.Editions.Count(p=>owned.Contains(p.Id));
            if (onDrive>0 && missing) continue;
            bool cached=library!=null && entry.Editions.Any(p=>explored.TryGetValue(p.Id,out var r) && File.Exists(library.PcFile(r)));
            var selection=entry.Editions.Length==1 || entry.IsEditionSearch(ExploreSearch.Text) ? match : null;
            cards.Add(new(entry,onDrive,cached,selection));
        }
        int editions=cards.Sum(c=>c.Entry.Editions.Length);
        int links=cards.Count(c=>c.Entry.PublisherLink!=null);
        ExploreCount.Text=$"{cards.Count} {(cards.Count==1 ? "project" : "projects")}" +
            (editions==0 ? "" : $"   ·   {editions} {(editions==1 ? "ISO" : "ISOs")}") +
            (links==0 ? "   ·   64-bit PC" : $"   ·   {links} {(links==1 ? "site" : "sites")}");
        ExploreContext.Text=collection switch
        {
            "Popular"=>ExploreCatalog.PopularSource,
            "New to Explore"=>"Added in preview 3. Cards marked “Visit site” open the publisher’s website.",
            "Publisher sites"=>"These projects open in your browser. DiscShelf does not download these images directly.",
            _=>""
        };
        ExploreContext.Visibility=Visible(ExploreContext.Text.Length>0);
        ExploreHint.Visibility=Visible(ExploreSearch.Text.Length==0);
        ExploreClear.Visibility=Visible(ExploreSearch.Text.Length>0);
        ExploreEmpty.Visibility=Visible(cards.Count==0);
        ExploreMissing.IsEnabled=library!=null && !sites;
        ExploreMissing.Visibility=Visible(!sites);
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
        if (entry.PublisherLink is { } site) { OpenWeb(site); return; }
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

    async Task ExploreDetails(ExploreEntry entry, Product product, string? folder = null)
    {
        if (Working) return;
        var lib=library;
        ShowDialog(entry.Title,595);
        Say(entry.Family+"   ·   "+entry.Category,"Muted",12,true);
        Say(entry.Summary,"ValueInk",14);
        var owned=items.Where(i=>!i.File.Trashed).ToLookup(i=>i.Product.Id);
        var picker=ExplorePicker("Edition",entry.Editions.Select(p=>ExploreEntry.Label(p) +
            (owned.Contains(p.Id) ? "    ·    On drive" : "")).ToArray(),Array.IndexOf(entry.Editions,product));
        var existing=owned[product.Id].FirstOrDefault();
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
                _=ExploreDetails(entry,entry.Editions[picker.SelectedIndex],SelectedFolder());
        };
        Link("Visit "+new Uri(product.Site).Host+"  ↗",()=>OpenWeb(product.Site));
        if (lib==null)
        {
            Say("Choose a library folder to save images to your PC or drive.","WarnInk",13);
            CancelButton();
            ActionButton("Choose folder…",()=>BrowseClick(this,new RoutedEventArgs()),"Primary");
            return;
        }
        var loading=new TextBlock{Text="Checking the publisher’s current release and checksum…",Margin=new Thickness(0,8,0,6)}.Tone("Muted");
        Body.Children.Add(loading);
        CancelButton();
        if (existing!=null)
            ActionButton("Show in library",()=>{ view="all"; ResetFilters(); Search.Text=existing.File.Name; Refresh(true); CheckPending(); });
        using var operation = new CancellationTokenSource();
        previewSizes=operation;
        var ct=operation.Token;
        try
        {
            var release=await Task.Run(async () =>
            {
                if(ExploreLookup!=null) return await ExploreLookup(product,ct);
                var found=await new Feeds(ct,client:lib.Client).Discover(product);
                return found.Size!=null ? found : found with { Size=await Web.Size(found.Url,ct) };
            },ct);
            if (ct.IsCancellationRequested || lib!=library) return;
            if (!ExploreCatalog.CanAdd(release) || release.ExploreId!=product.Id) throw new InvalidDataException("Edition mismatch.");
            previewSizes=null;
            explored[product.Id]=release;
            Body.Children.Remove(loading);
            string size=release.Size is long bytes ? Library.Format(bytes) : "Size unavailable";
            string host=Web.Https(release.Url).Host;
            Say(Catalog.Pretty(product,release.Version)+"    ·    "+size+"    ·    "+host,"Ink",15,true);
            Field("ISO image",release.Name);
            var cached=File.Exists(lib.PcFile(release));
            Say(cached ? "Saved on this PC. DiscShelf can use the cached file." : "The publisher provides a "+release.Algorithm+" checksum for this ISO.",
                cached ? "GoodInk" : "Muted",13);
            var apply=TransferSettings(true);
            var notice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,3,0,0)}.Tone("WarnInk");
            Body.Children.Add(notice);
            void StartDownload(bool pcOnly)
            {
                if (library!=lib || Working) return;
                apply();
                _=Install([(null,release)],true,pcOnly,SelectedFolder());
            }
            if (!cached) ActionButton("Download to PC only",()=>StartDownload(true), existing!=null ? "Primary" : "");
            else Link("Open PC downloads  ↗",()=>System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + lib.DownloadFolder + "\"") { UseShellExecute=true }));
            if (existing!=null) return;
            var add=ActionButton("Add to drive",()=>StartDownload(false),"Primary");
            void ValidateTarget()
            {
                add.IsEnabled=false;
                try
                {
                    if (SelectedFolder() is not { } path) return;
                    lib.Destination(path,release.Name,null);
                    if (release.Size is long length) lib.CheckSpace(length);
                    notice.Text="";
                    add.IsEnabled=true;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                { notice.Text=e.Message; }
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
            ActionButton("Retry",()=>_=ExploreDetails(entry,product,SelectedFolder()),"Primary");
        }
        finally { if (previewSizes==operation) previewSizes=null; }
    }
}
