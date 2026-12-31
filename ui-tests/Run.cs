using System.Net;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DiscShelf;

// Offline WPF exercises compiled separately from the shipped app. Every image
// and download lives in a disposable test folder. Never call Library.Default.
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var preferences=Directory.CreateDirectory(Path.GetFullPath(Path.Combine("work",$"settings-{Guid.NewGuid():N}")));
        var settings = Path.Combine(preferences.FullName,"appearance.txt");
        bool windowsDark = false;
        var w = new MainWindow(settings, () => windowsDark) { ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -16000, Left = -16000 };
        w.Loaded += async (_, _) =>
        {
            try { await w.Exercise(e.Args.Contains("--screenshots"), dark => windowsDark = dark); Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); Shutdown(1); }
            finally
            {
                File.Delete(settings);
                File.Delete(Path.Combine(preferences.FullName,"transfers.json"));
                preferences.Delete();
            }
        };
        w.Show();
    }
}

public partial class MainWindow
{
    sealed class SlowPublisher(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Requests;
        public TaskCompletionSource Respond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            await Respond.Task.WaitAsync(ct);
            return await base.SendAsync(request, ct);
        }
    }

    sealed class Fake(byte[] data) : HttpMessageHandler
    {
        public int Calls;
        public string? LastUrl;
        public List<string> Requests = [];
        public string? RejectUrl;
        public TaskCompletionSource Second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            LastUrl = req.RequestUri?.AbsoluteUri;
            Requests.Add(LastUrl!);
            if (RejectUrl != null && LastUrl == RejectUrl)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = req };
            if (++Calls == 2)
            {
                Second.SetResult();
                await Continue.Task.WaitAsync(ct);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req, Content = new ByteArrayContent(data) };
        }
    }

    public async Task Exercise(bool screenshots, Action<bool> setWindowsDark)
    {
        var work = Directory.CreateDirectory(Path.GetFullPath("work")).FullName;
        var root = Directory.CreateDirectory(Path.Combine(work, "ui-" + Guid.NewGuid().ToString("N"))).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(root, "Drive")).FullName;
        BrowserDownloads = Directory.CreateDirectory(Path.Combine(root, "WebDownloads")).FullName;
        static void Test(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException("FAIL " + title);
            Console.WriteLine("PASS " + title);
        }
        static async Task Until(Func<bool> condition)
        {
            for (int i = 0; i < 600 && !condition(); i++) await Task.Delay(25);
            if (!condition()) throw new TimeoutException("WPF action did not finish");
        }
        async Task Capture(string name, FrameworkElement? part = null)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!screenshots) return;
            var ui = part ?? (FrameworkElement)Content;
            ui.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ui.ActualWidth), (int)Math.Ceiling(ui.ActualHeight), 96,96, PixelFormats.Pbgra32);
            if (part == null) bitmap.Render(ui);
            else
            {
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                {
                    var bounds = new Rect(0,0,ui.ActualWidth,ui.ActualHeight);
                    var viewbox = new Rect((Point)VisualTreeHelper.GetOffset(ui),ui.RenderSize);
                    dc.DrawRectangle(new VisualBrush(ui) { ViewboxUnits=BrushMappingMode.Absolute, Viewbox=viewbox }, null, bounds);
                }
                bitmap.Render(drawing);
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(work, name + ".png"));
            encoder.Save(stream);
        }
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        IEnumerable<MenuItem> MenuActions() => Actions.Children.OfType<Button>().Where(b=>b.ContextMenu!=null)
            .SelectMany(b=>b.ContextMenu.Items.OfType<MenuItem>());
        Control ActionNamed(string label) => (Control?)Actions.Children.OfType<Button>().SingleOrDefault(b=>b.Content.ToString()==label)
            ?? MenuActions().Single(item=>item.Header.ToString()==label);
        void Run(string label)
        {
            var action=ActionNamed(label);
            if (!action.IsEnabled || action.Visibility!=Visibility.Visible) throw new Exception("Unavailable action: "+label);
            if (action is Button button) Click(button);
            else action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        StackPanel Preferences() => Body.Children.OfType<Border>()
            .Concat(Body.Children.OfType<Expander>().SelectMany(e=>((StackPanel)e.Content).Children.OfType<Border>()))
            .Select(b=>b.Child).OfType<StackPanel>().Single();
        ComboBox Speed() => Preferences().Children.OfType<WrapPanel>().Single().Children.OfType<ComboBox>().Single();
        CheckBox OptionBox(string label) => Preferences().Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>().Single(c=>(string)c.Content==label);
        void Toggle(CheckBox c)
        {
            c.IsChecked = !c.IsChecked;
            c.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        Expander Section() => Body.Children.OfType<Expander>().Single();
        StackPanel SectionContent() => (StackPanel)Section().Content;
        IEnumerable<TextBox> Fields() => SectionContent().Children.OfType<Border>().Select(b=>b.Child).OfType<TextBox>();
        string Summary() => string.Join(" ", Body.Children.OfType<TextBlock>().Where(t=>t.Visibility==Visibility.Visible).Select(x=>x.Text));
        string Report() => Summary()+" "+string.Join(" ", SectionContent().Children.OfType<TextBlock>().Select(t=>t.Text))
            +" "+string.Join(" ", Fields().Select(t=>t.Text));
        ComboBox FormatPicker() => Body.Children.OfType<ComboBox>().Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Image format");
        ExploreCard[] Cards()=>ExploreCards.Items.Cast<ExploreCard[]>().SelectMany(row=>row).ToArray();
        Button CardButton(string title)
        {
            ExploreCards.UpdateLayout();
            var row=ExploreCards.Items.Cast<ExploreCard[]>().Single(row=>row.Any(c=>c.Entry.Title==title));
            var index=ExploreCards.Items.IndexOf(row);
            if (ExploreCards.ItemContainerGenerator.ContainerFromIndex(index)==null)
            {
                ExploreScroll!.ScrollToVerticalOffset(index*208);
                ExploreCards.UpdateLayout();
            }
            var holder=(ContentPresenter)ExploreCards.ItemContainerGenerator.ContainerFromIndex(index);
            var cards=(ItemsControl)VisualTreeHelper.GetChild(holder,0);
            var presenter=(ContentPresenter)cards.ItemContainerGenerator.ContainerFromItem(row.Single(c=>c.Entry.Title==title));
            return (Button)VisualTreeHelper.GetChild(presenter,0);
        }
        void PickProject(string title) => Click(CardButton(title));
        async Task WindowsTheme(bool dark)
        {
            setWindowsDark(dark);
            bool handled = false;
            ThemeMessage(IntPtr.Zero, 0x001A, IntPtr.Zero, IntPtr.Zero, ref handled);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        try
        {
            // Use the actual embedded resources, including every edition that
            // shares a logo, so a missing key cannot silently ship as initials.
            var missing = Catalog.Known.Where(p => BrandIcon.Find(p.Icon) switch
            {
                { Shape: { } g } => !g.IsFrozen || g.GetArea() <= 0,
                { Picture: { } image } => !image.IsFrozen || image.PixelWidth < 16 || image.PixelHeight < 16,
                _ => true
            }).Select(p => p.Id).ToList();
            Test(missing.Count==0, $"All {Catalog.Known.Length} editions have usable embedded logos" +
                (missing.Count==0 ? "" : " (missing " + string.Join(", ", missing) + ")"));
            var custom = new Row(new DiskFile(Path.Combine(folder, "custom.iso"), "Other", "custom.iso", 1, DateTime.UtcNow));
            Test(custom.Monogram=="ISO" && custom.Picture==null && custom.Symbol==null,
                "Unknown media keeps a neutral fallback");
            Test(AutoTheme.IsChecked == true && !Palette.Dark && !File.Exists(appearanceFile),
                "First launch follows Windows without writing a setting");
            File.WriteAllText(appearanceFile, "invalid");
            Test(LoadAppearance(appearanceFile) == Appearance.Auto, "Invalid preference falls back to Auto");
            Click(About);
            var aboutHeader = Body.Children.OfType<DockPanel>().Single();
            var aboutText = aboutHeader.Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>().Select(t=>t.Text).ToArray();
            Test(DialogTitle.Text=="About DiscShelf" && aboutHeader.Children.OfType<Image>().Single().Source!=null &&
                aboutText.Contains("Version "+Web.AppVersion) && Web.AppVersion!="1.0.0" && aboutText.Contains("By Xuanli Lin") &&
                Web.Http.DefaultRequestHeaders.UserAgent.ToString().Contains("DiscShelf/"+Web.AppVersion) &&
                Summary().Contains("Acknowledgements"), "About uses the embedded app icon, current build, author and credits");
            Test(Body.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Count()==2 &&
                Web.Https(ProjectUrl).Host=="kaze.moe" && Web.Https(AuthorUrl).Host=="github.com" && !Section().IsExpanded &&
                Fields().Any(t=>t.Text.Contains("SharpZipLib Contributors")) && Fields().Any(t=>t.Text.Contains("CC0 1.0")),
                "About includes project and GitHub links plus offline licenses without a connected drive");
            await Capture("aboutLight170", Dialog);
            Run("Close");
            Test(Shade.Visibility==Visibility.Collapsed && Shell.IsEnabled, "Close About returns to the current view");
            {
                var cachePath=Path.Combine(root,"offline-catalog.json");
                catalogStore=new DefinitionStore(cachePath);
                var examplePath=Path.Combine(root,"example.json");
                using var source=typeof(App).Assembly.GetManifestResourceStream("DiscShelf.Example.json")!;
                using var reader=new StreamReader(source);
                string json=reader.ReadToEnd().Trim().Replace("\r\n","\n");
                File.WriteAllText(examplePath,json);
                Click(About);
                Run("Distro catalog…");
                Test(Summary().Contains("Built-in catalog") && !Actions.Children.OfType<Button>().Single(b=>(string)b.Content=="Preview").IsEnabled,
                    "Catalog management works offline without a drive or URL");
                await Capture("catalog112",Dialog);
                await PreviewCatalog(examplePath,true);
                Test(!Section().IsExpanded && Report().Contains("openbsd.org") && Summary().Contains("2 added") &&
                    Catalog.Active==null && !File.Exists(cachePath),"Preview catalog publishers before activating new matches");
                await Capture("catalog-review112",Dialog);
                Run("Apply catalog");
                Click(navigation["explore"].button);
                ExploreSearch.Text="OpenBSD";
                Test(Cards().Single(c=>c.Entry.Title=="OpenBSD") is {Initials:"OP",Entry.LocalOnly:false} && Catalog.Active?.Revision==1 &&
                    File.Exists(cachePath),"Show custom definitions and fallback artwork immediately in Explore");
                Click(CatalogSettings);
                Test(DialogTitle.Text=="Distro catalog" && Report().Contains("OpenBSD") && Report().Contains("debian.org"),
                    "The Explore gear shows the installed catalog and the hosts used for releases");
                Dismiss();
                await Capture("catalog-project112");
                ExploreSearch.Clear();
                var customFile=new DiskFile(Path.Combine(root,"install79.iso"),"Linux","install79.iso",3,DateTime.UtcNow);
                var matchPreview=new ImportMatch(customFile,false);
                Test(matchPreview.Title.Text.Contains("OpenBSD") && matchPreview.Distro.Items.Contains("OpenBSD"),
                    "The local image picker uses added editions for detection and manual selection");

                using var publisher=ECDsa.Create(ECCurve.NamedCurves.nistP256);
                byte[] SignedCatalog(int revision, string? payload=null)
                {
                    var body=(payload ?? json).Replace("\"revision\": "+(payload==null ? 1 : FullCatalog.Bundled.Set.Revision),"\"revision\": "+revision);
                    var signature=publisher.SignData(System.Text.Encoding.UTF8.GetBytes(body),HashAlgorithmName.SHA256);
                    return System.Text.Encoding.UTF8.GetBytes("{\"publicKey\":\""+Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo())+
                        "\",\"signature\":\""+Convert.ToBase64String(signature)+"\",\"catalog\":"+body+"}");
                }
                const string catalogAddress="https://github.com/example/defs/blob/main/releases.json";
                using var first=new HttpClient(new Fake(SignedCatalog(1)));
                catalogStore=new(cachePath,first);
                await PreviewCatalog(catalogAddress,false);
                Test(DialogTitle.Text=="Review distro catalog" && Body.Children.OfType<Border>().Any(),
                    "Review the fingerprint on first connection even for identical local definitions");
                Run("Connect");
                var refresh=new Fake(SignedCatalog(2));
                using var http=new HttpClient(refresh);
                catalogStore=new(cachePath,http);
                LoadDefinitions();
                CatalogDialog();
                var background=CheckDefinitions();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Test(refresh.Calls==1 && Catalog.Active?.Revision==1 && !background.IsCompleted,
                    "Background checks defer catalog changes while a review is open");
                Dismiss();
                await background;
                Test(DialogTitle.Text=="Catalog update available" && Catalog.Active?.Revision==1 && Store.Load()?.Set.Revision==1 &&
                    refresh.LastUrl=="https://raw.githubusercontent.com/example/defs/main/releases.json",
                    "A signed update prompts before changing the running or cached catalog");
                Run("Later");
                LoadDefinitions();
                Test(Shade.Visibility==Visibility.Collapsed && Catalog.Active?.Revision==1 && Store.Load()?.Set.Revision==1,
                    "Deferring an update leaves the previous catalog active offline");
                refresh.Continue.SetResult();
                await PreviewCatalog(catalogAddress,false);
                Test(DialogTitle.Text=="Catalog update available" && Catalog.Active?.Revision==1 && !Section().IsExpanded,
                    "Check now offers the same update after Later");
                Run("Update catalog");
                Test(Catalog.Active?.Revision==2 && Store.Load()?.Set.Revision==2,
                    "Explicit approval activates the new revision and saves it for a restart");
                var fullJson=FullCatalog.EmbeddedJson().Trim().Replace("\r\n","\n")
                    .Replace("https://cdimage.debian.org/debian-cd/current/amd64/iso-cd/","https://updates.example.org/debian/");
                using var full=new HttpClient(new Fake(SignedCatalog(3,fullJson)));
                catalogStore=new(cachePath,full);
                await CheckDefinitions();
                Test(DialogTitle.Text=="Catalog update available" && Summary().Contains("Removed definitions") &&
                    Report().Contains("updates.example.org") && Report().Contains("OpenBSD") && Store.Load()?.Set.Revision==2,
                    "Review new publishers and removed editions before switching to a complete catalog");
                await Capture("catalog-update113",Dialog);
                Run("Update catalog");
                LoadDefinitions();
                Test(Catalog.Active is { Full:true,Revision:3 } && Cards().Length==514 &&
                    ExploreCatalog.IsoEdition("debian")!.Sources["manifest"].Contains("updates.example.org"),
                    "Reopen a reviewed full catalog with its changed release source offline");
                using var bad=new HttpClient(new Fake("broken"u8.ToArray()));
                catalogStore=new(cachePath,bad);
                await CheckDefinitions();
                Test(Catalog.Active?.Revision==3 && Store.Load()?.Set.Revision==3 && catalogStatus.Contains("refresh"),
                    "Keep the active cache after a bad startup response");
                CatalogDialog();
                Click(Body.Children.OfType<Button>().Single(b=>(string)b.Content=="Use built-in catalog…"));
                Run("Use built-in");
                Test(Catalog.Active==null && !File.Exists(cachePath) && Cards().Length==514,
                    "Remove a subscription and restore all bundled cards without restarting");
                File.WriteAllText(cachePath,"corrupt");
                LoadDefinitions();
                Test(Catalog.Active==null && Catalog.Known.Length==821 && !ExploreCatalog.IsoEdition("debian")!.Sources["manifest"].Contains("updates.example.org") &&
                    catalogStatus.Contains("couldn’t be loaded"), "Corrupt cache falls back to the embedded JSON and its original sources");
                File.Delete(cachePath);
                LoadDefinitions();
                Click(navigation["all"].button);
                catalogStore=null;
            }
            Test(Estimate(new("Copy", 50, 170, 2))=="ETA 1m 00s" && Estimate(new("Copy",1,3723,1))=="ETA 1h 02m" &&
                Estimate(new("Copy",1,2,5))=="ETA 1s" && Estimate(new("Copy",1,90001,1))=="ETA 1d 01h",
                "ETA rounds short steps up and formats seconds, minutes, hours and days");
            Test(Estimate(null)=="" && Estimate(new("Download", 1,null,100))=="" && Estimate(new("Copy",0,100,0))=="" &&
                Estimate(new("Copy",50,100,0))=="" && Estimate(new("Verify",100,100,50))=="" &&
                Estimate(new("Verify",10,100,double.NaN))=="", "No ETA for unknown sizes, invalid speed or completed steps");
            if (screenshots)
            {
                // Illustrative library for the guide. No files are opened, downloaded or written.
                library = new Library(folder);
                Row Example(string name, double gib, string version, string group="Linux")
                {
                    var file = new DiskFile(Path.Combine(folder, group, name), group, name,
                        (long)(gib * 1073741824), DateTime.UtcNow);
                    if(file.Product.Bazzite)
                    {
                        var stable=new Row(file with { BazziteBuild=new DateTimeOffset(2026,5,15,7,44,53,TimeSpan.Zero) });
                        stable.Set(new Release(version,name,"https://example.com/"+name,new string('0',64),Size:8075264000)
                            { BazziteBuild=new DateTimeOffset(2026,12,29,20,40,55,TimeSpan.Zero) });
                        return stable;
                    }
                    var demo = new Row(file);
                    if (demo.Product.Check)
                        demo.Set(new Release(version, name, "https://example.com/" + name, new string('0',64)));
                    return demo;
                }
                items = [
                    Example("AlmaLinux-10.2-x86_64-dvd.iso",9.41,"10.3"),
                    Example("alpine-extended-3.24.1-x86_64.iso",1.36,"3.24.1"),
                    Example("archlinux-2026.09.01-x86_64.iso",1.50,"2026.12.01"),
                    Example("artix-community-qt-openrc-20260821-x86_64.iso",4.06,"20260821"),
                    Example("bazzite-stable-live-amd64.iso",7,"Stable"),
                    Example("cachyos-desktop-linux-260809.iso",2.97,"261123"),
                    Example("elementaryos-8.1-stable-amd64.20260219.iso",3.11,"8.1-20260219"),
                    Example("EndeavourOS_Titan-Nova-2026.08.15.iso",3.63,"2026.08.15"),
                    Example("Fedora-KDE-Desktop-Live-44-1.7.x86_64.iso",3.14,"45-1.4"),
                    Example("linuxmint-22.3-cinnamon-64bit.iso",2.88,"22.3"),
                    Example("gparted-live-1.7.0-8-amd64.iso",0.58,"1.7.0-8","Utilities"),
                    Example("Win11_25H2_English_x64.iso",7.1,"25H2","Windows")
                ];
                BuildNav(); Controls(); Ready(); Refresh();
                DriveName.Text="iodd (K:)"; Space.Text="148.2 of 232.9 GiB free";
                DriveDot.Fill=Paint("#6CE2C5");
                Used.Width = Capacity.ActualWidth * .364;
                LightTheme.IsChecked=true;
                await Capture("light13");
                DarkTheme.IsChecked=true;
                await Capture("dark13");
                Click(About);
                await Capture("about170",Dialog);
                Dismiss();
                BeginTransfer();
                var simulated = Progress("1 of 3    ·    archlinux-2026.12.01-x86_64.iso");
                simulated.Report(new Meter("Downloading to PC",536870912,1610612736,12582912));
                await Capture("eta170",ProgressCard);
                Test(Eta.IsVisible && Eta.Text=="ETA 1m 26s" && Rate.Text.Contains("12 MiB/s"), "Transfer bar pairs speed with a step ETA");
                Click(PauseTransfer);
                Test(!Eta.IsVisible && Rate.Text.Contains("Paused"),"Pause hides the estimate");
                Click(PauseTransfer);
                Test(Eta.Text=="ETA 1m 26s", "Resuming restores the active-time estimate");
                simulated.Report(new Meter("Copying",0,1610612736,0));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Test(!Eta.IsVisible, "A new step clears the previous download estimate");
                EndTransfer();
                DriveName.Text="iodd (K:)"; Space.Text="148.2 of 232.9 GiB free";
                Used.Width = Capacity.ActualWidth * .364;
                Click(navigation["explore"].button);
                await Capture("explore-dark");
                var previousWidth=Width;
                Width=1080;
                await Capture("explore-compact");
                Width=previousWidth;
                ExploreCollection.SelectedItem="New to Explore";
                await Capture("explore-new");
                ExploreCollection.SelectedItem="Fixed VHDs";
                await Capture("explore-fixed");
                ExploreCollection.SelectedItem="Popular";
                await Capture("explore-popular");
                ExploreScroll!.ScrollToVerticalOffset(11*208);
                await Capture("explore-discover");
                ExploreScroll!.ScrollToTop();
                ExploreCollection.SelectedIndex=0;
                ExploreFamily.SelectedItem="Ubuntu";
                await Capture("explore-family");
                ExploreResetClick(this,new RoutedEventArgs());
                LightTheme.IsChecked=true;
                await Capture("explore-light");
                DarkTheme.IsChecked=true;
                inventory = new Inventory([], [@"K:\Utilities"], 0);
                const string rescueName="systemrescue-13.04-amd64.iso";
                var rescue=new Row(new DiskFile(Path.Combine(@"K:\Utilities",rescueName),"Utilities",rescueName,
                    (long)(1.35*1073741824),DateTime.UtcNow));
                items.Add(rescue);
                var found=new Release("13.04",rescueName,"https://fastly-cdn.system-rescue.org/"+rescueName,
                    new string('a',64),Size:rescue.File.Length){ ExploreId=rescue.Product.Id };
                var rescueEntry=ExploreCatalog.Entries.Single(e=>e.Title=="SystemRescue");
                await ExploreDetails(rescueEntry,rescue.Product,resolved:found);
                Test(Summary().Contains("Up to date") && Summary().Split("13.04").Length==2 &&
                    !Summary().Contains("system-rescue.org") && Report().Contains("system-rescue.org") &&
                    !Body.Children.OfType<ComboBox>().Any() && !Section().IsExpanded &&
                    ActionNamed("Show in library").IsEnabled,"SystemRescue shows one version, its location and a single primary action");
                await Capture("systemrescue-current",Dialog);
                Dismiss();
                items.Remove(rescue);
                const string oldRescueName="systemrescue-13.03-amd64.iso";
                var oldRescue=new Row(new DiskFile(Path.Combine(@"K:\Utilities",oldRescueName),"Utilities",oldRescueName,
                    rescue.File.Length,DateTime.UtcNow));
                oldRescue.Set(found);
                ReviewUpdates([oldRescue]);
                Test(Summary().Contains("13.03  →  13.04") && Summary().Contains("1.35 GiB") &&
                    !Section().IsExpanded && ActionNamed("Update").IsEnabled,"Updates show both versions and the size together");
                await Capture("systemrescue-update",Dialog);
                Dismiss();
                Click(ExploreTabs.Children.OfType<Button>().Single(b=>(string)b.Content=="Recovery"));
                await Capture("recovery170");
                ExploreSearch.Text="MemTest86 VHD";
                PickProject("MemTest86");
                await Capture("memtest14");
                Dismiss();
                ExploreResetClick(this,new RoutedEventArgs());
                Click(navigation["all"].button);
                const string demoName = "en-us_windows_11_consumer_editions_version_26h2_updated_dec_2026_x64_dvd_9a9c5aa2.iso";
                var winDemo = new Release("26H2.202612", demoName,
                    WindowsMirror.DownloadUrl("MVS_Dec_2026_26300.10251_x64_SVFSFX",demoName), new string('a',64), Size:9564626944)
                    { Windows=new("https://massgrave.dev/windows_11_links","https://zerofs.link/f/example/","https://files.rg-adguard.net/") };
                const string serverName = "en-us_windows_server_2025_updated_dec_2026_x64_dvd_fb0e1986.iso";
                var serverDemo = winDemo with { Version="2025.202612", Name=serverName, Size=8711145472,
                    Url=WindowsMirror.DownloadUrl("MVS_Dec_2026_SRV_2025_26100.34034_SVFSFX",serverName) };
                var sampleFeeds = new Feeds(CancellationToken.None);
                items=[];
                foreach (string name in new[]{
                    "en_windows_7_ultimate_with_sp1_x64_dvd_u_677332.iso",
                    "en_windows_8.1_with_update_x64_dvd_6051480.iso",
                    "en_windows_vista_sp2_x64_dvd_342267.iso",
                    "en_windows_xp_professional_with_service_pack_3_x86_cd_vl_x14-73974.iso",
                    "en-us_windows_11_consumer_editions_version_25h2_updated_march_2026_x64_dvd_a1cf6c36.iso",
                    "en-us_windows_11_consumer_editions_version_25h2_updated_nov_2025_x64_dvd_4ace2901.iso",
                    "en-us_windows_server_2025_updated_march_2026_x64_dvd_8e06425a.iso"})
                {
                    var product=Catalog.Identify(name);
                    var latest = product.Id switch { "w11"=>winDemo, "server"=>serverDemo, _=>await sampleFeeds.Check(product,name) };
                    var sample = new Row(new DiskFile(Path.Combine(folder,"Windows",name),"Windows",name,
                        product.Id switch { "w11"=>name.Contains("march")?8471603200:7826257920, "server"=>8271443968, _=>latest.Size!.Value },DateTime.UtcNow));
                    sample.Set(latest); items.Add(sample);
                }
                view="d:Windows"; BuildNav(); Refresh(true);
                await Capture("windows15");
                var demoWinRow=items.Single(r=>r.File.Name.Contains("11_consumer") && r.File.Name.Contains("march"));
                ReviewWindows(demoWinRow);
                // The guide uses the sample drive rather than the local test folder.
                Body.Children.OfType<TextBlock>().Single(t=>t.Text==demoWinRow.File.DirectoryName).Text=@"K:\Windows";
                await Capture("winDownload15"); Dismiss(); view="all";
                var sampleArch = Example("archlinux-2026.09.01-x86_64.iso",1.50,"2026.12.01");
                sampleArch.Set(sampleArch.Remote! with { Name="archlinux-2026.12.01-x86_64.iso", Size=1610612736 });
                items.Add(sampleArch); BuildNav(); Refresh();
                Click(Batch);
                // Use the example iodd capacity from the sidebar in the guide.
                var estimate = SectionContent().Children.OfType<TextBlock>().Single(t=>t.Text.Contains(" free on "));
                estimate.Text = estimate.Text[..estimate.Text.LastIndexOf("    ·    ",StringComparison.Ordinal)] +
                    "    ·    148.2 GiB free on K:";
                await Capture("winBatch152", Dialog);
                Dismiss();
                var originalHeight = Height;
                Height = 1100;
                items = [
                    Example("backbox-9-desktop-amd64.iso",4.2,"9"),
                    Example("bazzite-nvidia-open-stable-live-amd64.iso",7.67,"Stable"),
                    Example("cachyos-desktop-linux-260809.iso",2.97,"261123"),
                    Example("debian-13.1.0-amd64-netinst.iso",0.76,"13.1.0"),
                    Example("Fedora-KDE-Desktop-Live-44-1.7.x86_64.iso",3.14,"45-1.4"),
                    Example("gentoo-livegui-amd64-20260906T170102Z.iso",4.43,"20261220.170102"),
                    Example("gparted-live-1.8.1-6-amd64.iso",0.6,"1.8.1-6","Utilities"),
                    Example("grml-full-2026.09-amd64.iso",1.1,"2026.12","Utilities"),
                    Example("MacriumRescue._10_0_8843.iso",0.99,"","Utilities"),
                    Example("memtest86-11.7.iso",0.25,"12.0.1010","Utilities"),
                    Example("MX-25.2_Xfce_ahs_x64.iso",2.99,"25.4"),
                    Example("systemrescue-13.02-amd64.iso",1.2,"13.02","Utilities")
                ];
                BuildNav(); Refresh();
                Test(items.All(r => r.Monogram=="" && (r.Picture!=null || r.Symbol!=null)),
                    "Representative filenames render artwork instead of initials");
                await Capture("logosDark");
                LightTheme.IsChecked=true;
                await Capture("logosLight");
                Height = originalHeight;
                AutoTheme.IsChecked=true;
            }
            var bytes = new byte[6 * 1024 * 1024];
            System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(bytes, 32769);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var arch = new Release("2026.12.01", "archlinux-2026.12.01-x86_64.iso", "https://example.com/arch.iso", sha, Size:bytes.Length);
            var alpine = new Release("3.24.0", "alpine-virt-3.24.0-x86_64.iso", "https://example.com/alpine.iso", sha, Size:bytes.Length);
            var fake = new Fake(bytes);
            using var client = new HttpClient(fake);
            File.WriteAllText(Path.Combine(folder,"archlinux-2025.01.01-x86_64.iso"), "old arch");
            File.WriteAllText(Path.Combine(folder,"alpine-virt-3.22.0-x86_64.iso"), "old alpine");
            library = new Library(folder) { Client=client, DownloadFolder=Path.Combine(root,"Cache") };
            inventory = library.Scan();
            items = inventory.Images.Select(f=>new Row(f)).OrderBy(x=>x.Product.Id=="arch"?0:1).ToList();
            items[0].Set(arch); items[1].Set(alpine);
            BuildNav(); ShowDrive(); Refresh(); Controls(); Ready();
            var lightInk=items[0].Ink;
            DarkTheme.IsChecked=true;
            await WindowsTheme(false);
            Test(Palette.Dark && LoadAppearance(appearanceFile)==Appearance.Dark && Search.Foreground==Palette.Get("Ink")
                && CanvasRoot.Background==Palette.Get("Canvas") && items[0].Ink!=lightInk && items[0].Ink==Palette.Get("InfoInk"),
                "Dark choice saved and applied to search, library and status despite light Windows theme");
            Search.Text = "arch";
            Test(visible.Count == 1 && visible[0].Product.Id == "arch", "Search filters the themed library");
            LightTheme.IsChecked=true;
            await WindowsTheme(true);
            Test(!Palette.Dark && LoadAppearance(appearanceFile)==Appearance.Light && Check.Background==Palette.Get("Teal")
                && items[0].Ink.Color==lightInk.Color && Search.Text=="arch" && visible.Count==1,
                "Light choice saved, overrides Windows and restores colors without resetting search");
            Search.Clear();
            AutoTheme.IsChecked=true;
            Test(Palette.Dark && LoadAppearance(appearanceFile)==Appearance.Auto,"Auto picks up current Windows setting");
            const string interrupted = "The response ended prematurely, with at least 1698873362 additional bytes expected. (ResponseEnded)";
            var reportFolder = Directory.CreateDirectory(Path.Combine(root,"Reports")).FullName;
            ShowReport(5, [(arch, arch.Name)], [("Bazzite", interrupted)], new(VerifyCopy:false), reportFolder, stopped:true);
            await Capture("report162", Dialog);
            Test(DialogTitle.Text=="Updates stopped" && Summary().Contains("Installed 1 of 5") &&
                Summary().Contains("Bazzite") && Summary().Contains("interrupted") && Summary().Contains("Drive verification skipped")
                && !Summary().Contains("1698873362") && !Section().IsExpanded && Fields().All(t=>!t.IsVisible),
                "Stopped report shows outcome, next step and skipped verification without diagnostics");
            var toggle = (System.Windows.Controls.Primitives.ToggleButton)Section().Template.FindName("Toggle", Section());
            toggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
            await Capture("report-details162", Dialog);
            Test(Section().IsExpanded && Fields().All(t=>t.IsVisible && t.IsReadOnly) && Fields().Any(t=>t.Text==arch.Name)
                && Fields().Any(t=>t.Text==interrupted) && Report().Contains("Publisher checksum verified")
                && SectionContent().Children.OfType<Button>().Single().IsVisible, "Expanded report restores copyable errors, files, checks and PC downloads");
            toggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, false);
            Test(!Section().IsExpanded && toggle.Focusable, "Detail toggle supports keyboard focus and collapse");
            var originalSize = new Size(Width,Height);
            Width=MinWidth;
            Height=MinHeight;
            await WindowsTheme(false);
            await Capture("report-light162",Dialog);
            Test(!Palette.Dark && toggle.Foreground==Palette.Get("Teal") && BodyScroll.ScrollableHeight==0,
                "Compact report fits at the minimum window size and follows the light theme");
            ShowReport(20, Enumerable.Range(1,19).Select(i => (arch, $"example-build-{i}.iso")).ToList(),
                [("Bazzite", interrupted)], new(), reportFolder, stopped:true);
            Section().IsExpanded=true;
            await Capture("report-small162", Dialog);
            Test(BodyScroll.ScrollableHeight>0 && Actions.IsVisible && Actions.TranslatePoint(new Point(0,Actions.ActualHeight),Dialog).Y<=Dialog.ActualHeight,
                "Expanded details scroll without moving Done off the smallest window");
            BodyScroll.ScrollToEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(BodyScroll.VerticalOffset>0,"Long reports scroll to the final details");
            Dismiss();
            Width=originalSize.Width;
            Height=originalSize.Height;
            await WindowsTheme(true);
            ShowReport(2, [], [("Arch", "Drive unavailable.")], new(), reportFolder, stopped:true, driveFault:true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(BodyScroll.VerticalOffset==0,"Each new prompt starts at the top");
            Test(Summary().Contains("Reconnect") && !Section().IsExpanded && Report().Contains("Drive unavailable.") &&
                !Report().Contains("verified"), "Disconnect recovery stays visible without reporting unperformed checks");
            Dismiss();
            ShowReport(2, [], [("Linux", "Checksum mismatch."), ("Windows", "Other error.")], new(), reportFolder);
            Test(Summary().Contains("Checksum mismatch.") && Summary().Contains("1 more") && !Summary().Contains("Other error.")
                && Report().Contains("Other error."), "Multiple errors are preserved and integrity failures stay distinct");
            Dismiss();
            ShowReport(1, [], [], new(), reportFolder, stopped:true);
            Test(DialogTitle.Text=="Transfer canceled" && !Body.Children.OfType<Expander>().Any() && Summary().Contains("No image"),
                "Cancellation before the first item has no empty detail section");
            Dismiss();
            Alert("Check failed",interrupted);
            Test(!Section().IsExpanded && Summary().Contains("interrupted") && !Summary().Contains("1698873362") &&
                Fields().Single().Text==interrupted, "Alerts keep the raw error available without showing it up front");
            Dismiss();
            Details(items[0]);
            await Capture("details162", Dialog);
            Test(!Section().IsExpanded && Fields().Any(t=>t.Text==sha) && !Summary().Contains(sha), "Image details keep long hashes off the initial view");
            Dismiss();
            ConfirmRemove([items[0]]);
            await Capture("delete13");
            Test(Actions.Children.OfType<Button>().Any(b => b.Background==Palette.Get("DangerBg")),
                "Delete confirmation uses a distinct action color");
            ConfirmRemove(items.Select(r=>new Row(r.File with {Trashed=true})).ToList());
            Test(Summary().Contains("can’t be undone") && Body.Children.OfType<ScrollViewer>().Single().IsVisible,
                "Permanent deletion keeps the full selection and irreversible warning visible");
            Dismiss();
            ReviewUpdates([items[0]]);
            await Capture("single162", Dialog);
            Test(!Section().IsExpanded && Fields().Any(t=>t.Text==arch.Name) && Summary().Contains(items[0].Latest),
                "Review shows the version change with full release data available on demand");
            var backup = SectionContent().Children.OfType<CheckBox>().Single();
            Test(!Speed().IsVisible && !backup.IsVisible,"Single update hides transfer controls and backup under Advanced options");
            Section().IsExpanded=true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(!Summary().Contains("permanently") && backup.IsChecked==true, "Safe backup selection avoids a redundant warning");
            Toggle(backup);
            Test(Summary().Contains("permanently"),"Declining a backup exposes the permanent deletion warning");
            Toggle(backup);
            Test((string)Speed().SelectedItem == "Unlimited" && OptionBox("Verify download").IsChecked==true &&
                OptionBox("Verify drive copy").IsChecked==true,"Unlimited by default with both verification options enabled");
            var speedLabel = ((WrapPanel)Speed().Parent).Children.OfType<TextBlock>().Single(t=>t.Text=="Drive speed");
            Speed().SelectedItem = "12 MiB/s";
            await WindowsTheme(false);
            Test(!Palette.Dark && Dialog.Background==Palette.Get("Surface") && Speed().Foreground==Palette.Get("Ink")
                && (string)Speed().SelectedItem=="12 MiB/s", "Auto follows a Windows change in an open dialog and keeps selections");
            Test(speedLabel.IsVisible && speedLabel.Foreground==Palette.Get("Ink"), "Drive speed uses the light theme in Advanced options");
            await Capture("settings-light", (FrameworkElement)Preferences().Parent);
            Speed().SelectedItem = "Unlimited";
            await WindowsTheme(true);
            Test(Palette.Dark && OptionBox("Verify download").Foreground==Palette.Get("Ink") &&
                ((Border)Preferences().Parent).Background==Palette.Get("Panel"), "Dark dialog, checkboxes and transfer card");
            Test(speedLabel.IsVisible && speedLabel.Foreground==Palette.Get("Ink"), "Drive speed follows a switch to dark mode in Advanced options");
            await Capture("settings13", (FrameworkElement)Preferences().Parent);
            Toggle(OptionBox("Verify download")); Toggle(OptionBox("Verify drive copy"));
            await Capture("skip13");
            Dismiss();
            Test(transferOptions == new TransferOptions(), "Dismissing a dialog does not silently change the settings");
            Click(TransferDefaults);
            await Capture("transfer-defaults",Dialog);
            Speed().SelectedItem="12 MiB/s";
            Run("Save");
            Test(LoadTransfers(TransferFile)==new TransferOptions(12) && library.Options==transferOptions,
                "Save global transfer defaults for the next window and the open library");
            ReviewUpdates(items);
            // Leave time to pause the small simulated copy even on a fast SSD.
            Speed().SelectedItem="12 MiB/s";
            Toggle(Body.Children.OfType<CheckBox>().Single(c=>c.Content.ToString()!.StartsWith("Keep previous")));
            await Capture("review13");
            Run("Update 2");
            await fake.Second.Task.WaitAsync(TimeSpan.FromSeconds(12));
            Test(Working && visible.Count==2 && items.Any(i=>i.File.Name==arch.Name && i.State==Mode.Current && i.LastDigest==sha)
                && items.Count(i=>i.File.Trashed)==1 && navigation["updates"].count.Text=="1" && navigation["trash"].count.Text=="1" &&
                BulkRows().Count==1,"First result, update count and Trash refreshed before second download");
            fake.Continue.SetResult();
            await Until(()=>Job.Text.StartsWith("Copying") && Bar.Value>0);
            Click(PauseTransfer);
            await Task.Delay(150);
            double held=Bar.Value;
            LightTheme.IsChecked=true;
            await Capture("pausedLight13");
            DarkTheme.IsChecked=true;
            await Capture("paused13");
            await Capture("bar13", ProgressCard);
            Test(Palette.Dark && Bar.Foreground==Palette.Get("Teal") && Bar.Value==held && library.Pause.Paused,
                "Switching themes mid-transfer leaves pause and progress intact");
            await Task.Delay(330);
            Test(PauseLabel.Text=="Resume" && Rate.Text.Contains("Paused") && Bar.Value==held && Working, "Pause holds the live transfer");
            Click(PauseTransfer);
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(items.Count(r=>!r.File.Trashed && r.State==Mode.Current && r.LastDigest==sha)==2 &&
                items.Count(r=>r.File.Trashed)==2 && Report().Contains("Drive copy verified"),"Resume completes batch and preserves verified state");
            Test(library.Client == client && library.DownloadFolder == Path.Combine(root,"Cache"), "Post-batch scan retains the active library session");
            Dismiss();
            await Verify(items.Single(i=>i.File.Name==arch.Name));
            Test(DialogTitle.Text=="Checksum matches" && Summary().Contains(arch.Name) && !Section().IsExpanded
                && Fields().Count(t=>t.Text==sha)==2, "Verification identifies the file and keeps both checksum values accessible");
            Dismiss();
            var newer = arch with {Name="archlinux-2027.01.01-x86_64.iso", Version="2027.01.01", Url="https://example.com/other.iso", Hash=new string('0',64)};
            var row=items.Single(i=>i.File.Name==arch.Name);
            row.Set(newer); Refresh();
            ReviewUpdates([row]);
            Test((string)Speed().SelectedItem=="12 MiB/s","Saved speed survives a rescan");
            Speed().SelectedItem="Unlimited";
            Toggle(OptionBox("Verify download")); Toggle(OptionBox("Verify drive copy"));
            Run("Download to PC only");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(row.ListDetail.StartsWith("On PC") && row.File.Name==arch.Name && Summary().Contains("Download verification skipped")
                && !Report().Contains("Drive copy verified"),"PC-only list label, no false verification");
            Dismiss(); ReviewUpdates([row]);
            Test((string)Speed().SelectedItem=="12 MiB/s" && OptionBox("Verify download").IsChecked==true &&
                library.Options==new TransferOptions(12), "A one-time override leaves global settings unchanged");
            Dismiss(); Click(TransferDefaults);
            Speed().SelectedItem="Unlimited";
            Toggle(OptionBox("Verify download")); Toggle(OptionBox("Verify drive copy"));
            Run("Save");
            ReviewUpdates([row]);
            Test(!Section().IsExpanded && Summary().Contains("verification are off"),"Verification warning stays visible outside Advanced options");
            Test((string)Speed().SelectedItem=="Unlimited" && OptionBox("Verify download").IsChecked==false &&
                OptionBox("Verify drive copy").IsChecked==false, "Explicit settings apply to every transfer");
            Run("Update");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(items.Any(i=>i.File.Name==newer.Name && i.LastDigest==null && i.State==Mode.Current) &&
                Summary().Contains("Download and drive verification skipped") &&
                !Report().Contains("verified") && fake.Calls==3,"Unlimited update uses cache and reports both skipped checks");
            Dismiss();
            var local=Path.Combine(root,"sample.img");
            File.WriteAllBytes(local,bytes);
            ReviewFile(null,local);
            await Capture("local13");
            var checksum = SectionContent().Children.OfType<TextBox>().Single();
            Test(!checksum.IsVisible && !Section().IsExpanded && !Body.Children.OfType<ImportMatch>().Any(),
                "Non-ISO imports keep their compact settings without ISO options");
            checksum.Text="wrong";
            Run("Copy to library");
            Test(Section().IsExpanded && Summary().Contains("64 or 128") && !Working,
                "Invalid checksum reopens the field without starting a copy");
            checksum.Clear();
            Section().IsExpanded=false;
            Test(DialogTitle.Text=="Add local image" && OptionBox("Verify drive copy").IsChecked==false &&
                (string)Speed().SelectedItem=="Unlimited","Copy settings also in the Add local image dialog");
            Speed().SelectedItem="6 MiB/s";
            Run("Copy to library");
            await Until(()=>Working && Bar.Value>0 && Job.Text.StartsWith("Copying"));
            Test(Eta.IsVisible && Eta.Text.StartsWith("ETA "), "Show ETA for an active local copy");
            Click(PauseTransfer);
            Test(Eta.Visibility==Visibility.Collapsed, "Paused local copy clears the estimate");
            Click(Stop);
            Test(Eta.Text=="", "Cancellation leaves no stale estimate");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(!File.Exists(Path.Combine(folder,"sample.img")) && !items.Any(r=>r.File.Partial) &&
                !library.Pause.Paused && DialogTitle.Text=="Copy not completed","Cancel while paused cleans temporary copy");
            Dismiss();
            {
                var testFolder = Directory.CreateDirectory(Path.Combine(root, "ISO match")).FullName;
                using var publisher = new HttpClient(new MemTestFixture());
                library = new Library(testFolder, () => "match-test") { Client=publisher, DownloadFolder=Path.Combine(root, "MatchPC") };
                transferOptions = new TransferOptions(0);
                items = [];
                inventory = new Inventory([], [@"E:\Linux"], 0); // Display only, no writes.
                ImportMatch Preview() => Body.Children.OfType<ImportMatch>().Single();
                var named = Path.Combine(root, "linuxmint-22.2-cinnamon-64bit.iso");
                var unnamedIso = Path.Combine(root, "my-installer.ISO");
                File.WriteAllBytes(named, bytes);
                File.WriteAllBytes(unnamedIso, bytes);
                DarkTheme.IsChecked = true;
                ReviewFile(null, named);
                var match = Preview();
                Test(match.Title.Text.Contains("Linux Mint") && match.Title.Text.Contains("Cinnamon") &&
                    match.Source.Text.Contains("22.2") && !match.Editor.IsVisible && match.Choice == null,
                    "Preview the detected ISO project, edition and version before copying");
                await Capture("detected180", Dialog);
                Click(match.Change);
                Test((string)match.Distro.SelectedItem == "Linux Mint" && match.Edition.SelectedIndex > 0 &&
                    match.Choice == null && match.Ready, "Open the picker at the detected edition without overriding it");
                match.Edition.SelectedItem = "Xfce · 64-bit";
                Test(match.Choice?.Id == "mintxfce" && match.Source.Text.Contains("unknown") &&
                    !match.Source.Text.Contains("22.2") && match.Title.Text.Contains("Xfce"), "Correct just the edition without guessing a version");
                await Capture("corrected180", Dialog);
                match.Distro.SelectedItem = "Fedora";
                Test(!match.Ready && match.Choice == null && match.Title.Text == "Fedora" && !Actions.Children.OfType<Button>().Last().IsEnabled,
                    "Choosing a different distro clears the previous edition and blocks incomplete matches");
                Click(match.Change);
                Test(match.Choice == null && match.Ready && match.Title.Text.Contains("Cinnamon") &&
                    match.Source.Text.Contains("22.2"), "Reset restores automatic detection");
                Run("Cancel");
                var mint = new Row(new DiskFile(Path.Combine(testFolder, Path.GetFileName(named)), "", Path.GetFileName(named),
                    bytes.Length, DateTime.UtcNow));
                mint.Set(arch with { Name = mint.File.Name, Version = "22.2" });
                ReviewFile(mint, named);
                var expected = SectionContent().Children.OfType<TextBox>().Single();
                match = Preview();
                Click(match.Change);
                match.Distro.SelectedItem = "Arch Linux";
                Test(match.Choice?.Id == "arch" && expected.Text == "" && Summary().Contains("Different edition"),
                    "Replacing with a different project clears the suggested checksum and shows the warning");
                Click(match.Change);
                Test(expected.Text == sha && !Summary().Contains("Different edition"), "Reset restores the suggested checksum");
                expected.Text = new string('b', 64);
                Click(match.Change);
                match.Distro.SelectedItem = "Arch Linux";
                Test(expected.Text == new string('b', 64), "Changing the match keeps a user-entered checksum");
                Run("Cancel");
                var windowsIso = Path.Combine(root, "Win11_25H2_English_x64.iso");
                File.WriteAllBytes(windowsIso, bytes);
                ReviewFile(null, windowsIso);
                match = Preview();
                Test(match.Title.Text.Contains("Windows 11") && match.Title.Text.Contains("EN-US") && match.Source.Text.Contains("25H2"),
                    "Recognized Windows media still show the language and version from the filename");
                Run("Cancel");
                ReviewFile(null, unnamedIso, ExploreCatalog.Entries.Single(e=>e.Stats.Id=="chromeos").Editions.Single());
                match = Preview();
                Test(match.Ready && match.Choice?.LocalOnly==true && match.Title.Text.Contains("ChromeOS"),
                    "Suggest the selected project when importing an unrecognized ISO from Explore");
                Run("Cancel");
                LightTheme.IsChecked = true;
                ReviewFile(null, unnamedIso);
                match = Preview();
                Test(match.Title.Text.Contains("Unrecognized") && match.Ready && match.Choice == null,
                    "Allow unknown ISOs to be imported without a match");
                await Capture("unknown180", Dialog);
                Click(match.Change);
                var choices = new HashSet<string>();
                foreach (var project in ExploreCatalog.Browse("ISO images").Concat(ExploreCatalog.Entries.Where(e=>e.LocalOnly)))
                {
                    match.Distro.SelectedItem = project.Title;
                    foreach (var edition in project.Editions)
                    {
                        match.Edition.SelectedItem = ExploreEntry.Label(edition);
                        if (match.Choice == edition && match.Ready) choices.Add(edition.Id);
                    }
                }
                Test(choices.SetEquals(Catalog.Known.Where(p => ExploreCatalog.IsoEdition(p.Id) != null).Select(p => p.Id)),
                    "Every ISO edition and local profile has an unambiguous choice in the picker");
                match.Distro.SelectedItem = "Linux Mint";
                match.Edition.SelectedItem = "MATE · 64-bit";
                Test(match.Choice?.Id == "mintmate" && match.Ready && match.Title.Text.Contains("MATE"),
                    "Assign a distro and edition to an unrecognized ISO");
                await Capture("selected180", Dialog);
                Run("Cancel");
                EditImage(new Row(new DiskFile(Path.Combine(testFolder,"recovery.vhd"), "Linux","recovery.vhd",bytes.Length,DateTime.UtcNow)));
                match = Preview();
                Click(match.Change);
                var disks = new HashSet<string>();
                foreach (var project in ExploreCatalog.Browse("Fixed VHDs"))
                {
                    match.Distro.SelectedItem = project.Title;
                    foreach (var edition in project.Editions)
                    {
                        match.Edition.SelectedItem = ExploreEntry.Label(edition);
                        if (match.Choice == edition && match.Ready) disks.Add(edition.Id);
                    }
                }
                Test(disks.Count == 7 && disks.Contains("mem-vhd") && !disks.Contains("mem") && !match.Distro.Items.Contains("Ubuntu"),
                    "Existing VHDs offer all seven compatible editions without any ISO-only projects");
                Run("Cancel");
                Test(!Directory.EnumerateFileSystemEntries(testFolder).Any(), "Canceling preview writes no metadata");
                inventory = library.Scan();
                var labelledFile = Path.Combine(root, "local-rescue.iso");
                File.WriteAllBytes(labelledFile, bytes);
                ReviewFile(null, labelledFile);
                var advanced = SectionContent().Children.OfType<StackPanel>().Single();
                Test(!Section().IsExpanded && advanced.Children.OfType<CheckBox>().Single().IsChecked == false,
                    "Local pin and version label stay opt-in under file details");
                Section().IsExpanded = true;
                advanced.Children.OfType<TextBox>().Single().Text = "Lab 2026";
                Toggle(advanced.Children.OfType<CheckBox>().Single());
                Section().IsExpanded = false;
                Test(Section().Header.ToString()!.Contains("Pinned"),"Show the selected pin even when file details are closed");
                Run("Copy to library");
                await Until(()=>!Working && items.Count == 1);
                Test(items.Single().Pinned && items.Single().Local == "Lab 2026", "Pin a local image at import time");
                TogglePin(items.Single());
                await Until(()=>!Working && !items.Single().Pinned);
                Test(items.Single().Local=="Lab 2026", "Quick unpin preserves the version label");
                testFolder = Directory.CreateDirectory(Path.Combine(root, "Match and pin")).FullName;
                library = new Library(testFolder, () => "match-test") { Client=publisher, DownloadFolder=Path.Combine(root, "MatchPC") };
                inventory = library.Scan();
                items = [];
                ReviewFile(null, unnamedIso);
                match = Preview();
                Click(match.Change);
                match.Distro.SelectedItem = "MemTest86";
                Test(match.Choice?.Id == "mem" && !match.Edition.IsEnabled && match.Edition.Items.Count == 2 &&
                    !match.Distro.Items.Contains("SteamOS"), "Offer only matching ISO formats and preselect the sole edition");
                Run("Copy to library");
                await Until(() => !Working && checks == null && items.Count == 1);
                var added = items.Single();
                Test(added.File.ManualMatch && added.File.Name == Path.GetFileName(unnamedIso) && added.Product.Id == "mem" &&
                    added.Remote?.ExploreId == "mem" && added.Local == "Unknown" && !added.Bulk && added.State == Mode.Review &&
                    !added.CanVerify && BulkRows().Count == 0, "Imported match survives refresh and checks its edition without joining Update all");
                ReviewUpdates([added]);
                Test(Summary().Contains("could be newer") && Summary().Contains(added.File.Name),
                    "Review warns about unknown installed version before replacement");
                Dismiss();
                var manual = new Row(added.File.WithMatch(Catalog.Known.Single(p=>p.Id=="arch")));
                manual.Set(arch);
                Test(manual.CanVerify && manual.State == Mode.Review && !manual.Bulk, "A published checksum can confirm a renamed ISO");
                manual.LastDigest = sha;
                manual.Set(arch);
                Test(manual.State == Mode.Current && !manual.Bulk && manual.Local == arch.Version, "Matching checksum confirms a manual match");
                manual.Set(arch with { Hash = new string('a', 64) });
                Test(manual.State == Mode.Different && !manual.Bulk && manual.Local == "Unknown", "A different release never proves a manual ISO is older");
                DarkTheme.IsChecked = true;
                TextBox LabelBox() => Body.Children.OfType<TextBox>().Single();
                CheckBox PinBox() => Body.Children.OfType<CheckBox>().Single(c => (string)c.Content == "Pin this version");
                Details(added);
                Run("Edit image…");
                match = Preview();
                Test(match.Choice?.Id == "mem" && match.Ready && (string)match.Distro.SelectedItem == "MemTest86",
                    "Edit image reopens the saved match in place");
                match.Distro.SelectedItem = "Linux Mint";
                Test(!Actions.Children.OfType<Button>().Last().IsEnabled, "Saving an edit needs the new edition");
                match.Edition.SelectedItem = "Xfce · 64-bit";
                LabelBox().Text = "22.2";
                Toggle(PinBox());
                await Capture("edit190", Dialog);
                Run("Cancel");
                Test(library.Scan().Images.Single().Settings == added.File.Settings, "Canceling an edit keeps the existing match");
                EditImage(added);
                LabelBox().Text = "11.7";
                Toggle(PinBox());
                Run("Save changes");
                await Until(()=>!Working && checks == null && items.Single().Pinned);
                var pinned = items.Single();
                Test(pinned.Status == "Pinned" && pinned.Local == "11.7" && pinned.File.Modified == added.File.Modified &&
                    !pinned.CanInstall && pinned.CanAddVersion && !pinned.Review && BulkRows().Count == 0 &&
                    !InView(pinned,"updates") && !InView(pinned,"review"), "Pin keeps a chosen version visible without offering replacement");
                Details(pinned);
                Test(!MenuActions().Any(b=>(string)b.Header=="Replace from file…"),
                    "Pinned image details protect against local replacement");
                Run("Add alongside…");
                Test(DialogTitle.Text == "Add another version" && Summary().Contains("Keep ") &&
                    !Body.Children.OfType<CheckBox>().Any(), "Adding another version never offers to delete the old one");
                Run("Add alongside");
                await Until(()=>!Working && checks == null && DialogTitle.Text=="Image added");
                Test(items.Count == 2 && items.Single(r=>r.Pinned).Local=="11.7" && items.All(r=>!r.File.Trashed) &&
                    items.Single(r=>!r.Pinned).State==Mode.Current && File.ReadAllBytes(added.File.FullName).SequenceEqual(bytes),
                    "Install another version from a pinned row without copying or moving the old ISO");
                Dismiss();
                pinned = items.Single(r=>r.Pinned);
                EditImage(pinned);
                match = Preview();
                Test(match.Choice?.Id == "mem" && PinBox().IsChecked == true && LabelBox().Text == "11.7",
                    "Reopen pinned edition and version settings");
                Click(match.Change);
                LabelBox().Clear();
                Toggle(PinBox());
                Run("Save changes");
                await Until(()=>!Working && checks == null && items.Any(i=>i.Product.Id=="other"));
                var unmatched = items.Single(i=>i.Product.Id=="other");
                Test(!unmatched.Pinned && unmatched.File.VersionLabel == "" && !unmatched.File.ManualMatch,
                    "Reset to the filename and remove a pin without reimporting");
                EditImage(unmatched);
                match = Preview();
                Click(match.Change);
                match.Distro.SelectedItem = "MemTest86";
                Run("Save changes");
                await Until(()=>!Working && checks == null && items.All(i=>i.Product.Id=="mem"));
                Test(items.Single(i=>i.File.ManualMatch).State==Mode.Present && BulkRows().Count==0,
                    "Changing an existing match refreshes the library and detects the newer copy");
                ShowInLibrary(items[0]);
                Test(visible.Count == 2 && visible.All(r=>r.Product.Id=="mem"), "Show in library groups all copies of the same edition");
                Row Version(string version, bool pin=false)
                {
                    string name = $"archlinux-{version}-x86_64.iso";
                    var image = new DiskFile(Path.Combine(testFolder,name),"Linux",name,bytes.Length,DateTime.UtcNow)
                        { Settings=new(Pinned:pin) };
                    var result = new Row(image);
                    result.Set(arch);
                    return result;
                }
                var first = Version("2024.01.01");
                var second = Version("2025.01.01");
                var pinnedArch = Version("2026.01.01",true);
                items = [first,second,pinnedArch];
                view = "all";
                ResetFilters(); Refresh();
                Test(BulkRows().Single()==second && pinnedArch.State==Mode.Update && !pinnedArch.Bulk && !pinnedArch.CanInstall,
                    "Queue the newest unpinned Linux copy for a shared target");
                items.Reverse();
                Refresh();
                Test(BulkRows().Single()==second, "Choosing the version to update is independent of list order");
                items.Add(Version(arch.Version,true));
                Refresh();
                Test(BulkRows().Count==0 && first.State==Mode.Present && second.State==Mode.Present,
                    "An installed release, including a pinned one, suppresses repeat installs");
                items.RemoveAt(items.Count-1);
                Refresh();
                Test(BulkRows().Single()==second, "Removing the latest version makes the remaining update available again");
                inventory = library.Scan();
                ReviewUpdates([second]);
                Run("Keep both versions…");
                Test(DialogTitle.Text=="Add another version" && Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Add alongside"),
                    "Switch a normal update to adding a second version");
                await Capture("alongside190",Dialog);
                Run("Cancel");
            }
            var packages = new MemTestFixture();
            using var packageClient = new HttpClient(packages);
            string memFolder = Directory.CreateDirectory(Path.Combine(root, "Utility")).FullName;
            library = new Library(memFolder, () => "test-volume") { Client=packageClient, DownloadFolder=Path.Combine(root,"MemPC") };
            transferOptions = new TransferOptions(0);
            inventory = library.Scan();
            items = [];
            BuildNav(); ShowDrive(); Refresh(); Controls(); Ready();
            Test(EmptyAction.Content.ToString()=="Add local image","The empty library uses the same local import label");
            Click(navigation["explore"].button);
            ExploreSearch.Text="MemTest86";
            Test(Cards().Single().Entry.MemTest && ExploreCount.Text.Contains("1 ISO") && ExploreCount.Text.Contains("1 fixed VHD")
                && packages.Packages==0, "MemTest86 appears in Explore without fetching packages while browsing");
            PickProject("MemTest86");
            var format=Body.Children.OfType<ComboBox>().First();
            Test(format.SelectedIndex==(MemTestPackage.PreferVhd(library.Label)?0:1),
                "MemTest86 picker defaults to the appropriate drive format");
            format.SelectedIndex=1;
            Test(Summary().Contains("ordinary USB stick"), "ISO fallback explains boot requirements");
            Run("Check release");
            await Until(()=>DialogTitle.Text.Contains("UEFI ISO"));
            await Capture("memIsoReview");
            Run("Download & install");
            await Until(()=>!Working && DialogTitle.Text=="Image added");
            Test(items.Single().File.Name=="memtest86-12.0.1008.iso" && !items[0].CanVerify &&
                Report().Contains("ZIP CRC") && !Report().Contains("Publisher checksum") &&
                view=="explore" && Cards().Single().Status=="1 of 2 on drive", "Install latest ISO in Explore and report local verification");
            Dismiss();
            ExploreCollection.SelectedItem="Fixed VHDs";
            Toggle(ExploreMissing);
            Test(Cards().Single().Status=="" && !ExploreCount.Text.Contains("ISO"), "ISO ownership does not hide a missing MemTest86 VHD");
            PickProject("MemTest86");
            Test(Body.Children.OfType<ComboBox>().First().SelectedIndex==0,"Fixed VHDs opens the USB image even on an ordinary drive");
            Run("Check release");
            await Until(()=>DialogTitle.Text.Contains("Fixed VHD"));
            Run("Download to PC only");
            await Until(()=>!Working && DialogTitle.Text=="PC download report");
            Test(items.Count==1 && Cards().Single().Status=="Saved on PC" &&
                Directory.GetFiles(library.DownloadFolder, "*.vhd", SearchOption.AllDirectories).Length==1,
                "PC-only creates a fixed VHD, updates the Explore badge and preserves the drive");
            Dismiss();
            Toggle(ExploreMissing);
            ExploreCollection.SelectedIndex=0;
            ExploreSearch.Text="MemTest86 VHD";
            PickProject("MemTest86");
            Test(Body.Children.OfType<ComboBox>().First().SelectedIndex==0, "Search results retain the requested MemTest86 format");
            Run("Check release");
            await Until(()=>DialogTitle.Text.Contains("Fixed VHD"));
            Test(Summary().Contains("Saved on this PC") && !MenuActions().Any(b=>(string)b.Header=="Download to PC only"),
                "Reuse the saved VHD when adding to the drive");
            Run("Add to drive");
            await Until(()=>!Working && DialogTitle.Text=="Image added");
            Test(items.Count==2 && items.All(i=>i.State==Mode.Current) && Cards().Single().Status=="2 of 2 on drive",
                "VHD and ISO appear together in the live library");
            Dismiss();
            ExploreCollection.SelectedItem="ISO images";
            ExploreSearch.Text="MemTest86";
            PickProject("MemTest86");
            Test(Body.Children.OfType<ComboBox>().First().SelectedIndex==1,"The ISO collection preselects the MemTest86 UEFI image");
            Run("Check release");
            await Until(()=>DialogTitle.Text.Contains("UEFI ISO"));
            Test(!Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Add to drive"),
                "Installed MemTest86 offers its library row instead of another copy");
            Run("Show in library");
            Test(view=="all" && visible.Single().Product.Id=="mem", "Open the installed MemTest86 ISO from Explore");
            ExploreResetClick(this,new RoutedEventArgs());
            ResetFilters(); Refresh();
            var fixedRow = items.Single(i => i.Product.Id == "mem-vhd");
            Row CheckDisk(string name, long length)
            {
                var probe = new Row(fixedRow.File with { Name = name, Length = length });
                probe.Set(fixedRow.Remote);
                return probe;
            }
            var damaged = CheckDisk(fixedRow.File.Name, 1024);
            var unknown = CheckDisk("memtest86-usb.vhd", fixedRow.File.Length);
            var ahead = CheckDisk("memtest86-12.0.9999.vhd", fixedRow.File.Length);
            Test(damaged.State == Mode.Different && damaged.CanInstall && !damaged.Bulk, "Review a matching build with an unexpected file length");
            Test(unknown.State == Mode.Review && unknown.CanInstall && !unknown.Bulk, "Unversioned MemTest86 images require individual review");
            Test(ahead.State == Mode.Ahead && !ahead.CanInstall, "Do not downgrade a newer MemTest86 build");
            packages.UsbBuild="1011";
            await CheckRows(items);
            Test(BulkRows().Count==1 && BulkRows().Single().Product.Id=="mem-vhd", "Automatic checks detect a newer USB build independently");
            Click(navigation["explore"].button);
            ExploreSearch.Text="MemTest86 VHD";
            PickProject("MemTest86");
            Run("Check release");
            await Until(()=>DialogTitle.Text=="MemTest86");
            Test(Summary().Contains("12.0 b1011") && Summary().Contains("12.0 b1010") &&
                SectionContent().Children.OfType<CheckBox>().Any(c=>c.IsChecked==true),
                "Explore routes an existing older VHD to update review with its backup selected");
            Dismiss();
            ExploreResetClick(this,new RoutedEventArgs());
            Click(navigation["all"].button);
            ReviewUpdates(BulkRows());
            await Capture("memUpdate");
            Run("Update");
            await Until(()=>!Working && DialogTitle.Text=="Update complete");
            Test(items.Count(r=>r.File.Trashed)==1 && items.Any(r=>r.File.Name=="memtest86-12.0.1011.vhd" && r.State==Mode.Current)
                && items.Any(r=>r.File.Name=="memtest86-12.0.1008.iso" && !r.File.Trashed),
                "One-click VHD update preserves the ISO and saves the previous VHD");
            Dismiss();
            var winDir=Directory.CreateDirectory(Path.Combine(root,"WinTest")).FullName;
            const string winOld="en-us_windows_11_consumer_editions_version_25h2_updated_march_2026_x64_dvd_a1cf6c36.iso";
            const string winEarlier="en-us_windows_11_consumer_editions_version_25h2_updated_nov_2025_x64_dvd_4ace2901.iso";
            File.WriteAllText(Path.Combine(winDir,winOld),"old");
            File.WriteAllText(Path.Combine(winDir,winEarlier),"earlier");
            var winFake = new Fake(bytes);
            winFake.Continue.SetResult();
            using var winHttp = new HttpClient(winFake);
            library = new Library(winDir, () => "test-volume") { Client=winHttp, DownloadFolder=Path.Combine(root,"WindowsPC"), Options=new TransferOptions(0,false,true) };
            transferOptions=library.Options;
            inventory=library.Scan();
            items=inventory.Images.Select(f=>new Row(f)).ToList();
            var winNew = new Release("25H2.202612","en-us_windows_11_consumer_editions_version_25h2_updated_dec_2026_x64_dvd_bbbbbbbb.iso",
                "",sha,Size:bytes.Length) { Windows=new("https://massgrave.dev/windows_11_links","https://zerofs.link/f/test/","https://files.rg-adguard.net/") };
            foreach(var entry in items) entry.Set(winNew);
            view="updates"; ResetFilters(); BuildNav(); Refresh(); Controls();
            var selectedWindows=items.Single(i=>i.File.Name==winOld);
            Test(visible.Count==2 && BulkRows().Count==0 && selectedWindows.Latest=="25H2 · Dec 26" &&
                selectedWindows.Local=="25H2 · Mar 26", "Browser-only Windows refreshes stay in Updates for individual review");
            var automatic=winNew with { Url=WindowsMirror.DownloadUrl("MVS_Dec_2026_26200.10251_x64_SVFSFX",winNew.Name) };
            selectedWindows.Set(automatic);
            ReviewUpdates([selectedWindows]);
            var picker=SectionContent().Children.OfType<WindowsLinkBox>().Single();
            Test(!picker.IsVisible && !Summary().Contains("archive.org"),"Direct Windows sources stay under Advanced options");
            Section().IsExpanded=true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(picker.IsVisible && picker.Children.OfType<TextBlock>().First().Text.Contains("Internet Archive") &&
                ActionNamed("Update").IsEnabled && ActionNamed("Download to PC only").IsEnabled,
                "Direct Windows downloads need no pasted link for either destination");
            var winBackup = SectionContent().Children.OfType<CheckBox>().Single();
            Toggle(winBackup);
            Test(Summary().Contains("permanently") && Summary().Contains("indexed SHA-256") && picker.Paste.IsVisible
                && Section().IsExpanded && Fields().Any(t=>t.Text==automatic.Name), "Windows keeps source controls and safety information visible");
            Toggle(winBackup);
            uint sequence=7;
            int reads=0;
            string? opened=null;
            string copiedLink="https://downloads.example.com/"+automatic.Name+"?temporary=1";
            WindowsBrowser=address=>opened=address;
            ClipboardSequence=()=>sequence;
            ReadLink=()=>{ reads++; return copiedLink; };
            OnActivated(EventArgs.Empty);
            Test(reads==0 && picker.Input.Text=="","Normal activation never reads the clipboard");
            Click(picker.Capture);
            Test(opened==automatic.Windows!.FilePage && !picker.Ready && winFake.Calls==0,
                "Open the exact Massgrave file page and wait for a copied ISO link");
            OnActivated(EventArgs.Empty);
            Test(reads==0 && !picker.Ready,"Ignore stale clipboard content without silently choosing the default");
            Click(picker.Capture);
            sequence++;
            OnActivated(EventArgs.Empty);
            OnActivated(EventArgs.Empty);
            Test(picker.Url==copiedLink && picker.Ready && reads==1 && selectedWindows.Remote==automatic && winFake.Calls==0,
                "Pick up the matching link once with no automatic transfer or change to the default mirror");
            Click(picker.Capture);
            copiedLink="https://example.com/unrelated?token=sensitive";
            sequence++;
            OnActivated(EventArgs.Empty);
            Test(!picker.Ready && picker.Input.Text=="" && reads==2,"Unrelated copied URLs stay outside the dialog");
            copiedLink="https://downloads.example.com/current?signature=2";
            Click(picker.Paste);
            Test(picker.Ready && picker.Url==copiedLink,"Explicit paste accepts a signed link without a filename");
            Click(picker.Reset);
            Test(picker.Input.Text=="" && picker.Url==null && picker.Ready, "Returning to the default mirror clears any temporary URL");
            Click(picker.Capture);
            sequence++;
            Dismiss();
            OnActivated(EventArgs.Empty);
            Test(reads==3,"Closing a Windows dialog cancels pending link pickup");
            ReviewUpdates([selectedWindows]);
            Run("Download to PC only");
            await Until(()=>!Working && DialogTitle.Text=="PC download report");
            Test(winFake.LastUrl==automatic.Url && File.ReadAllBytes(library.PcFile(automatic)).SequenceEqual(bytes) &&
                Report().Contains("indexed SHA-256") && File.ReadAllText(Path.Combine(winDir,winOld))=="old",
                "Download and verify the default Windows ISO without any browser or pasted link");
            File.Move(library.PcFile(automatic),Path.Combine(root,"direct-download.iso"));
            Dismiss();
            selectedWindows.Set(winNew);
            ReviewUpdates([selectedWindows]);
            var address=Body.Children.OfType<WindowsLinkBox>().Single().Input;
            var update=Actions.Children.OfType<Button>().Single(b=>(string)b.Content=="Update");
            Test(!update.IsEnabled && Summary().Contains("Other copies will be kept") &&
                Summary().Contains("third-party",StringComparison.OrdinalIgnoreCase),
                "Windows review warns about duplicate targets and waits for a file link");
            File.WriteAllBytes(Path.Combine(BrowserDownloads,winNew.Name),bytes);
            OnActivated(EventArgs.Empty);
            Test(update.IsEnabled && !address.IsVisible && Summary().Contains(winNew.Name),"Find the complete ISO in Downloads on return from the browser");
            Run("Clear selection");
            OnActivated(EventArgs.Empty);
            Test(!update.IsEnabled && address.IsEnabled, "Clearing the detected ISO keeps manual link entry available");
            address.Text=winNew.Windows.FilePage;
            Test(!update.IsEnabled, "Do not accept a Windows landing page in the direct link field");
            address.Text="https://downloads.example.com/file.iso?temporary=1";
            Test(update.IsEnabled, "Accept an HTTPS file link for a checked Windows release");
            Run("Download to PC only");
            await Until(()=>!Working && DialogTitle.Text=="PC download report");
            Test(winFake.LastUrl=="https://downloads.example.com/file.iso?temporary=1" &&
                selectedWindows.ListDetail.StartsWith("On PC") && selectedWindows.Remote!.Url=="" &&
                Report().Contains("indexed SHA-256"), "PC-only verifies Windows, then discards the temporary link");
            Dismiss(); ReviewUpdates([selectedWindows]);
            Test(!Body.Children.OfType<WindowsLinkBox>().Any() && Summary().Contains("Saved on this PC"),
                "Reuse a cached Windows ISO without a new link");
            Run("Update");
            await Until(()=>!Working && DialogTitle.Text=="Update complete");
            Test(items.Single(x=>x.File.Name==winEarlier).State==Mode.Present && items.Any(x=>x.File.Name==winOld && x.File.Trashed) &&
                items.Single(x=>x.File.Name==winNew.Name).CanVerify && File.ReadAllText(Path.Combine(winDir,winEarlier))=="earlier",
                "An update keeps the earlier duplicate intact and stops offering a redundant download");
            Dismiss();

            // The next check has two Windows releases, two old client ISOs
            // sharing one destination, a browser-only edition and a Linux ISO.
            const string serverOld="en-us_windows_server_2025_updated_dec_2026_x64_dvd_fb0e1986.iso";
            const string clientNext="en-us_windows_11_consumer_editions_version_26h2_updated_jan_2027_x64_dvd_11111111.iso";
            const string serverNext="en-us_windows_server_2025_updated_jan_2027_x64_dvd_22222222.iso";
            const string archOld="archlinux-2025.01.01-x86_64.iso";
            string manualOld=winOld.Replace("consumer","business");
            foreach (string name in new[]{serverOld,archOld,manualOld}) File.WriteAllText(Path.Combine(winDir,name),"old");
            var clientRelease=automatic with { Version="26H2.202701", Name=clientNext,
                Url=WindowsMirror.DownloadUrl("MVS_Jan_2027_26300.11111_x64_SVFSFX",clientNext) };
            var serverRelease=automatic with { Version="2025.202701", Name=serverNext,
                Url=WindowsMirror.DownloadUrl("MVS_Jan_2027_SRV_2025_26100.35555_SVFSFX",serverNext) };
            inventory=library.Scan();
            items=inventory.Images.Select(f=>new Row(f)).ToList();
            foreach(var entry in items.Where(i=>!i.File.Trashed))
                entry.Set(entry.Product.Id switch {
                    "arch"=>arch, "server"=>serverRelease,
                    _ when entry.File.Name==manualOld=>winNew with { Name=winNew.Name.Replace("consumer","business") },
                    _=>clientRelease });
            view="updates"; ResetFilters(); BuildNav(); Search.Text="Windows"; Refresh(); Controls();
            Test(visible.Count==4 && BulkRows().Count==2 && BatchLabel.Text=="Update 2 images" &&
                BulkRows().Any(r=>r.File.Name==winNew.Name) && !BulkRows().Any(r=>r.File.Name==manualOld),
                "Queue two distinct Windows updates and leave the manual edition and older duplicate alone");
            descending=!descending; Refresh();
            Test(BulkRows().Single(r=>r.Product.Id=="w11").File.Name==winNew.Name,
                "Reversing the sort order keeps the newest eligible Windows source");
            var otherFolder=new Row(new DiskFile(Path.Combine(winDir,"Copies",winEarlier),"Copies",winEarlier,123,DateTime.UtcNow));
            otherFolder.Set(clientRelease); items.Add(otherFolder); Refresh();
            Test(BulkRows().Count(r=>r.Remote==clientRelease)==2, "Keep separate Windows destinations in separate folders");
            items.Remove(otherFolder);
            var conflict=new Row(new DiskFile(Path.Combine(winDir,clientNext),"Drive root",clientNext,123,DateTime.UtcNow));
            conflict.Set(clientRelease); items.Add(conflict); Refresh();
            Test(conflict.State==Mode.Different && BulkRows().Single().Remote==serverRelease,
                "Keep a conflicting Windows destination out of the batch even if its size is wrong");
            items.Remove(conflict); Refresh();
            int beforeBatch=winFake.Calls;
            Click(Batch);
            Test(DialogTitle.Text=="Choose updates" && Summary().Contains("indexed SHA-256") &&
                Preferences().Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>().Count()==1,
                "A Windows-only batch cannot disable the mandatory download check");
            var listPanel=(StackPanel)Body.Children.OfType<Border>().Select(b=>b.Child).OfType<ScrollViewer>().Single().Content;
            var alternate=listPanel.Children.OfType<WindowsLinkBox>().Single(p=>p.Input.ToolTip!.ToString()!.EndsWith(clientNext));
            var change=((DockPanel)listPanel.Children[listPanel.Children.IndexOf(alternate)-1]).Children.OfType<Button>().Single();
            Click(change);
            alternate.Input.Text=automatic.Windows.FilePage;
            Test(alternate.IsVisible && !Actions.Children.OfType<Button>().Single(b=>b.Content.ToString()=="Update 2").IsEnabled,
                "Block a landing page in a batch source field");
            copiedLink="https://cdn.example.com/"+clientNext+"?signature=one-time";
            Click(alternate.Paste);
            Click(change);
            Test(!alternate.IsVisible && alternate.Ready && alternate.Url==copiedLink,"Hold a Windows source choice while reviewing other batch items");
            Run("Download to PC only");
            await Until(()=>!Working && DialogTitle.Text=="PC download report");
            Test(winFake.Requests.TakeLast(2).ToHashSet().SetEquals([copiedLink,serverRelease.Url]) &&
                items.Any(r=>r.Remote==clientRelease) && !Report().Contains("one-time"),
                "Only the chosen Windows download uses the pasted link and the link stays out of reports");
            Test(Report().Contains("2 Windows ISOs matched") && !Report().Contains("skipped") &&
                File.Exists(library.PcFile(clientRelease)) && File.Exists(library.PcFile(serverRelease)) &&
                winFake.Calls==beforeBatch+2 && File.Exists(Path.Combine(winDir,winNew.Name)),
                "Download both Windows updates once to the PC with optional download checks off");
            Dismiss();
            Search.Clear(); Refresh(); Click(Batch);
            Test(Summary().Contains("2 of 3 already on PC") && OptionBox("Verify non-Windows downloads").IsChecked==false,
                "The mixed Windows and Linux batch reports cached downloads and separate verification settings");
            Toggle(Body.Children.OfType<CheckBox>().Single(c=>c.Content.ToString()!.StartsWith("Keep previous")));
            Run("Update 3");
            await Until(()=>!Working && DialogTitle.Text=="Update complete");
            Test(Report().Contains("2 Windows ISOs matched") && Summary().Contains("Verification skipped for other downloads") &&
                Report().Contains("Drive copy verified") && winFake.Calls==beforeBatch+3 &&
                items.Count(r=>r.State==Mode.Current && r.LastDigest==sha && r.Remote?.Windows!=null)==2 &&
                items.Any(r=>r.State==Mode.Current && r.File.Name==arch.Name && r.LastDigest==null),
                "Install a mixed batch from the Windows cache and a Linux download with accurate verification results");
            Test(BulkRows().Count==0 && visible.Single().File.Name==manualOld &&
                items.Single(r=>r.File.Name==winEarlier).State==Mode.Present &&
                File.ReadAllText(Path.Combine(winDir,winEarlier))=="earlier" && File.ReadAllText(Path.Combine(winDir,manualOld))=="old" &&
                items.Any(r=>r.File.Name==winNew.Name && r.File.Trashed),
                "Update all preserves the earlier copy and manual image, and moves the replaced source to Trash when requested");
            Dismiss();
            string february=clientNext.Replace("_jan_","_feb_");
            var offlineRelease=clientRelease with { Name=february, Version="26H2.202702",
                Url=WindowsMirror.DownloadUrl("MVS_Feb_2027_26300.12345_x64_SVFSFX",february) };
            winFake.RejectUrl=offlineRelease.Url;
            items.Single(r=>r.File.Name==clientNext).Set(offlineRelease);
            items.Single(r=>r.File.Name==arch.Name).Set(newer with {Hash=sha});
            order=0; descending=true; Refresh();
            Test(BulkRows().First().Remote==offlineRelease, "Test a Windows mirror outage before the Linux download");
            Click(Batch);
            Run("Update 2");
            await Until(()=>!Working && DialogTitle.Text=="Update report");
            Test(Summary().Contains("Internet Archive returned 503") && Summary().Contains("Installed 1 of 2") &&
                !Report().Contains("indexed SHA-256") && File.Exists(Path.Combine(winDir,clientNext)) &&
                !File.Exists(Path.Combine(winDir,february)) && File.Exists(Path.Combine(winDir,newer.Name)),
                "Report a declined Windows request without replacing its ISO or blocking the next Linux update");
            Dismiss();
            var bootRoot=Directory.CreateDirectory(Path.Combine(root,"Launch")).FullName;
            var bootImage=Path.Combine(bootRoot,"memtest86-12.0.1001.iso");
            File.WriteAllText(bootImage,"existing installer");
            File.WriteAllText(Path.Combine(bootRoot,"custom.iso"),"manual");
            var slowPublisher=new SlowPublisher(new MemTestFixture());
            using var startupClient=new HttpClient(slowPublisher);
            library=new Library(bootRoot,()=>"test-volume") { Client=startupClient, DownloadFolder=Path.Combine(root,"StartupCache") };
            transferOptions=new();
            await Start(bootRoot,choose:true,preserve:true,openExplore:true);
            await Until(()=>slowPublisher.Requests==1);
            Test(ExplorePanel.IsVisible && ExploreCards.IsEnabled && ExploreStopCheck.IsVisible &&
                !Working && checks!=null && Footer.Text.Contains("0 of 1"),
                "Explore opens while just the supported local image is checked in the background");
            ExploreSearch.Text="Alpine";
            var matchingCards=ExploreCards.ItemsSource;
            await Capture("explore-checking");
            slowPublisher.Respond.SetResult();
            await Until(()=>checks==null);
            Test(view=="explore" && ExploreSearch.Text=="Alpine" && ExploreCards.ItemsSource==matchingCards &&
                navigation["updates"].count.Text=="1" && !ExploreStopCheck.IsVisible && Footer.Text.StartsWith("Last checked"),
                "Results update the sidebar and leave the Explore search and cards intact");
            Click(navigation["updates"].button);
            Test(visible.Single().File.FullName==bootImage && checks==null && slowPublisher.Requests==2 &&
                File.ReadAllText(bootImage)=="existing installer", "Opening Updates uses the completed check without downloading an installer");
            Click(navigation["explore"].button);
            ExploreSearch.Clear();
            slowPublisher.Respond=new(TaskCreationOptions.RunContinuationsAsynchronously);
            items.Clear();
            await Start(bootRoot,preserve:true);
            await Until(()=>slowPublisher.Requests==3);
            Click(ExploreStopCheck);
            Click(navigation["all"].button);
            Test(checks==null && items.Count(i=>i.State==Mode.Error)==1 && slowPublisher.Requests==3,
                "Stopping a check in Explore stays stopped after navigating");
            var exploreRoot=Directory.CreateDirectory(Path.Combine(root,"NewLibrary")).FullName;
            var linuxFolder=Directory.CreateDirectory(Path.Combine(exploreRoot,"Linux")).FullName;
            var exploreFake=new Fake(bytes);
            exploreFake.Continue.SetResult();
            using var exploreHttp=new HttpClient(exploreFake);
            library=new Library(exploreRoot,()=>"test-volume") { Client=exploreHttp, DownloadFolder=Path.Combine(root,"ExploreCache") };
            transferOptions=library.Options=new TransferOptions(0,true,true);
            await Start(exploreRoot, choose:true, preserve:true, openExplore:true);
            Test(checks==null && exploreFake.Calls==0 && !ExploreStopCheck.IsVisible,
                "An empty library starts Explore without publisher requests");
            Test(ExplorePanel.IsVisible && !LibraryTable.IsVisible && Cards().Length==514 &&
                Cards().Where(c=>!c.Entry.LocalOnly).Sum(c=>c.Entry.Editions.Length)==688 &&
                Cards().All(c=>c.Picture!=null || c.Symbol!=null || c.Initials!=""),
                "Explore groups download editions by project and gives every project a logo or initials");
            ExploreCards.UpdateLayout();
            var measuredCard=Cards().Single(c=>c.Entry.Title=="Linux Mint");
            var projectButton=CardButton(measuredCard.Entry.Title);
            var statsRow=((Grid)projectButton.Content).Children.OfType<DockPanel>().Single(p=>Grid.GetRow(p)==2);
            var bars=statsRow.Children.OfType<Grid>().Single().Children.OfType<System.Windows.Shapes.Path>().Last();
            var labels=statsRow.Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>().Select(t=>t.Text);
            Test(measuredCard.Stats.Rank>0 && measuredCard.Stats.Ratings>0 && measuredCard.Stats.Rating>0 &&
                statsRow.Children.OfType<TextBlock>().Single().Text==measuredCard.Stats.RankLabel &&
                labels.SequenceEqual(["★",measuredCard.Stats.Rating.Value.ToString("0.00"),measuredCard.Stats.Count]) &&
                ((RectangleGeometry)bars.Clip).Rect.Width==6*measuredCard.Stats.Bars &&
                statsRow.ToolTip.ToString()==measuredCard.Stats.Description &&
                System.Windows.Automation.AutomationProperties.GetHelpText(projectButton)==measuredCard.Stats.Description,
                "Explore binds rank, popularity bars, rating, votes and the accessible source to one project");
            var noStats=Cards().Single(c=>c.Entry.Title=="MemTest86");
            Test(noStats.RatingStar=="☆" && noStats.BarClip.Width==0 && noStats.Stats.Score=="No ratings" &&
                noStats.Stats.RankLabel=="Unranked" && noStats.Stats.Description.Contains("No matching"),
                "Unlisted utilities have explicit missing values instead of zero stars");
            ExploreCollection.SelectedItem="New to Explore";
            Test(Cards().Length==435 && Cards().All(c=>c.Entry.NewToExplore) &&
                Cards().Any(c=>c.Entry.Title=="Omarchy"),"New to Explore lists the latest additions");
            ExploreCollection.SelectedItem="Popular";
            Test(Cards().Length==500 && Cards().First().Entry.Title=="CachyOS" &&
                ExploreContext.Text.Contains("DistroWatch") && ExploreContext.Text.Contains(Community.Date) &&
                Cards().Select(c=>c.Stats.Rank!.Value).SequenceEqual(Enumerable.Range(1,500)),
                "Popular displays all 500 ranks in order without edition duplicates");
            ExploreCards.UpdateLayout();
            Test(ExploreCards.ItemContainerGenerator.ContainerFromIndex(166)==null,
                "Explore defers offscreen rows of the large catalog");
            PickProject("PelicanHPC");
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install"));
            Test(Report().Contains("DistroScope") && !Preferences().Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>().Any(b=>(string)b.Content=="Verify download") && exploreFake.Calls==0,
                "The final ranked project opens offline and requires an indexed checksum");
            await Capture("indexed-review",Dialog);
            Dismiss();
            ExploreSearch.Text="ChromeOS";
            PickProject("ChromeOS");
            Test(ActionNamed("Add local ISO…").IsEnabled && !Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install") &&
                !ExploreCount.Text.Contains(" ISO") && exploreFake.Calls==0,"A local project offers import without a fictitious ISO");
            Dismiss();
            ExploreSearch.Clear();
            Test(ExploreCollection.Items.Cast<string>().SequenceEqual(["All projects","New to Explore","Popular","ISO images","Fixed VHDs"]),
                "Explore lists the project, popularity and format filters");
            ExploreCollection.SelectedIndex=0;
            ExploreSearch.Text="PikaOS Minimal";
            Test(Cards().Single().EditionText.StartsWith("Minimal"),"Find PikaOS Minimal by edition");
            ExploreSearch.Clear();
            ExploreCollection.SelectedItem="Fixed VHDs";
            Test(Cards().Length==4 && Cards().All(c=>c.Entry.Editions.All(ExploreEntry.FixedVhd)) && Cards().Any(c=>c.Entry.Title=="Unraid Installer"),
                "Separate fixed VHD downloads from ISOs");
            ExploreCollection.SelectedItem="ISO images";
            Test(Cards().Length==392 && Cards().Sum(c=>c.Entry.Editions.Length)==681,"Filter by ISO format");
            ExploreCollection.SelectedIndex=0;
            Click(ExploreTabs.Children.OfType<Button>().Single(b=>(string)b.Content=="Gaming"));
            Test(Cards().All(c=>c.Entry.Category=="Gaming") && Cards().Length==16,"Browse Explore categories");
            ExploreFamily.SelectedItem="Arch";
            Test(Cards().Select(c=>c.Entry.Title).SequenceEqual(["Garuda Linux","ChimeraOS","SteamOS","Caelaris"]),"Combine collection, family and category filters");
            ExploreSearch.Text="Alpine";
            Test(ExploreEmpty.IsVisible && Cards().Length==0,"Search works alongside categories");
            ExploreResetClick(this,new RoutedEventArgs());
            Test(ExploreFamily.SelectedIndex==0 && ExploreCollection.SelectedIndex==0 && Cards().Length==514,"Clear filters resets family and collection");
            ExploreSearch.Text="Debian Live Xfce";
            Test(Cards().Single(c=>c.Entry.Title=="Debian").EditionText=="Live · Xfce","Show the matching desktop before opening a project");
            ExploreSearch.Text="Alpine Virtual";
            Test(Cards().Single().Entry.Title=="Alpine Linux","Search by edition");
            ExploreSearch.Clear();
            var slow=new TaskCompletionSource<Release>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var virtualIso=alpine with {ExploreId="virt"};
            ExploreLookup=(p,_)=>{
                if(p.Id=="standard"){started.TrySetResult();return slow.Task;}
                return Task.FromResult(virtualIso);
            };
            PickProject("Alpine Linux");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Body.Children.OfType<ComboBox>().First().SelectedIndex=2;
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install"));
            slow.SetResult(arch);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(!Summary().Contains("Edition mismatch") && (string)Body.Children.OfType<ComboBox>().Last().SelectedItem==linuxFolder &&
                Fields().Any(t=>t.Text==virtualIso.Name),
                "Switching editions cancels stale lookups and defaults to Linux");
            Test(!Section().IsExpanded && Report().Contains(Community.For("Alpine Linux").Description) &&
                SectionContent().Children.OfType<Button>().Any(b=>b.Content.ToString()!.Contains("DistroWatch")),
                "Download details include the project's DistroWatch source without adding another prompt");
            await Capture("explore-review");
            var splitButton=Actions.Children.OfType<Button>().Single(b=>b.ContextMenu!=null);
            Click(splitButton);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(splitButton.ContextMenu.IsOpen && ActionNamed("Download to PC only").IsVisible,
                "Open the split button menu to save to the PC");
            splitButton.ContextMenu.IsOpen=false;
            Run("Download to PC only");
            await Until(()=>!Working && DialogTitle.Text=="PC download report");
            Test(exploreFake.Calls==1 && File.Exists(library.PcFile(virtualIso)) && library.Scan().Images.Count==0 &&
                Cards().Single(c=>c.Entry.Title=="Alpine Linux").Status=="Saved on PC","Save a new ISO to the PC without writing the library");
            Dismiss();
            ExploreSearch.Text="Alpine Virtual";
            PickProject("Alpine Linux");
            await Until(()=>Summary().Contains("Saved on this PC"));
            Test(Body.Children.OfType<ComboBox>().First().SelectedIndex==2,"Reopen the matching edition from search");
            Run("Add to drive");
            await Until(()=>!Working && DialogTitle.Text=="Image added");
            Test(exploreFake.Calls==1 && File.ReadAllBytes(Path.Combine(linuxFolder,virtualIso.Name)).SequenceEqual(bytes) &&
                view=="explore" && Cards().Single().Status=="1 of 3 on drive" && items.Single().State==Mode.Current,
                "Add from verified cache and update Explore, library and counts immediately");
            Dismiss(); PickProject("Alpine Linux");
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Show in library"));
            Test(Summary().Contains("Up to date") && !Summary().Contains("Choose another folder") &&
                Body.Children.OfType<ComboBox>().Count()==1 && !Section().IsExpanded &&
                !Summary().Contains("example.com") && MenuActions().Count()==3,
                "A current image has one library action, no destination picker and no duplicate warning");
            await Capture("explore-current",Dialog);
            var installedMore=Actions.Children.OfType<Button>().Single(b=>b.ContextMenu!=null);
            Click(installedMore);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(installedMore.ContextMenu.IsOpen && ActionNamed("Reinstall…").IsVisible,
                "The installed image menu opens without closing the dialog");
            installedMore.ContextMenu.IsOpen=false;
            Run("Reinstall…");
            Test(SectionContent().Children.OfType<CheckBox>().Single().IsChecked==true &&
                ActionNamed("Reinstall").IsEnabled && !Working, "Reinstall opens a separate review with backup enabled");
            Dismiss(); PickProject("Alpine Linux");
            await Until(()=>MenuActions().Any(b=>b.Header.ToString()=="Add another copy…"));
            Run("Add another copy…");
            var alongside = ActionNamed("Add another copy");
            Test(!alongside.IsEnabled && alongside.Visibility==Visibility.Collapsed && Summary().Contains("Choose another folder"),
                "Show the duplicate warning only after requesting another copy");
            Body.Children.OfType<ComboBox>().Last().SelectedItem = exploreRoot;
            Test(alongside.IsEnabled, "Explore permits a separate folder for identical filenames");
            Run("Show in library");
            Test(view=="all" && visible.Single().File.Name==virtualIso.Name,"Show the installed image in the library");
            Click(navigation["explore"].button);
            Toggle(ExploreMissing);
            Test(Cards().Length==0,"Hide projects with editions already on the drive");
            ExploreResetClick(this,new RoutedEventArgs());
            ExploreLookup=(_,_)=>throw new IOException("Test publisher unavailable");
            PickProject("Debian");
            await Until(()=>Summary().Contains("Test publisher unavailable"));
            Test(Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Retry") && exploreFake.Calls==1,
                "A failed lookup offers retry without downloading anything");
            Dismiss();
            const string deckName="steamdeck-oobe-repair-20260707.10-3.8.14.img.bz2";
            var deckUrl="https://steamdeck-images.steamos.cloud/recovery/"+deckName;
            var deck=new Release(Catalog.Identify(deckName).VersionOf(deckName),deckName,deckUrl,"",
                "No publisher checksum is available.",true,bytes.Length){
                ExploreId="steamdeck",Review=new ReviewedSource("steamdeck",deckUrl,deckName,bytes.Length,"\"file1\"",null,"Steam license test fixture")};
            ExploreLookup=(_,_)=>Task.FromResult(deck);
            ExploreSearch.Text="SteamOS";
            PickProject("SteamOS");
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install"));

            var agree=Body.Children.OfType<CheckBox>().Single();
            await Capture("steam162",Dialog);
            Test(agree.IsChecked==false && ActionNamed("Download & install").IsVisible &&
                !ActionNamed("Download & install").IsEnabled && !ActionNamed("Download to PC only").IsEnabled &&
                Body.Children.OfType<TextBox>().Single().Text.Contains("Steam license test fixture") &&
                Report().Contains("Fixed VHD") && !Summary().Contains("publisher provides"),
                "SteamOS displays the current terms and holds both downloads until consent");
            Toggle(agree);
            Test(ActionNamed("Download & install").IsEnabled && ActionNamed("Download to PC only").IsEnabled,
                "Agreement enables both archive destinations");
            Toggle(agree);
            Test(!ActionNamed("Download & install").IsEnabled && !ActionNamed("Download to PC only").IsEnabled,"Withdrawing agreement disables both downloads");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Test(FormatPicker().SelectedIndex==0 &&
                Fields().Any(t=>t.Text==DiskImage.VhdName(deck.Name)),
                "SteamOS defaults to a versioned VHD");
            Toggle(agree);
            FormatPicker().SelectedIndex=1;
            await Until(()=>Report().Contains("Disk archive"));
            Test(!ActionNamed("Download & install").IsEnabled && Body.Children.OfType<CheckBox>().Single().IsChecked==false &&
                Fields().Any(t=>t.Text==deck.Name),
                "Choosing the original archive refreshes consent and the file name");
            Dismiss();
            var earlier="steamdeck-repair-20250521.10-3.7.7.img.bz2";
            var deckRow=new Row(new DiskFile(Path.Combine(linuxFolder,earlier),"Linux",earlier,bytes.Length,DateTime.UtcNow));
            deckRow.Set(deck);
            Test(deckRow.State==Mode.Review && !deckRow.Bulk && !deckRow.CanVerify,"SteamOS always stays outside automatic updates");
            ReviewUpdates([deckRow]);
            Test(Body.Children.OfType<CheckBox>().First().IsChecked==false &&
                !ActionNamed("Download to PC only").IsEnabled && !ActionNamed("Update").IsEnabled,
                "SteamOS update requires fresh consent");
            Dismiss();
            const string q4Name="q4os-6.11-x64.r2.iso";
            var q4Url="https://mirror.velden.media/isos/q4os/stable/"+q4Name;
            var md5=Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes));
            var q4=new Release("6.11-2",q4Name,q4Url,"","Only MD5 is available.",true,bytes.Length){
                ExploreId="q4",Review=new ReviewedSource("q4",q4Url,q4Name,bytes.Length,null,md5,null)};
            ExploreLookup=(_,_)=>Task.FromResult(q4);
            ExploreSearch.Text="Q4OS Plasma";
            PickProject("Q4OS");
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install"));
            Test(Summary().Contains("Only MD5") && !ActionNamed("Download & install").IsEnabled &&
                !ActionNamed("Download to PC only").IsEnabled,"Explain MD5 limitations before enabling transfers");
            Toggle(Body.Children.OfType<CheckBox>().Single());
            Run("Download & install");
            await Until(()=>!Working && DialogTitle.Text=="Image added");
            Test(Report().Contains("MD5 matched") && !Report().Contains("Publisher checksum verified") &&
                File.ReadAllBytes(Path.Combine(linuxFolder,q4Name)).SequenceEqual(bytes) && Cards().Single().Status=="1 of 3 on drive",
                "A simulated Q4OS transfer updates Explore and reports only the checks performed");
            Dismiss();
            var diskBytes=DiskFixture.Image();
            var diskZip=DiskFixture.Zip(diskBytes);
            var diskHttp=new Fake(diskZip);
            diskHttp.Continue.SetResult();
            using var fixtureHttp=new HttpClient(diskHttp);
            library=new Library(exploreRoot,()=>"test-volume"){Client=fixtureHttp,DownloadFolder=Path.Combine(root,"VhdCache"),SpeedMiB=0};
            var fyde=new Release("23.2",DiskFixture.Fyde,"https://download.fydeos.io/v23.2/"+DiskFixture.Fyde,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(diskZip)),Size:diskZip.Length)
                { ExploreId="fyde-iris",AsVhd=true,DiskBytes=diskBytes.Length };
            ExploreLookup=(_,_)=>Task.FromResult(fyde);
            ExploreSearch.Text="FydeOS Intel Modern";
            PickProject("FydeOS");
            await Until(()=>Actions.Children.OfType<Button>().Any(b=>(string)b.Content=="Download & install"));
            Test(Report().Contains("original archive") && Summary().Contains("virtual USB") &&
                FormatPicker().SelectedIndex==0,"FydeOS explains extraction, disk space and verification");
            await Capture("review-vhd-fixture");
            Run("Download & install");
            await Until(()=>!Working && DialogTitle.Text=="Image added");
            var liveVhd=items.Single(i=>i.Product.Id==fyde.ExploreId);
            Test(Report().Contains("fixed VHD layout checked") && liveVhd.File.Name==fyde.TargetName &&
                liveVhd.File.Length==diskBytes.Length+512 && File.ReadAllBytes(liveVhd.File.FullName).AsSpan(0,diskBytes.Length).SequenceEqual(diskBytes) &&
                Cards().Single().Status=="1 of 3 on drive","Explore converts FydeOS and refreshes the correct hardware badge");
            Dismiss();
            liveVhd.Set(fyde);
            Test(liveVhd.State==Mode.Current && !liveVhd.CanVerify && liveVhd.Detail.Contains("Fixed VHD"),
                "A VHD is never compared with the compressed archive’s checksum or size");
            var oldVhd=new Row(new DiskFile(Path.Combine(linuxFolder,"FydeOS_for_PC_iris_v22.2-io.vhd"),"Linux",
                "FydeOS_for_PC_iris_v22.2-io.vhd",diskBytes.Length+512,DateTime.UtcNow));
            oldVhd.Set(fyde);
            Test(oldVhd.Bulk,"FydeOS disk updates keep their format and support batch updates");
            ReviewUpdates([oldVhd]);
            Test(Fields().Any(t=>t.Text==fyde.TargetName) &&
                Report().Contains("Publisher archive"),"Review lists the target VHD and labels the ZIP checksum");
            Dismiss();
            var localZip=Path.Combine(exploreRoot,DiskFixture.Fyde);
            File.WriteAllBytes(localZip,diskZip);
            var localArchive=new Row(DiskFile.Read(localZip));
            localArchive.Set(fyde with { AsVhd=false });
            items.Add(localArchive);
            Details(localArchive);
            Click(Body.Children.OfType<Button>().Single(b=>b.Content.ToString()=="Convert to fixed VHD…"));
            Test(Body.Children.OfType<CheckBox>().Single().IsChecked==true &&
                Body.Children.OfType<ComboBox>().First().SelectedItem.ToString()==exploreRoot,
                "Previously saved ZIPs offer offline conversion alongside the source");
            Run("Copy to library");
            await Until(()=>!Working && File.Exists(Path.Combine(exploreRoot,fyde.TargetName)));
            Test(File.Exists(localZip) && diskHttp.Calls==1,"Local conversion leaves the original archive untouched without redownloading");
            Dismiss();
            var updateRoot=Directory.CreateDirectory(Path.Combine(root,"ExploreUpdates")).FullName;
            library=new Library(updateRoot,()=>"update-test") { Client=exploreHttp, DownloadFolder=Path.Combine(root,"UpdateCache") };
            string originalIso=Path.Combine(updateRoot,virtualIso.Name);
            File.WriteAllBytes(originalIso,bytes);
            inventory=library.Scan();
            items=[new Row(inventory.Images.Single())];
            var virtualProduct=items.Single().Product;
            var alpineEntry=ExploreCatalog.Entries.Single(e=>e.Title=="Alpine Linux");
            await ExploreDetails(alpineEntry,virtualProduct,resolved:virtualIso);
            Run("Reinstall…");
            Run("Reinstall");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(DialogTitle.Text=="Update complete" && File.ReadAllBytes(originalIso).SequenceEqual(bytes) &&
                library.Scan().Images.Count(i=>i.Trashed)==1,"Reinstall keeps a backup and installs the reviewed release");
            Dismiss();
            var nextVirtual=virtualIso with { Version="3.25.0",Name="alpine-virt-3.25.0-x86_64.iso",Url="https://example.com/next.iso" };
            var preserved=items.Single(i=>!i.File.Trashed);
            items=[new Row(preserved.File with { Settings=new(Pinned:true) })];
            await ExploreDetails(alpineEntry,virtualProduct,resolved:nextVirtual);
            Test(Summary().Contains("Pinned") && ActionNamed("Show in library").IsEnabled &&
                !MenuActions().Any(i=>i.Header.ToString()=="Reinstall…"),"Explore protects a pinned version when a newer build is available");
            Dismiss();
            items=[preserved];
            await ExploreDetails(alpineEntry,virtualProduct,resolved:nextVirtual);
            Test(Summary().Contains("3.24.0  →  3.25.0") && ActionNamed("Keep both versions…").IsEnabled,
                "Explore offers to update one unpinned image or keep both versions");
            Run("Update");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(DialogTitle.Text=="Update complete" && !File.Exists(originalIso) &&
                File.ReadAllBytes(Path.Combine(updateRoot,nextVirtual.Name)).SequenceEqual(bytes) &&
                library.Scan().Images.Count(i=>i.Trashed)==2,"Explore updates the selected edition and retains its previous file");
            Dismiss();
            var builds=Directory.CreateDirectory(Path.Combine(root,"BuildDates")).FullName;
            var timestamp=new DateTimeOffset(2026,12,29,20,40,55,TimeSpan.Zero);
            Row Bazzite(string name, string date, long size)
            {
                var path=Path.Combine(builds,name);
                File.WriteAllBytes(path,DiskFixture.Bazzite(date));
                var row=new Row(DiskFile.Read(path) with { Length=size });
                row.Set(new Release("Stable",name,"https://download.bazzite.gg/"+name,sha,Size:size){ BazziteBuild=timestamp });
                return row;
            }
            var amd=Bazzite("bazzite-stable-live-amd64.iso","2026051507445300",8075264000);
            var nv=Bazzite("bazzite-nvidia-open-stable-live-amd64.iso","2026051507461100",8785813504);
            var deckIso=Bazzite("bazzite-deck-stable-live-amd64.iso","2026122920405500",8930091008);
            Test(amd.Bulk && nv.Bulk && amd.Local=="2026-05-15" && amd.Latest=="2026-12-29" &&
                deckIso.State==Mode.Current && deckIso.CanVerify && !deckIso.Bulk,
                "Older stable builds join Update all and a matching Bazzite build stays current");
            library=new Library(builds,()=>"dated-test") { DownloadFolder=Path.Combine(root,"BuildCache") };
            inventory=new Inventory([], [@"E:\Linux"], 0); // Display only.
            ReviewFile(null,amd.File.FullName);
            Test(Summary().Contains("Save as   bazzite-stable-live-amd64-2026-05-15_074453Z.iso") &&
                Body.Children.OfType<ImportMatch>().Single().Title.Text.Contains("Bazzite"),
                "Local import shows the build filename before copying");
            await Capture("dated1100",Dialog);
            Dismiss();
            inventory=library.Scan();
            items=[amd,nv,deckIso];
            var datedRelease=amd.Remote! with { ExploreId=amd.Product.Id };
            const string datedName="bazzite-stable-live-amd64-2026-12-29_204055Z.iso";
            ReviewUpdates([amd],true);
            Test(Summary().Contains("Save as   "+datedName) && Fields().Any(t=>t.Text==amd.File.Name) &&
                !Section().IsExpanded && Actions.Children.OfType<Button>().Single(b=>(string)b.Content=="Add alongside").IsEnabled,
                "Add alongside accepts the original folder and keeps the publisher name in details");
            Dismiss();
            var bazEntry=ExploreCatalog.Entries.Single(e=>e.Editions.Contains(amd.Product));
            await ExploreDetails(bazEntry,amd.Product,builds,resolved:datedRelease);
            Test(!ActionNamed("Update").IsEnabled,"A changed local file blocks in-place updates from Explore");
            Dismiss();
            items[0]=new Row(DiskFile.Read(amd.File.FullName));
            await ExploreDetails(bazEntry,amd.Product,builds,resolved:datedRelease);
            Test(Summary().Contains(datedName) && ActionNamed("Update").IsEnabled && ActionNamed("Keep both versions…").IsEnabled,
                "Explore offers a dated update and a separate way to keep both builds");
            Run("Keep both versions…");
            Test(ActionNamed("Add another copy").IsEnabled, "Dated releases can coexist in the original directory");
            Dismiss();
            items[0]=amd;
            var misleading=Bazzite(datedName,"2026051607445300",amd.File.Length);
            misleading.Set(amd.Remote);
            Test(misleading.State==Mode.Update && misleading.Local=="2026-05-16",
                "Read the actual build even when a suffix claims to be the newest");
            var originalCurrent=new Row(amd.File with { BazziteBuild=timestamp });
            originalCurrent.Set(amd.Remote);
            items=[originalCurrent,misleading];
            view="all"; ResetFilters(); BuildNav(); Controls(); Refresh();
            Test(misleading.State==Mode.Present && BulkRows().Count==0,
                "An original filename containing the latest build keeps older copies out of Update all");
            items=[misleading];
            Refresh();
            Test(misleading.Bulk,"Removing the current copy makes the dated older release eligible again");
            var checkRelease=deckIso.Remote!;
            deckIso.Set(checkRelease with {BazziteBuild=timestamp.AddSeconds(-1)});
            Test(deckIso.State==Mode.Ahead && !deckIso.CanInstall,"Block a Bazzite downgrade even on the same day");
            deckIso.Set(checkRelease with {BazziteBuild=null});
            Test(deckIso.State==Mode.Compare && !deckIso.Bulk,"Missing Bazzite build information falls back to a checksum comparison");
            deckIso.Set(checkRelease with {Size=checkRelease.Size+1});
            Test(deckIso.State==Mode.Different && !deckIso.Bulk,"A size mismatch at the same build needs individual review");
            deckIso.Set(checkRelease);
            const string legacyName="unraid-installer-7.3.2-sp.1.vhd";
            var unraid=new Row(new DiskFile(Path.Combine(builds,legacyName),"Specialty",legacyName,2202010112,DateTime.UtcNow));
            const string unraidName="unraid-installer-7.4.0-bundled.img.zip";
            unraid.Set(new Release("7.4.0",unraidName,UnraidInstaller.Site+"/download/Installer-7.4.0/"+unraidName,
                sha,Size:1410816972){ AsVhd=true, DiskBytes=2186280960 });
            items=[amd,nv,deckIso,unraid];
            view="updates"; ResetFilters(); BuildNav(); Controls(); Refresh();
            Test(BulkRows().Count==3 && unraid.Bulk && unraid.Local=="7.3.2-sp.1" &&
                unraid.Remote!.TargetName=="unraid-installer-7.4.0-bundled.vhd",
                "Unraid keeps the full service pack version and joins the Bazzite installer updates");
            Click(Batch);
            Test(Summary().Contains("always saved in Trash") && Summary().Contains("other selected originals") &&
                Actions.Children.OfType<Button>().Any(b=>b.Content.ToString()=="Update 3"),"Review three installer updates with protected Unraid backups");
            await Capture("installer-updates",Dialog);
            Dismiss();
            ReviewUpdates([unraid]);
            Test(SectionContent().Children.OfType<CheckBox>().Single() is { IsChecked:true,IsEnabled:false },
                "Protect an Unraid installer with persistent data during an individual update");
            Dismiss();
            var restored = new MainWindow(appearanceFile, () => false);
            Test(restored.DarkTheme.IsChecked==true && Palette.Dark && restored.CanvasRoot.Background==Palette.Get("Canvas"),
                "A new window launches directly in saved dark mode");
            restored.Close();
        }
        finally
        {
            if (!Working && Path.GetDirectoryName(root)==work && Regex.IsMatch(Path.GetFileName(root), "^ui-[0-9a-f]{32}$"))
                Directory.Delete(root,true);
        }
    }
}
