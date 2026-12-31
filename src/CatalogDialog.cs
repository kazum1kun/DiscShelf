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
            if (current.Set.Revision == updated.Set.Revision) { catalogStatus = "Up to date."; return; }
            if (current.Set.Replacements.Any(pair =>
                !updated.Set.Replacements.TryGetValue(pair.Key, out var next) || next.Title != pair.Value.Title ||
                next.Edition != pair.Value.Edition || next.FixedIso != pair.Value.FixedIso))
            {
                catalogStatus = "The update changes or removes editions. Check now to review it.";
                return;
            }
            while (Working || checks != null || Shade.Visibility == Visibility.Visible)
                await Task.Delay(500, pending.Token);
            if (pending.IsCancellationRequested || definitions != current) return;
            await ApplyDefinitions(updated);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception e) { catalogStatus = "Couldn’t refresh. " + e.Message; }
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
        Say(definitions == null ? "Built-in catalog" : (definitions.Online ? "Online catalog" : "Imported catalog") +
            "   ·   " + definitions.Summary, "Ink", 14, true);
        Say("Import a JSON file or connect a signed catalog. DiscShelf checks connected catalogs at startup and keeps a copy for offline use.", "ValueInk", 13);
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

    void CatalogDetails(DefinitionSource source, Panel panel, bool preview=false)
    {
        if (source.Online) Field("Source", source.Url, panel);
        if (!preview && source.Fingerprint != "") Field("Signing key · SHA-256", source.Fingerprint, panel);
        Field("Editions and publishers", string.Join("\n", source.Set.Replacements.Values.Select(p=>
        {
            var rule = p.Definition!;
            var hosts = rule.GitHub != "" ? "github.com/" + rule.GitHub : string.Join(", ",
                new[]{rule.Download,rule.Checksum,rule.Folders,rule.Listing,p.Site}
                    .Where(url=>url!="").Select(url=>new Uri(url).Host).Distinct());
            return $"{p.Title} · {p.Edition}  —  {hosts}";
        })), panel);
    }

    internal async Task PreviewCatalog(string location, bool local)
    {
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
            ShowDialog("Review distro catalog", 570);
            var titles = candidate.Set.Replacements.Values.Select(p=>p.Title).Distinct().ToArray();
            Say(string.Join(", ",titles.Take(3)) + (titles.Length > 3 ? $" and {titles.Length-3} more" : ""), "Ink", 15, true);
            Say(candidate.Summary, "ValueInk", 13);
            Say(candidate.Online ? "Only connect a publisher you trust. Verify the signing key before accepting automatic updates." :
                "Import only files you trust. These rules can change where DiscShelf looks for updates.", "WarnInk", 13);
            if (candidate.Online) Field("Signing key · SHA-256", candidate.Fingerprint);
            CatalogDetails(candidate, More("Review editions and sources"), preview:true);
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
