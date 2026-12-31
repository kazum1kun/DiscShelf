using System.Windows;
using System.Windows.Controls;

namespace DiscShelf;

internal partial class ImportMatch : UserControl
{
    static readonly ExploreEntry[] Projects = ExploreCatalog.Browse("ISO images")
        .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    readonly Row detected;
    Product[] editions = [];
    bool changing;

    internal Product? Choice { get; private set; }
    internal bool Ready => Editor.Visibility != Visibility.Visible || Edition.SelectedIndex > 0;
    internal event Action? Changed;

    internal ImportMatch(FileInfo info)
    {
        InitializeComponent();
        detected = new Row(new DiskFile(info.FullName, "", info.Name, info.Length, info.LastWriteTimeUtc));
        Distro.ItemsSource = Projects.Select(e => e.Title).Prepend("Choose a distro").ToArray();
        Distro.SelectionChanged += (_, _) => LoadEditions();
        Edition.SelectionChanged += (_, _) => { if (!changing) Preview(); };
        Preview();
    }

    void ChangeClick(object sender, RoutedEventArgs e)
    {
        if (Editor.Visibility == Visibility.Visible)
        {
            Editor.Visibility = Visibility.Collapsed;
            Preview();
            return;
        }
        Editor.Visibility = Visibility.Visible;
        int initial = Array.FindIndex(Projects, entry => entry.Editions.Contains(detected.Product)) + 1;
        if (Distro.SelectedIndex == initial) LoadEditions();
        else Distro.SelectedIndex = initial;
        Distro.Focus();
    }

    void LoadEditions()
    {
        changing = true;
        editions = Distro.SelectedIndex > 0 ? Projects[Distro.SelectedIndex - 1].Editions : [];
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
        Title.Text = unknown ? "Unrecognized ISO" : row.Title + "   ·   " + row.Detail;
        Source.Text = !Ready ? "Choose a distro or reset to use the filename." :
            unknown ? "You can import this image without a match." :
            Choice != null ? "Manual match   ·   Version unknown" :
            "Detected from filename" + (row.Local == "—" ? "" : "   ·   " + row.Local);
        Change.Content = editing ? "Reset" : unknown ? "Choose distro" : "Change";
        if (!Ready && editions.Length > 0)
        {
            // Show the project's logo while waiting for an explicit edition.
            Logo.Content = new Row(detected.File.WithMatch(editions[0]));
            Title.Text = editions[0].Title;
            Source.Text = "Choose the edition to import.";
        }
        Source.ToolTip = Choice == null ? null : "Review updates individually until you install a release with a known version.";
        Changed?.Invoke();
    }
}
