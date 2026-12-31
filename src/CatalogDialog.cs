using Microsoft.Win32;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DiscShelf;

public partial class MainWindow
{
    DefinitionSource? definitions;
    CancellationTokenSource? catalogRefresh;
    bool resettingCatalog;
    string catalogStatus = "";
    DefinitionStore? catalogStore;
    DefinitionStore Store => catalogStore ??= new(Path.Combine(Path.GetDirectoryName(appearanceFile)!, "catalog-v1.json"));

    internal void LoadDefinitions()
    {
        definitions = null;
        catalogStatus = "";
        try { definitions = Store.Load(); }
        catch (Exception e) { catalogStatus = "The saved file couldn’t be loaded. " + e.Message; }
        Catalog.Active = definitions?.Set;
    }

    // Start with the last known good snapshot. Never change product identities
    // during a transfer, a release check, a scan or an open review.
    internal async Task CheckDefinitions()
    {
        if (definitions is not { Online:true } current || catalogRefresh != null) return;
        using var pending = new CancellationTokenSource();
        catalogRefresh = pending;
        try
        {
            var updated = await Store.Fetch(current.Url, current, pending.Token);
            if (pending.IsCancellationRequested || definitions != current) return;
            if (current.Set.Revision == updated.Set.Revision) { catalogStatus = "Up to date."; return; }
            while (Working || checks != null || Shade.Visibility == Visibility.Visible)
                await Task.Delay(500, pending.Token);
            if (pending.IsCancellationRequested || definitions != current) return;
            OfferUpdate(current,updated);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception e) { if (definitions == current) catalogStatus = "Couldn’t refresh. " + e.Message; }
        finally { if (catalogRefresh == pending) catalogRefresh = null; }
    }

    internal async Task ApplyDefinitions(DefinitionSource? next)
    {
        if (Working) return;
        Store.Save(next);
        StopChecks();
        definitions = next;
        Catalog.Active = next?.Set;
        explored.Clear();
        volumes.Clear();
        catalogStatus = next == null ? "" : "Applied revision " + next.Set.Revision + ".";
        resettingCatalog = true;
        try
        {
            ExploreTabs.Children.Clear();
            ExploreFamily.ItemsSource = ExploreCollection.ItemsSource = null;
            if (!ExploreCatalog.Categories.Contains(category)) category = "All";
            ExploreCards.ItemsSource = null;
        }
        finally { resettingCatalog = false; }

        // Reread matches and metadata against the new definitions. Preserve
        // the current mount guard even if the drive disconnected mid-refresh.
        if (library != null) await Start(library.Root, preserve:true);
        else { BuildNav(); Refresh(); Controls(); }
        if (library != null || view == "explore")
            Note(next == null ? "Using the built-in catalog." : $"Catalog revision {next.Set.Revision} applied.");
    }

    void CatalogClick(object sender, RoutedEventArgs e) => CatalogDialog();

    void CatalogDialog(string message = "", string? requestedUrl = null)
    {
        if (Working) return;
        ShowDialog("Distro catalog", 570);
        Say(definitions == null ? "Built-in catalog   ·   " + Catalog.Current.Summary : (definitions.Online ? "Online catalog" : "Imported catalog") +
            "   ·   " + definitions.Summary, "Ink", 14, true);
        Say("Import a file or connect a signed catalog. DiscShelf checks at startup, asks before applying updates and keeps your last choice offline.", "ValueInk", 13);
        Say("GitHub file link or HTTPS URL", "Muted", 12, true);
        var address = new TextBox { Text = requestedUrl ?? definitions?.Url ?? "", Padding = new Thickness(8),
            Margin = new Thickness(0,0,0,9), MaxLength = 1024 };
        AutomationProperties.SetName(address, "Catalog URL");
        Body.Children.Add(address);
        var status = new TextBlock { Text = message != "" ? message : catalogStatus, TextWrapping=TextWrapping.Wrap, FontSize=13,
            Margin=new Thickness(0,0,0,8) }.Tone("ValueInk");
        Body.Children.Add(status);
        if (definitions != null)
        {
            var details = More("Active definitions");
            CatalogDetails(definitions, details);
            Link("Use built-in catalog…", () =>
            {
                ShowDialog("Use built-in catalog?");
                Say("DiscShelf will forget the imported rules and stop checking the catalog URL. Images stay on the drive. Custom matches may be unavailable until you reload the definitions.");
                ActionButton("Back", () => CatalogDialog());
                ActionButton("Use built-in", () => _ = ConfirmCatalog(null), "Primary");
            });
        }
        CancelButton();
        ActionButton("Import JSON…", () =>
        {
            var picker = new OpenFileDialog { Title="Import distro catalog", Filter="JSON catalog|*.json" };
            if (picker.ShowDialog(this)==true) _ = PreviewCatalog(picker.FileName, true);
        }, close:false);
        var check = ActionButton(definitions?.Online == true ? "Check now" : "Preview", () =>
            _ = PreviewCatalog(address.Text, false), "Primary", false);
        check.IsEnabled = address.Text.Trim().Length > 0;
        address.TextChanged += (_,_) => check.IsEnabled = address.Text.Trim().Length > 0;
    }

