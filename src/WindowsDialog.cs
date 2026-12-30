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
    static string DefaultDownloads()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        return SHGetKnownFolderPath(downloads, 0x4000, IntPtr.Zero, out var path) == 0
            ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    bool SharesWindowsTarget(Row row, Release release) => items.Any(r => r != row && !r.File.Trashed &&
        r.File.DirectoryName.Equals(row.File.DirectoryName, StringComparison.OrdinalIgnoreCase) &&
        r.Remote?.Name.Equals(release.Name, StringComparison.OrdinalIgnoreCase) == true);

    void ReviewWindows(Row row)
    {
        if (Working || library == null || row.Remote is not { Windows: { } source, Available: true } release) return;
        var lib = library;
        bool current = row.State == Mode.Current;
        bool cached = File.Exists(lib.PcFile(release));
        bool direct = release.Url != "";
        var folder = row.File.DirectoryName;
        var destination = Path.Combine(folder, release.Name);
        bool conflict = !row.File.FullName.Equals(destination, StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(destination) || Directory.Exists(destination));
        bool shared = SharesWindowsTarget(row, release);

        ShowDialog(current ? "Download " + row.Title : "Update " + row.Title, 635);
        Say(row.Detail + "    ·    " + (current ? row.Latest : row.Local + "  →  " + row.Latest) +
            "    ·    " + Library.Format(release.Size!.Value), "ValueInk", 14, true);
        if (!current) Field("Selected image  ·  " + row.File.Folder, row.File.Name);
        Field("Windows ISO", release.Name);
        if (conflict) Say("This target name already exists in the folder. The existing files will be kept. You can still download to your PC.", "WarnInk", 13, true);
        else if (shared && !current) Say("Another Windows image in this folder points to the same ISO. Only the selected image will be replaced.", "WarnInk", 13, true);

        string? file = null;
        var downloads = BrowserDownloads ?? DefaultDownloads();
        var link = new TextBox { Padding = new Thickness(9,6,9,6), FontSize = 13, MaxLength = 8192,
            Margin = new Thickness(0,0,0,7), IsUndoEnabled = false };
        AutomationProperties.SetName(link, "Direct HTTPS download link");
        if (cached) Say("The ISO is already in DiscShelf’s PC downloads. It will be checked again before use.", "GoodInk", 13);
        else
        {
            var alternatives = new List<UIElement>();
            if (direct)
            {
                var host = new Uri(release.Url).Host;
                Say("Direct download    ·    " + (host == "archive.org" ? "Internet Archive (archive.org)" : host), "GoodInk", 14, true);
                Button? toggle = null;
                toggle = Link("Other download options", () =>
                {
                    bool expand = link.Visibility == Visibility.Collapsed;
                    foreach (var element in alternatives) element.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                    if (!expand) link.Clear();
                    toggle!.Content = expand ? "Use the default mirror" : "Other download options";
                });
            }
            else Say(!conflict && !current
                ? "Complete the site’s browser check. Save the ISO to Downloads and return here, or paste a direct file link below."
                : "Complete the site’s browser check, then paste the direct file link below to save a verified PC copy.", "ValueInk", 13);
            int start = Body.Children.Count;
            if (source.FilePage != "")
                Link("Open " + new Uri(source.FilePage).Host + " download page  ↗", () => OpenWeb(source.FilePage));
            Link("Get a direct link from NTriver  ↗", () => OpenWeb(source.LinkGenerator(release.Name)));
            Say(direct ? "Alternative direct HTTPS link (optional)" : "Direct HTTPS download link", "Muted", 12, true);
            Body.Children.Add(link);
            if (direct)
                foreach (var element in Body.Children.Cast<UIElement>().Skip(start))
                {
                    alternatives.Add(element);
                    element.Visibility = Visibility.Collapsed;
                }
        }
        var selectedFile = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Margin = new Thickness(0,0,0,6), Visibility = Visibility.Collapsed }.Tone("ValueInk");
        Body.Children.Add(selectedFile);
        Say("DiscShelf checks the file size and SHA-256 against files.rg-adguard.net before writing to the drive. These are third-party sources.", "Muted", 12);
        Link("View the checksum record  ↗", () => OpenWeb(source.Reference));
        bool canWrite = !current && !conflict && row.CanInstall;
        if (canWrite)
        {
            try { lib.CheckSpace(release.Size.Value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Say(ex.Message + " You can still download to this PC.", "WarnInk", 13); canWrite = false; }
        }
        var settings = canWrite ? TransferSettings(false) : null;
        var keep = canWrite ? Option("Keep previous image in Trash", true) : null;
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Margin = new Thickness(0,4,0,0) }.Tone("ErrorInk");
        Body.Children.Add(error);
        string? url = null;
        void StartJob(bool pcOnly)
        {
            if (row.Remote != release || library != lib) { Alert("Release changed", "Reopen the image to review its current release."); return; }
            if (!pcOnly) settings?.Invoke();
            _ = Install([(row, release)], keep?.IsChecked != false, pcOnly, windowsLink:url, windowsFile:file);
        }
        CancelButton();
        var browse = ActionButton("Choose ISO…", null);
        browse.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;
        var pc = ActionButton("Download to PC only", () => StartJob(true), canWrite ? "" : "Primary");
        var apply = ActionButton("Update drive", () => StartJob(false), "Primary");
        apply.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;
        void RefreshSource()
        {
            string text = link.Text.Trim();
            url = null;
            error.Text = "";
            if (text != "" && file == null)
            {
                try { url = WindowsMedia.DirectLink(text, source); }
                catch (InvalidDataException e) { error.Text = e.Message; }
            }
            bool ready = text == "" ? direct || cached : url != null;
            pc.IsEnabled = ready && file == null;
            apply.IsEnabled = canWrite && (ready || file != null);
            selectedFile.Text = file == null ? "" : "Selected ISO on this PC   ·   " + file;
            selectedFile.Visibility = file == null ? Visibility.Collapsed : Visibility.Visible;
            browse.Content = file == null ? "Choose ISO…" : "Clear selection";
            link.IsEnabled = file == null;
        }
        link.TextChanged += (_, _) => RefreshSource();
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
            if (ignoreDownloads || file != null || link.Text.Trim() != "" || !Path.IsPathFullyQualified(downloads) ||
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
