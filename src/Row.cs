using System.Windows;
using System.Windows.Media;
using System.ComponentModel;

namespace DiscShelf;

public enum Mode { Pending, Update, Review, Different, Compare, Current, Site, Ahead, Present, Manual, Error, Trashed, Partial }

public sealed class Row : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public DiskFile File { get; private set; }
    internal Row Edited(DiskFile file)
    {
        // A pin or label does not invalidate a checksum or an in-flight lookup.
        // A change of edition must start with a completely fresh release.
        if (file.Product.Id != Product.Id || file.ManualMatch != File.ManualMatch) return new Row(file);
        File = file;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        return this;
    }
    public Product Product => File.Product;
    public bool Pinned => File.Pinned && !File.Trashed;
    public string Local => File.VersionLabel != "" ? File.VersionLabel :
        File.ManualMatch ? State == Mode.Current ? Latest : "Unknown" :
        File.BazziteBuild?.ToString("yyyy-MM-dd") ?? IsoNames.DisplayDate(File.Name) ?? Catalog.Pretty(Product, File.Version);
    public string Title => File.Partial ? "Unfinished transfer" : Product.Title;
    public string Detail { get; }
    public string ListDetail => cached != null && cached == Remote ? "On PC   ·   " + Detail : Detail;
    Release? cached;
    public void MarkDownloaded(Release release)
    {
        cached = release;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListDetail)));
    }
    public string Size => Library.Format(File.Length);
    public string Latest => File.Trashed ? File.Folder : Remote == null ? "—" :
        Remote.BazziteBuild is { } stamp ? stamp.ToString("yyyy-MM-dd") :
        Product.CompareContent && Remote.Size != null ? Library.Format(Remote.Size.Value) : Catalog.Pretty(Product, Remote.Version);
    public SolidColorBrush LatestInk => Palette.Get(State == Mode.Update ? "InfoInk" : Remote == null && !File.Trashed ? "HintInk" : "ValueInk");
    public FontWeight LatestWeight => IsUpdate ? FontWeights.SemiBold : FontWeights.Normal;
    public Release? Remote { get; private set; }
    public Mode State { get; private set; }
    public string? Error { get; private set; }
    public string? LastDigest { get; set; }
    public bool IsUpdate => !Pinned && (State is Mode.Update or Mode.Different || State == Mode.Review && Remote?.Available == true);
    // A Windows release can be available for manual import with no direct URL.
    public bool Bulk => !Pinned && State == Mode.Update && Remote is { Available: true, SingleOnly: false, Url.Length: > 0 };
    public bool WindowsUpdate => Remote?.Windows != null && IsUpdate;
    public bool CanInstall => !Pinned && (IsUpdate || State == Mode.Compare);
    public bool CanAddVersion => Remote?.Available == true && State is (Mode.Update or Mode.Different or Mode.Review or Mode.Compare);
    public bool Review => !Pinned && State is (Mode.Review or Mode.Compare or Mode.Error or Mode.Different);
    public bool CanVerify => Remote is { Available: true, Package: null, Review: null, AsVhd:false } &&
        (Remote.Windows != null ? File.Name.Equals(Remote.Name, StringComparison.OrdinalIgnoreCase) :
            File.ManualMatch || Product.CompareContent || File.Version == Remote.Version);
    public string Status => Pinned ? "Pinned" : State switch
    {
        Mode.Pending => "Checking",
        Mode.Update => "Update",
        Mode.Current => "Current",
        Mode.Present => "On drive",
        Mode.Different => "Different",
        Mode.Review => "Review",
        Mode.Site when Remote?.Snapshot==true => "Catalog build",
        Mode.Site => "Same release",
        Mode.Ahead => "Local newer",
        Mode.Compare => "Compare",
        Mode.Error => "Retry",
        Mode.Trashed => "Restore",
        Mode.Partial => "Discard",
        _ => "Manual"
    };
    public string Tip => Pinned && State != Mode.Error ? "Pinned · Excluded from updates." : State switch
    {
        Mode.Pending => "Contacting the publisher…",
        Mode.Present => "The latest version is in the same folder.",
        Mode.Update when Remote is { Windows: not null, Url: "" } =>
            "Choose a local ISO or paste a direct download link.",
        Mode.Update => "Review and update to " + Latest + ". " + Remote?.Note,
        Mode.Current when Remote?.Windows != null => LastDigest == null
            ? "Filename and size match. Verify the checksum to check the contents."
            : "Windows ISO checksum verified.",
        Mode.Current when Remote?.DistroScope!=null => LastDigest==null
            ? "Filename and size match the catalog." : "DistroScope checksum verified.",
        Mode.Current when Remote?.Package != null => "MemTest86 build matches. No publisher checksum.",
        Mode.Current when Remote?.AsVhd==true => "VHD build matches. The publisher checksum covers the archive.",
        Mode.Current when Remote?.Review!=null => "The version and file size match. " + Remote.Note,
        Mode.Current when LastDigest != null => "Verified against the published checksum.",
        Mode.Current when Remote?.BazziteBuild!=null => "Build date and size match. Verify the checksum to check the contents.",
        Mode.Current => "The filename matches the latest version.",
        Mode.Review when File.ManualMatch => "Manual match. Check the edition before replacing this image.",
        Mode.Different => "This file differs from the published image.",
        Mode.Compare when Product.Bazzite => "Build date unavailable. Compare SHA-256 before replacing this image.",
        Mode.Review or Mode.Site or Mode.Compare => Remote?.Note ?? "Check the publisher’s site.",
        Mode.Ahead => "The copy on your drive is newer.",
        Mode.Error => Error ?? "Could not check for updates. Click to retry.",
        Mode.Trashed => "Restore this image to its original folder.",
        Mode.Partial => "Remove an unfinished transfer.",
        _ => "Choose a file to replace this image. " + (Product.Site != "" ? "Open the publisher’s site in image details." : "")
    };
    public string InkKey => Pinned ? "InfoInk" : State switch
    {
        Mode.Update or Mode.Trashed => "InfoInk",
        Mode.Current => "GoodInk",
        Mode.Review or Mode.Different or Mode.Compare => "WarnInk",
        Mode.Error or Mode.Partial => "ErrorInk",
        _ => "NeutralInk"
    };
    public SolidColorBrush Ink => Palette.Get(InkKey);
    public SolidColorBrush Surface => Palette.Get(Pinned ? "InfoBg" : State switch
    {
        Mode.Update or Mode.Trashed => "InfoBg",
        Mode.Current => "GoodBg",
        Mode.Review or Mode.Different or Mode.Compare => "WarnBg",
        Mode.Error or Mode.Partial => "ErrorBg",
        _ => "NeutralBg"
    });
    public string StatusGlyph => Pinned ? "\uE718" : State switch
    {
        Mode.Update => "\uE896",
        Mode.Current => "\uE73E",
        Mode.Review or Mode.Different => "\uE946",
        Mode.Compare => "\uE9D9",
        Mode.Error => "\uE72C",
        Mode.Trashed => "\uE7A7",
        Mode.Partial => "\uE74D",
        Mode.Pending => "\uE9F5",
        Mode.Manual => "\uE8B7",
        _ => "\uE946"
    };

    public void Set(Release? remote = null, string? error = null)
    {
        Remote = remote;
        Error = error;
        if (File.Trashed) State = File.Partial ? Mode.Partial : Mode.Trashed;
        else if (!Product.Check) State = Mode.Manual;
        else if (error != null) State = Mode.Error;
        else if (remote == null) State = Mode.Pending;
        else if (File.ManualMatch)
            State = !CanVerify || LastDigest == null ? Mode.Review :
                LastDigest == remote.Hash ? Mode.Current : Mode.Different;
        else if (Product.Indexed is { } indexed)
            State = File.Name.Equals(indexed.Previous,StringComparison.OrdinalIgnoreCase) ? Mode.Update :
                remote.Size!=File.Length || LastDigest!=null && LastDigest!=remote.Hash ? Mode.Different : Mode.Current;
        else if (remote.Windows != null && (!remote.Available || remote.Version == "")) State = Mode.Review;
        else if (remote.Windows != null && File.Name.Equals(remote.Name, StringComparison.OrdinalIgnoreCase))
            State = remote.Size != File.Length || LastDigest != null && LastDigest != remote.Hash ? Mode.Different : Mode.Current;
        else if (remote.Windows != null && (File.Version == remote.Version ||
            remote.Version.StartsWith(File.Version + ".", StringComparison.OrdinalIgnoreCase) && Product.Id is "w11" or "w10" or "server"))
            State = Mode.Review;
        else if (remote.Package != null && File.Version == "") State = Mode.Review;
        else if (remote.Snapshot && Catalog.Compare(remote.Version,File.Version)<=0) State = Mode.Site;
        else if (remote.AsVhd && File.Version==remote.Version)
            State = remote.TargetSize!=null && remote.TargetSize!=File.Length ? Mode.Different : Mode.Current;
        else if (remote.Review!=null && File.Version==remote.Version)
            State = remote.Size==File.Length ? Mode.Current : Mode.Different;
        else if (Product.Bazzite && File.BazziteBuild is { } local && remote.BazziteBuild is { } latest)
        {
            State = local > latest ? Mode.Ahead : local < latest ? Mode.Update :
                remote.Size != File.Length || LastDigest != null && LastDigest != remote.Hash ? Mode.Different : Mode.Current;
        }
        else if (Product.CompareContent)
        {
            State = LastDigest != null ? (LastDigest == remote.Hash ? Mode.Current : Mode.Different) :
                remote.Size != null && remote.Size != File.Length ? Mode.Different : Mode.Compare;
        }
        else
        {
            int cmp = Catalog.Compare(remote.Version, File.Version);
            State = cmp > 0 ? (remote.Available && !remote.SingleOnly ? Mode.Update : Mode.Review) :
                cmp < 0 ? Mode.Ahead : remote.Available ? Mode.Current : Mode.Site;
            if (cmp == 0 && remote.Available && (remote.Package != null
                ? remote.Size != File.Length : LastDigest != null && LastDigest != remote.Hash)) State = Mode.Different;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public void MarkPresent(bool present)
    {
        if (present && CanAddVersion)
        {
            State = Mode.Present;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
        else if (!present && State == Mode.Present) Set(Remote);
    }

    public Geometry? Symbol { get; }
    public ImageSource? Picture { get; }
    public string Monogram { get; } = "";
    readonly Color originalBrand;
    public SolidColorBrush Brand { get; private set; } = null!;
    public SolidColorBrush Tint { get; private set; } = null!;
    internal void RefreshColors()
    {
        var color = Palette.Logo(originalBrand);
        Brand = new SolidColorBrush(color);
        // The navy details in this full-color mark disappear on dark surfaces.
        var tint = Palette.Dark && Product.Icon == "memtest86"
            ? Color.FromRgb(0xED, 0xE5, 0xD6)
            : Palette.Dark && Product.Icon is "pikaos" or "biglinux" or "q4os" or "gnomeos" or "fydeos"
                ? Color.FromRgb(222,233,244)
                : Color.FromArgb((byte)(Palette.Dark ? 34 : 23), color.R, color.G, color.B);
        Tint = new SolidColorBrush(tint);
        Brand.Freeze();
        Tint.Freeze();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
    public Row(DiskFile f)
    {
        File = f;
        var p = f.Product;
        string detail = p.Edition;
        if(p.Archive && !DiskImage.IsVhd(f.Name))
            detail=detail.Replace("Fixed VHD",p.Id=="steamdeck" ? "BZ2 archive" : "ZIP archive");
        if (p.Id=="unraid" && DiskImage.IsVhd(f.Name) && !f.Name.EndsWith("-bundled.vhd",StringComparison.OrdinalIgnoreCase))
            detail="Legacy VHD · Updates to bundled";
        if (p.Icon == "windows") detail = WindowsMedia.Parse(p, f.Name).Detail;
        var date = Regex.Match(f.Name, @"updated_([a-z]+)_(\d{4})", RegexOptions.IgnoreCase);
        if (date.Success && p.Icon != "windows") detail = detail.Split(" · ")[0] + " · " + System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(date.Groups[1].Value) + " " + date.Groups[2].Value;
        if (p.Id == "nob" && f.Name.Contains("-Official-")) detail = "Official · x86_64";
        if (p.Id == "ubuntu" && int.TryParse(f.Version.Split('.')[0], out int yr) && yr % 2 == 0 && f.Version.Contains(".04")) detail = "Desktop LTS · amd64";
        if (f.ManualMatch) detail = ExploreEntry.Label(p);
        if (p.Id == "other" || f.Trashed) detail = f.Partial ? "Incomplete" : f.Trashed ? f.Name : f.Folder + "  ·  " + p.Edition;
        Detail = detail;
        var logo = BrandIcon.Find(p.Icon);
        Symbol = logo?.Shape;
        Picture = logo?.Picture;
        if (logo == null)
            Monogram = f.Partial ? "…" : p.Id == "other" ? (DiskImage.IsVhd(f.Name) ? "VHD" : "ISO") : Title[..1];
        var brand = "#" + (p.Icon switch
        {
            "almalinux" => "303B56",
            "mxlinux" => "344B68",
            "linuxmint" => "539931",
            "popos" => "1E8A99",
            "manjaro" => "0D9375",
            "opensuse" => "448F23",
            "elementary" => "2683C4",
            "endeavouros" => "6950B5",
            "nobaralinux" => "396AB3",
            "truenas" => "147EA5",
            "solus" => "386790",
            _ => logo?.Color ?? "456584"
        });
        originalBrand = (Color)ColorConverter.ConvertFromString(brand);
        RefreshColors();
        Set();
    }
}