    static string Publisher(Product p)
    {
        IEnumerable<string> links;
        if (p.Definition is { } rule)
            links = rule.GitHub != "" ? ["github.com/"+rule.GitHub] :
                new[]{rule.Download,rule.Checksum,rule.Folders,rule.Listing,p.Site}.Where(u=>u!="").Select(u=>new Uri(u).Host);
        else
            links = p.Sources.Select(pair=>pair.Key=="gitHub" ? "github.com/"+pair.Value : new Uri(pair.Value).Host)
                .Append(new Uri(p.Site).Host);
        return $"{p.Title} · {p.Edition}  —  {string.Join(", ",links.Distinct())}";
    }

    void CatalogDetails(DefinitionSource source, Panel panel, bool preview=false, DefinitionSet? previous=null)
    {
        if (source.Online) Field("Source", source.Url, panel);
        if (!preview && source.Fingerprint != "") Field("Signing key · SHA-256", source.Fingerprint, panel);
        previous ??= FullCatalog.Bundled.Set;
        var changed = source.Set.ChangedFrom(previous).ToArray();
        var removed = previous.Known.ExceptBy(source.Set.Known.Select(p=>p.Id),p=>p.Id).ToArray();
        var projects = source.Set.ProjectChanges(previous).ToArray();
        if (changed.Length>0) Field("Editions and publishers", string.Join("\n",changed.Select(Publisher)), panel);
        if (projects.Length>0) Field("Updated Explore cards", string.Join(", ",projects), panel);
        if (removed.Length>0) Field("Removed definitions", string.Join("\n",removed.Select(p=>p.Title+" · "+p.Edition)),panel);
        if (changed.Length + projects.Length + removed.Length == 0)
            Say("The image definitions match " + (previous==FullCatalog.Bundled.Set ? "the built-in catalog." : "your current catalog."),
                "Muted", 13, inPanel:panel);
    }

    void OfferUpdate(DefinitionSource current, DefinitionSource candidate)
    {
        catalogStatus = $"Revision {candidate.Set.Revision} is available. Choose Check now to review it.";
        ShowDialog("Catalog update available", 520);
        Say($"Revision {current.Set.Revision}  →  {candidate.Set.Revision}   ·   {new Uri(candidate.Url).Host}", "Ink", 14, true);
        var removed = current.Set.Known.ExceptBy(candidate.Set.Known.Select(p=>p.Id),p=>p.Id).Count();
        var titles = candidate.Set.ChangedFrom(current.Set).Select(p=>p.Title)
            .Concat(candidate.Set.ProjectChanges(current.Set)).Distinct().ToArray();
        if (titles.Length>0)
            Say(string.Join(", ",titles.Take(3)) + (titles.Length>3 ? $" and {titles.Length-3} more" : ""));
        if (removed>0) Say($"Removed definitions · {removed}. Some images may lose their match.", "WarnInk", 13);
        Say("Updating rescans your library. Your image files stay in place.", "ValueInk", 13);
        CatalogDetails(candidate,More("Review changes and source"),previous:current.Set);
        ActionButton("Later", () => { });
        ActionButton("Update catalog", () =>
        {
            if (definitions==current) _ = ConfirmCatalog(candidate);
        }, "Primary");
    }

    internal async Task PreviewCatalog(string location, bool local)
    {
        catalogRefresh?.Cancel();
        ShowDialog("Checking catalog");
        Say("Reading and validating definitions…");
        CancelButton();
        using var operation = new CancellationTokenSource();
        previewSizes = operation;
        try
        {
            var candidate = local ? await Task.Run(()=>DefinitionStore.Local(location)) :
                await Store.Fetch(location, definitions, operation.Token);
            if (operation.IsCancellationRequested) return;
            if (candidate.Digest == definitions?.Digest && candidate.Url == definitions.Url)
            {
                CatalogDialog("Already up to date.");
                return;
            }
            if (candidate.Online && definitions is { } current && current.Url==candidate.Url)
            {
                OfferUpdate(current,candidate);
                return;
            }
            ShowDialog("Review distro catalog", 570);
            var titles = candidate.Set.ChangedFrom(Catalog.Current).Select(p=>p.Title).Distinct().ToArray();
            Say(candidate.Set.Full ? "Full distro catalog" :
                string.Join(", ",titles.Take(3)) + (titles.Length > 3 ? $" and {titles.Length-3} more" : ""), "Ink", 15, true);
            Say(candidate.Summary, "ValueInk", 13);
            Say(candidate.Online ? "Verify the publisher’s signing key before connecting. DiscShelf will ask before each update." :
                "Import only files you trust. These rules can change where DiscShelf looks for updates.", "WarnInk", 13);
            if (candidate.Online) Field("Signing key · SHA-256", candidate.Fingerprint);
            CatalogDetails(candidate, More("Review editions and sources"), preview:true, previous:Catalog.Current);
            Say("This replaces the previous custom catalog and rescans your library. No images will be installed or removed.", "Muted", 13);
            ActionButton("Back", () => CatalogDialog());
            ActionButton(candidate.Online ? "Connect" : "Apply catalog", () => _ = ConfirmCatalog(candidate), "Primary");
        }
        catch (Exception e)
        {
            if (!operation.IsCancellationRequested)
                CatalogDialog(e is OperationCanceledException ? "The catalog request timed out." : e.Message, local ? null : location);
        }
        finally { if (previewSizes == operation) previewSizes = null; }
    }

    async Task ConfirmCatalog(DefinitionSource? candidate)
    {
        catalogRefresh?.Cancel();
        try { await ApplyDefinitions(candidate); }
        catch (Exception e) { CatalogDialog("Couldn’t apply the catalog. " + e.Message); }
    }
}
