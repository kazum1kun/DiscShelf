using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;

namespace DiscShelf;

public partial class MainWindow : Window
{
    Library? library;
    Inventory? inventory;
    List<Row> items = [], visible = [];
    string view = "all", filter = "All statuses", lastCheck = "", offlineNote = "";
    int order = 0;
    bool descending, scanning, silent;
    TransferOptions transferOptions = new();
    CancellationTokenSource? checks, transfer;
    bool Working => scanning || transfer != null;
    readonly Dictionary<string, (Button button, TextBlock count)> navigation = new();
    string[] headers = ["Image", "On drive", "Latest", "Size", "Status"];

    public MainWindow() : this(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "DiscShelf", "appearance.txt"), WindowsIsDark) { }

    internal MainWindow(string settingsFile, Func<bool> detectDark)
    {
        appearanceFile = settingsFile;
        transferOptions = LoadTransfers(TransferFile);
        systemDark = detectDark;
        appearance = LoadAppearance(appearanceFile);
        Palette.Install(UseDark);
        InitializeComponent();
        InitializeAppearance();
        var area = SystemParameters.WorkArea;
        if (Width > area.Width || Height > area.Height)
        {
            Width = Math.Min(Width, area.Width - 6);
            Height = Math.Min(Height, area.Height - 6);
        }
        Capacity.SizeChanged += (_, _) => ShowDrive();
        SizeChanged += (_, _) =>
        {
            double scale = Math.Min(1, Math.Min(ActualWidth / 1080d, ActualHeight / 733d));
            if (scale > 0) CanvasRoot.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
        };
        BuildNav();
        Controls();
    }

    public async Task Start(string? path = null, bool choose = false, bool preserve = false, bool openExplore = false)
    {
        if (Working) return;
        StopChecks();
        volumes.Clear();
        scanning = true;
        Controls();
        Note("Reading the image library…");
        try
        {
            // An automatic post-transfer refresh must keep the current mount guard.
            // Only an explicit rescan or library selection can accept a new mount.
            var current = preserve && path == library?.Root ? library : null;
            var (drive, scan) = await Task.Run(() =>
            {
                var lib = current ?? (path == null ? Library.Default() : new Library(path));
                return (lib, lib.Scan());
            });
            bool same = library?.Root == drive.Root && library?.Serial == drive.Serial;
            var previous = preserve && same ? items.ToDictionary(i => i.File.FullName, StringComparer.OrdinalIgnoreCase) : null;
            library = drive; inventory = scan; library.Options = transferOptions;
            offlineNote = "";
            items = scan.Images.Select(f => previous != null && previous.TryGetValue(f.FullName, out var r) && r.File == f && r.State != Mode.Error ? r : new Row(f)).ToList();
            if (!same || choose)
            {
                view = openExplore || view=="explore" ? "explore" : "all";
                ResetFilters(); lastCheck = "";
            }
            BuildNav();
            ShowDrive();
            Refresh();
        }
        catch (Exception ex)
        {
            if (choose && library != null) { Alert("Couldn’t open folder", ex.Message); return; }
            offlineNote = ex.Message;
            library = null; inventory = null; items.Clear();
            view = openExplore || view=="explore" ? "explore" : "all";
            BuildNav(); ShowDrive(); Refresh();
            Note("Drive unavailable", true);
        }
        finally { scanning = false; Controls(); }
        CheckPending();
    }

    // Check only the scanned library. Browsing Explore stays independent of
    // publisher response times and never queues checks for the whole catalog.
    void CheckPending()
    {
        if (checks != null || Working || library == null) return;
        var pending = items.Where(i => i.State == Mode.Pending).ToArray();
        if (pending.Length > 0) _ = CheckRows(pending);
        else Ready();
    }

    void Controls()
    {
        bool online = library != null;
        ExploreCards.IsEnabled = !Working;
        Add.IsEnabled = online && !Working;
        About.IsEnabled = CatalogSettings.IsEnabled = TransferDefaults.IsEnabled = !Working;
        Browse.IsEnabled = Rescan.IsEnabled = !Working;
        Open.IsEnabled = online;
        Check.IsEnabled = online && !Working;
        Batch.IsEnabled = !Working && checks == null;
        CheckLabel.Text = checks == null ? "Check for updates" : "Stop checking";
        CheckIcon.Text = checks == null ? "\uE72C" : "\uE711";
        EmptyAction.IsEnabled = !Working;
    }

    void Note(string message, bool attention = false)
    {
        Footer.Text = message;
        Dot.Fill = Paint(attention ? "#D28A2D" : "#0F997B");
    }

    void Ready()
    {
        if (library == null) return;
        int failed = items.Count(i => i.State == Mode.Error);
        int skipped = inventory?.Skipped ?? 0;
        var summary = lastCheck == "" ? "Drive scanned" : "Last checked " + lastCheck;
        if (failed > 0) summary += "    ·    " + failed + " checks need attention";
        if (skipped > 0) summary += "    ·    " + skipped + " skipped";
        Note(summary, failed + skipped > 0);
    }

    void StopChecks()
    {
        if (checks == null) return;
        var running = checks;
        checks = null;
        running.Cancel();
        foreach (var r in items.Where(i => i.State == Mode.Pending)) r.Set(null, "Check stopped. Click to retry.");
        Controls(); Refresh(checksOnly: true); Note("Check stopped. Retry from All images.", true);
    }

    async Task CheckRows(IEnumerable<Row> requested)
    {
        if (Working || checks != null || library == null) return;
        var rows = requested.Where(i => !i.File.Trashed && i.Product.Check).ToArray();
        if (rows.Length == 0) { Note("These images use local replacement."); return; }
        using var op = new CancellationTokenSource();
        checks = op;
        var ct = op.Token;
        Controls();
        foreach (var row in rows) row.Set();
        Refresh(checksOnly: true);
        var feeds = new Feeds(ct, client: library.Client);
        int done = 0;
        Note($"Checking releases    ·    0 of {rows.Length}");
        using var gate = new SemaphoreSlim(6);
        async Task One(Row row)
        {
            await gate.WaitAsync(ct);
            try
            {
                var release = await Task.Run(() => feeds.Check(row.File), ct);
                // A foreground MemTest86 check may have populated the row while
                // this older background check was waiting for the publisher.
                if (!ct.IsCancellationRequested && row.State == Mode.Pending) row.Set(release);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                if (row.State != Mode.Pending) return;
                row.Set(null, e is InvalidOperationException or KeyNotFoundException ? "This edition is missing from the release list. Visit the publisher to check it manually." : e.Message);
            }
            finally
            {
                gate.Release();
                if (!ct.IsCancellationRequested)
                {
                    done++;
                    Note($"Checking releases    ·    {done} of {rows.Length}");
                    Refresh(checksOnly: true);
                }
            }
        }
        try { await Task.WhenAll(rows.Select(One)); }
        catch (OperationCanceledException) { }
        catch (Exception) when (ct.IsCancellationRequested) { }
        finally
        {
            if (checks == op)
            {
                checks = null;
                if (rows.Length > 1 || lastCheck == "") lastCheck = DateTime.Now.ToShortTimeString();
                // An edit can add a newly matched row during a background pass.
                Controls(); Refresh(checksOnly: true); CheckPending();
            }
        }
    }

    public static SolidColorBrush Paint(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b;
    }
    static Visibility Visible(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    void ShowDrive()
    {
        try
        {
            if (library != null)
            {
                library.CheckConnection();
                var d = library.Drive;
                var free = d.AvailableFreeSpace;
                var total = d.TotalSize;
                DriveName.Text = library.Display;
                DriveName.ToolTip = library.Root;
                Title = "DiscShelf   ·   " + library.Root;
                DriveDot.Fill = Paint("#6CE2C5");
                Space.Text = $"{free / 1073741824d:0.#} of {total / 1073741824d:0.#} GiB free";
                Space.ToolTip = Library.Format(free) + " free of " + Library.Format(total);
                Used.Width = Capacity.ActualWidth * Math.Clamp(1.0 - (double)free / Math.Max(total, 1), 0.0, 1.0);
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        DriveName.Text = "No drive"; DriveDot.Fill = Paint("#A3B2C4"); Space.Text = "Choose a library"; Used.Width = 0; Title = "DiscShelf";
    }

    void BuildNav()
    {
        navigation.Clear();
        Nav.Children.Clear(); Folders.Children.Clear(); BinNav.Children.Clear();
        void Entry(Panel panel, string key, string text, string glyph)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new() { Width = new GridLength(20) });
            g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Glyph"), FontSize = 16 };
            var label = new TextBlock { Text = text, Margin = new Thickness(11, 0, 6, 0), FontSize = 14 };
            var count = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            var chip = new Border { Padding = new Thickness(6, 2, 6, 2), MinWidth = 24, Child = count, CornerRadius = new CornerRadius(5) };
            Grid.SetColumn(label, 1); Grid.SetColumn(chip, 2); g.Children.Add(icon); g.Children.Add(label); g.Children.Add(chip);
            var b = new Button
            {
                Content = g,
                Tag = key,
                Style = (Style)FindResource("Plain"),
                Height = 40,
                Margin = new Thickness(0, 1, 0, 1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 0, 10, 0)
            };
            b.Click += (_, _) =>
            {
                view = key; ResetFilters(); Refresh(true);
            };
            panel.Children.Add(b);
            navigation.Add(key, (b, count));
        }
        Entry(Nav, "all", "All images", "\uE8A9");
        Entry(Nav, "explore", "Explore", "\uE774");
        Entry(Nav, "updates", "Updates", "\uE896");
        Entry(Nav, "review", "Needs review", "\uE946");
        var groups = items.Where(i => !i.File.Trashed).Select(i => i.File.Folder).Distinct().Order(StringComparer.CurrentCultureIgnoreCase);
        foreach (string group in groups) Entry(Folders, "d:" + group, group, "\uE8B7");
        Entry(BinNav, "trash", "Trash", "\uE74D");
        if (!navigation.ContainsKey(view)) view = "all";
    }

    bool InView(Row r, string key) => key switch
    {
        "trash" => r.File.Trashed,
        "all" => !r.File.Trashed,
        "updates" => r.Bulk || r.WindowsUpdate,
        "review" => r.Review,
        _ => !r.File.Trashed && key == "d:" + r.File.Folder
    };

    void ResetFilters()
    {
        silent = true; filter = "All statuses"; Search.Clear(); silent = false;
    }
    void Refresh(bool top = false, bool checksOnly = false)
    {
        if (silent) return;
        // Multiple versions can resolve to the same publisher file. Re-evaluate
        // after installs, deletions, restores and release checks.
        // An original, a local import and a dated download can be the same
        // release. Only a current row can confirm that, never a filename hint.
        static string ReleaseKey(Row row, Release release, bool installed) =>
            row.Product.FixedIso && release.Hash.Length > 0
                ? Path.Combine(row.File.DirectoryName, release.Hash)
                : installed ? row.File.FullName : Path.Combine(row.File.DirectoryName, release.TargetName);
        var existing = items.Where(r => r.State == Mode.Current)
            .ToLookup(r => ReleaseKey(r, r.Remote!, true), StringComparer.OrdinalIgnoreCase);
        foreach (var row in items)
            row.MarkPresent(row.Remote is { Available: true } target &&
                existing[ReleaseKey(row, target, false)].Any(current => current != row && current.Product.Id == row.Product.Id));
        bool trash = view == "trash", explore = view=="explore";
        foreach (var (key, (b, t)) in navigation)
        {
            bool active = key == view;
            int n = key == "explore" ? ExploreCatalog.Entries.Length : items.Count(i => InView(i, key));
            b.Background = active ? Paint("#2C435B") : Brushes.Transparent;
            b.Foreground = Paint(active ? "#FFFFFF" : "#CCD8E7");
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            t.Text = n.ToString();
            bool highlight = key == "updates" && n > 0;
            ((Border)t.Parent).Background = highlight ? Paint("#69E1BF") : active ? Paint("#3B566E") : Brushes.Transparent;
            t.Foreground = highlight ? Paint("#123733") : active ? Brushes.White : Paint("#9DAFC4");
        }
        LibraryTable.Visibility = LibraryTools.Visibility = LibraryHeading.Visibility = Visible(!explore);
        ExplorePanel.Visibility = Visible(explore);
        ExploreStopCheck.Visibility = Visible(explore && checks != null);
        if (explore)
        {
            // Release results change the sidebar counts, not the catalog or
            // ownership badges. Keep the user's cards and scroll position.
            if (checksOnly) return;
            visible = [];
            Rows.ItemsSource = visible;
            RefreshExplore(top);
            return;
        }
        Hint.Visibility = Visible(Search.Text.Length == 0); Clear.Visibility = Visible(Search.Text.Length > 0);
        Heading.Text = view switch { "all" => "All images", "updates" => "Updates", "review" => "Needs review", "trash" => "Trash", _ => view[2..] };
        FilterName.Text = filter;
        Filter.Visibility = Visible(!trash);
        RemoteSort.Content = trash ? "Original folder" : "Latest";
        Add.Visibility = Visible(!trash);
        string q = Search.Text.Trim();
        var matches = items.Where(i => InView(i, view) && (filter == "All statuses" || filter == i.Status) &&
            (q.Length == 0 || $"{i.Title} {i.Detail} {i.File.Name} {i.File.Folder} {i.Local} {i.Latest}".Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                $"{i.Title} {i.Product.Edition}".Equals(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
        matches.Sort((a, b) =>
        {
            int value = order switch
            {
                1 => string.Compare(a.Local, b.Local, StringComparison.OrdinalIgnoreCase),
                2 => string.Compare(trash ? a.File.Folder : a.Latest, trash ? b.File.Folder : b.Latest, StringComparison.OrdinalIgnoreCase),
                3 => a.File.Length.CompareTo(b.File.Length),
                4 => a.State.CompareTo(b.State),
                _ => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)
            };
            if (value == 0) value = string.Compare(a.File.Name, b.File.Name, StringComparison.CurrentCultureIgnoreCase);
            return descending ? -value : value;
        });
        if (!visible.SequenceEqual(matches))
        {
            var offset = Scroll.VerticalOffset;
            visible = matches;
            Rows.ItemsSource = visible;
            Scroll.ScrollToVerticalOffset(top ? 0 : offset);
        }
        if (top) Scroll.ScrollToTop();
        Button[] labels = [NameSort, LocalSort, RemoteSort, SizeSort, StateSort];
        for (int i = 0; i < 5; i++)
            labels[i].Content = (trash && i == 2 ? "Original folder" : headers[i]) + (order == i ? (descending ? "   ↓" : "   ↑") : "");
        var groups = matches.GroupBy(i => Path.GetExtension(i.File.Name).TrimStart('.').ToUpperInvariant()).OrderByDescending(g => g.Count()).ToList();
        var countLabel = matches.Count == 1 ? "1 image" : matches.Count + " images";
        if (!trash && groups.Count is 1 or 2)
            countLabel = string.Join("    ·    ", groups.Select(g => g.Count() + " " + g.Key + (g.Count() > 1 ? "s" : "")));
        Subheading.Text = library == null ? "No drive connected" : countLabel + "    ·    " + Library.Format(matches.Sum(i => i.File.Length)) +
            (trash ? " held in Trash" : " on disk");
        var bulk = BulkRows();
        Batch.Visibility = Visible(trash ? matches.Count > 0 : bulk.Count > 0);
        BatchLabel.Text = trash ? (q.Length == 0 ? "Empty trash" : "Delete shown") : $"Update {bulk.Count} {(bulk.Count == 1 ? "image" : "images")}";
        BatchGlyph.Text = trash ? "\uE74D" : "\uE896";
        Batch.Tone(trash ? "ErrorInk" : "GoodInk");
        Batch.SetResourceReference(Control.BackgroundProperty, trash ? "ErrorBg" : "GoodBg");
        Batch.SetResourceReference(Control.BorderBrushProperty, trash ? "ErrorEdge" : "GoodEdge");
        Batch.ToolTip = trash ? "Permanently delete the items shown" : "Choose direct downloads from this view. Open images needing a file, a link or individual review separately.";
        Empty.Visibility = Visible(matches.Count == 0);
        bool filtered = q.Length > 0 || filter != "All statuses";
        (EmptyTitle.Text, EmptyNote.Text, EmptyAction.Content) =
            library == null ? ("Find your iodd drive", offlineNote, "Choose folder") :
            filtered ? ("No matching images", "Clear your search and filters to show this view again.", "Clear filters") :
            trash ? ("Trash is empty", "Deleted images will appear here until you restore or permanently remove them.", "") :
            view == "updates" || view == "review" ? (checks == null ? "Nothing here right now" : "Checking releases…",
                checks == null ? "View all images for manual replacements and publisher links." : "Results will appear as publishers respond.", "All images") :
            ("No disk images found", "Add a local image, browse Explore or choose a different folder.", "Add local image");
        EmptyAction.Visibility = Visible(EmptyAction.Content.ToString() != "");
    }
    static readonly IComparer<string> VersionOrder = Comparer<string>.Create((a,b) =>
        a == b ? 0 : Catalog.Compare(a,b));
    List<Row> BulkRows()
    {
        var existing = items.Where(i => !i.File.Trashed).Select(i => i.File.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<Row>();
        foreach (var group in visible.Where(i => i.Bulk).GroupBy(
            i => Path.Combine(i.File.DirectoryName, i.Remote!.TargetName), StringComparer.OrdinalIgnoreCase))
        {
            // Only a row that owns its destination may replace it. Otherwise
            // prefer the newest measured build or version, independent of sort.
            var same = group.FirstOrDefault(i => i.File.FullName.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            if (same != null) result.Add(same);
            else if (!existing.Contains(group.Key))
                result.Add(group.OrderByDescending(i => i.File.BazziteBuild)
                    .ThenByDescending(i => i.File.Version, VersionOrder)
                    .ThenBy(i => i.File.Name, StringComparer.OrdinalIgnoreCase).First());
        }
        return result;
    }
    void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Refresh(true); }
    void ClearClick(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    void SortClick(object sender, RoutedEventArgs e)
    {
        int col = int.Parse((string)((Button)sender).Tag);
        descending = col == order ? !descending : col == 3; order = col; Refresh(true);
    }
    void EmptyClick(object sender, RoutedEventArgs e)
    {
        if (library == null) BrowseClick(sender, e);
        else if (Search.Text != "" || filter != "All statuses") { ResetFilters(); Refresh(true); }
        else if (view == "all") AddClick(sender, e);
        else { view = "all"; Refresh(true); }
    }
    async void CheckClick(object sender, RoutedEventArgs e)
    {
        if (checks != null) StopChecks();
        else { volumes.Clear(); await CheckRows(items); }
    }
    async void BrowseClick(object sender, RoutedEventArgs e)
    {
        var select = new OpenFolderDialog { Title = "Choose an image library", Multiselect = false };
        if (library != null) select.InitialDirectory = library.Root;
        if (select.ShowDialog(this) == true) await Start(select.FolderName, true);
    }
    async void RescanClick(object sender, RoutedEventArgs e) => await Start(library?.Root);
    void OpenClick(object sender, RoutedEventArgs e)
    {
        if (library != null) Explorer(view.StartsWith("d:") && view != "d:Drive root" ? Path.Combine(library.Root, view[2..]) : library.Root, false);
    }
    void Explorer(string path, bool file)
    {
        try
        {
            library!.Guard(file ? Path.GetDirectoryName(path)! : path);
            Process.Start(new ProcessStartInfo("explorer.exe", (file ? "/select," : "") + "\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception e) { Alert("Couldn’t open folder", e.Message); }
    }
    void Site(Row r) => OpenWeb(r.Product.Site);
    void OpenWeb(string address)
    {
        try { Process.Start(new ProcessStartInfo(Web.Https(address).AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception e) { Alert("Couldn’t open browser", e.Message); }
    }
    static MenuItem MenuChoice(string text, Action act)
    {
        var item = new MenuItem { Header = text, Padding = new Thickness(10, 7, 18, 7) };
        item.Click += (_, _) => act(); return item;
    }
    void FilterClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = Filter, Placement = PlacementMode.Bottom, MinWidth = 165 };
        foreach (var f in items.Where(r => InView(r, view)).Select(r => r.Status).Distinct().Order().Prepend("All statuses"))
        {
            var mi = MenuChoice(f, () => { filter = f; Refresh(true); });
            mi.IsChecked = f == filter; menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }
    void WindowKey(object sender, KeyEventArgs e)
    {
        if (Shade.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var box = view == "explore" ? ExploreSearch : Search;
            box.Focus(); box.SelectAll(); e.Handled = true;
        }
        if (e.Key == Key.F5 && !Working) { RescanClick(sender, e); e.Handled = true; }
        if (e.Key == Key.Escape)
        {
            if (view=="explore") ExploreResetClick(sender,e);
            else { ResetFilters(); Refresh(true); }
        }
    }
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (transfer != null)
        {
            e.Cancel = true;
            StopClick(this, new RoutedEventArgs());
            Note("Stopping safely. Close the window when the transfer ends.", true);
        }
        else { checks?.Cancel(); previewSizes?.Cancel(); catalogRefresh?.Cancel(); }
    }
}
