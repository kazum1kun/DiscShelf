using System.Windows;
using System.Windows.Controls;

namespace DiscShelf;

internal partial class ImportMatch : UserControl
{
    readonly ExploreEntry[] projects;
    readonly bool vhd;
    internal static bool Supported(string name) => DiskImage.IsVhd(name) || name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase);
    readonly Row detected;
    readonly bool existing;
    Product[] editions = [];
    bool changing;

    internal Product? Choice { get; private set; }
    internal bool Ready => Editor.Visibility != Visibility.Visible || Edition.SelectedIndex > 0;
    internal event Action? Changed;

    internal ImportMatch(FileInfo info, Product? suggested=null) : this(new DiskFile(info.FullName, "", info.Name, info.Length, info.LastWriteTimeUtc), false)
    {
        if (suggested!=null && detected.Product.Id=="other" && !vhd) BeginEdit(suggested);
    }

    internal ImportMatch(DiskFile file, bool edit = true)
    {
        InitializeComponent();
        existing = edit;
        vhd = DiskImage.IsVhd(file.Name);
        projects = ExploreCatalog.Browse(vhd ? "Fixed VHDs" : "ISO images")
            .Concat(vhd ? [] : ExploreCatalog.Entries.Where(e=>e.LocalOnly))
            .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        detected = new Row(file with { Settings = ImageSettings.Default });
        Distro.ItemsSource = projects.Select(e => e.Title).Prepend("Choose a distro").ToArray();
        Distro.SelectionChanged += (_, _) => LoadEditions();
        Edition.SelectionChanged += (_, _) => { if (!changing) Preview(); };
        Preview();
        if (edit && ExploreCatalog.Supports(file.Product)) BeginEdit(file.Product);
    }

    void ChangeClick(object sender, RoutedEventArgs e)
    {
        if (Editor.Visibility == Visibility.Visible)
        {
            Editor.Visibility = Visibility.Collapsed;
            Preview();
            return;
        }
        BeginEdit(detected.Product);
        Distro.Focus();
    }

    void BeginEdit(Product product)
    {
        Editor.Visibility = Visibility.Visible;
        int initial = Array.FindIndex(projects, entry => entry.Editions.Contains(product)) + 1;
        if (Distro.SelectedIndex == initial) LoadEditions();
        else Distro.SelectedIndex = initial;
        if (product != detected.Product) Edition.SelectedIndex = Array.IndexOf(editions, product) + 1;
    }

    void LoadEditions()
    {
        changing = true;
        editions = Distro.SelectedIndex > 0 ? projects[Distro.SelectedIndex - 1].Editions : [];
        Edition.ItemsSource = editions.Select(ExploreEntry.Label).Prepend("Choose an edition").ToArray();
        Edition.SelectedIndex = editions.Length == 1 ? 1 : Array.IndexOf(editions, detected.Product) + 1;
        Edition.IsEnabled = editions.Length > 1;
        changing = false;
        Preview();
    }

    void Preview()
    {
        bool editing = Editor.Visibility == Visibility.Visible;
        var picked = editing && Ready ? editions[Edition.SelectedIndex - 1] : null;
        Choice = picked == detected.Product ? null : picked;
        var row = Choice == null ? detected : new Row(detected.File.WithMatch(Choice));
        bool unknown = row.Product.Id == "other";
        Logo.Content = row;
        Title.Text = unknown ? (vhd ? "Unrecognized VHD" : "Unrecognized ISO") : row.Title + "   ·   " + row.Detail;
        Source.Text = !Ready ? "Choose a distro or reset to use the filename." :
            unknown ? "Optional match" :
            Choice?.LocalOnly==true ? "Manual match · Local image only" :
            Choice != null ? existing ? "Manual match" : "Manual match   ·   Version unknown" :
            "Detected from filename" + (row.Local == "—" ? "" : "   ·   " + row.Local);
        Change.Content = editing ? "Reset" : unknown ? "Choose distro" : "Change";
        if (!Ready && editions.Length > 0)
        {
            // Show the project's logo while waiting for an explicit edition.
            Logo.Content = new Row(detected.File.WithMatch(editions[0]));
            Title.Text = editions[0].Title;
            Source.Text = "Choose the matching edition.";
        }
        Source.ToolTip = Choice == null || Choice.LocalOnly ? null : "Review updates individually until you install a release with a known version.";
        Changed?.Invoke();
    }
}
