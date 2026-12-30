using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.ComponentModel;

namespace DiscShelf;

public enum Mode { Pending, Update, Review, Different, Compare, Current, Site, Ahead, Manual, Error, Trashed, Partial }

public sealed class Row : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public DiskFile File { get; }
    public Product Product => File.Product;
    public string Local => Catalog.Pretty(Product, File.Version);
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
    public string Latest => File.Trashed ? File.Folder : Remote == null ? "—" : Product.Id.StartsWith("baz") && Remote.Size != null ? Library.Format(Remote.Size.Value) : Catalog.Pretty(Product, Remote.Version);
    public SolidColorBrush LatestInk => Palette.Get(State == Mode.Update ? "InfoInk" : Remote == null && !File.Trashed ? "HintInk" : "ValueInk");
    public FontWeight LatestWeight => IsUpdate ? FontWeights.SemiBold : FontWeights.Normal;
    public Release? Remote { get; private set; }
    public Mode State { get; private set; }
    public string? Error { get; private set; }
    public string? LastDigest { get; set; }
    public bool IsUpdate => State is Mode.Update or Mode.Different || (State == Mode.Review && Remote?.Available == true);
    public bool Bulk => State == Mode.Update && Remote is { Available: true, SingleOnly: false };
    public bool CanInstall => IsUpdate || State == Mode.Compare;
    public bool Review => State is Mode.Review or Mode.Compare or Mode.Error or Mode.Different;
    public bool CanVerify => Remote?.Available == true && (Product.Id.StartsWith("baz") || File.Version == Remote.Version);
    public string Status => State switch
    {
        Mode.Pending => "Checking",
        Mode.Update => "Update",
        Mode.Current => "Current",
        Mode.Different => "Different",
        Mode.Review => "Review",
        Mode.Site => "Same release",
        Mode.Ahead => "Local newer",
        Mode.Compare => "Compare",
        Mode.Error => "Retry",
        Mode.Trashed => "Restore",
        Mode.Partial => "Discard",
        _ => "Manual"
    };
    public string Tip => State switch
    {
        Mode.Pending => "Contacting the publisher…",
        Mode.Update => "Review and update to " + Latest + ". " + Remote?.Note,
        Mode.Current when LastDigest != null => "Verified against the published checksum.",
        Mode.Current => "The filename matches the latest version. Open details to verify the file.",
        Mode.Different => "The file differs from the published image. Review before replacing.",
        Mode.Review or Mode.Site or Mode.Compare => Remote?.Note ?? "Check the publisher’s site.",
        Mode.Ahead => "The local version is newer than the published version. Automatic downgrade is disabled.",
        Mode.Error => Error ?? "Could not check for updates. Click to retry.",
        Mode.Trashed => "Restore this image to its original folder.",
        Mode.Partial => "Remove an unfinished transfer.",
        _ => "Choose a file to replace this image. " + (Product.Site != "" ? "Open the publisher’s site in image details." : "")
    };
    public string InkKey => State switch
    {
        Mode.Update or Mode.Trashed => "InfoInk",
        Mode.Current => "GoodInk",
        Mode.Review or Mode.Different or Mode.Compare => "WarnInk",
        Mode.Error or Mode.Partial => "ErrorInk",
        _ => "NeutralInk"
    };
    public SolidColorBrush Ink => Palette.Get(InkKey);
    public SolidColorBrush Surface => Palette.Get(State switch
    {
        Mode.Update or Mode.Trashed => "InfoBg",
        Mode.Current => "GoodBg",
        Mode.Review or Mode.Different or Mode.Compare => "WarnBg",
        Mode.Error or Mode.Partial => "ErrorBg",
        _ => "NeutralBg"
    });
    public string StatusGlyph => State switch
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
        else if (Product.Id.StartsWith("baz"))
        {
            State = LastDigest != null ? (LastDigest == remote.Hash ? Mode.Current : Mode.Different) :
                remote.Size != null && remote.Size != File.Length ? Mode.Different : Mode.Compare;
        }
        else
        {
            int cmp = Catalog.Compare(remote.Version, File.Version);
            State = cmp > 0 ? (remote.Available && !remote.SingleOnly ? Mode.Update : Mode.Review) :
                cmp < 0 ? Mode.Ahead : remote.Available ? Mode.Current : Mode.Site;
            if (cmp == 0 && LastDigest != null && remote.Available && LastDigest != remote.Hash) State = Mode.Different;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public Geometry? Symbol { get; }
    public string Monogram { get; } = "";
    readonly Color originalBrand;
    public SolidColorBrush Brand { get; private set; } = null!;
    public SolidColorBrush Tint { get; private set; } = null!;
    internal void RefreshColors()
    {
        var color = Palette.Logo(originalBrand);
        Brand = new SolidColorBrush(color);
        Tint = new SolidColorBrush(Color.FromArgb((byte)(Palette.Dark ? 34 : 23), color.R, color.G, color.B));
        Brand.Freeze();
        Tint.Freeze();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
    sealed record Logo(string Color, string Path);
    static Dictionary<string, Logo> Logos()
    {
        using var json = typeof(Row).Assembly.GetManifestResourceStream("DiscShelf.Icons.json");
        var brands = JsonSerializer.Deserialize<Dictionary<string, Logo>>(json!)!;
        brands.Add("windows", new("1571CC", "M0 0 H11 V11 H0 Z M13 0 H24 V11 H13 Z M0 13 H11 V24 H0 Z M13 13 H24 V24 H13 Z"));
        return brands;
    }
    static readonly Dictionary<string, Logo> logos = Logos();
    public Row(DiskFile f)
    {
        File = f;
        var p = f.Product;
        string detail = p.Edition;
        if (p.Id == "vista") detail = "SP2 · " + (f.Name.Contains("x86") ? "x86" : "x64");
        var date = Regex.Match(f.Name, @"updated_([a-z]+)_(\d{4})", RegexOptions.IgnoreCase);
        if (date.Success) detail = detail.Split(" · ")[0] + " · " + System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(date.Groups[1].Value) + " " + date.Groups[2].Value;
        if (p.Id == "nob" && f.Name.Contains("-Official-")) detail = "Official · x86_64";
        if (p.Id == "ubuntu" && int.TryParse(f.Version.Split('.')[0], out int yr) && yr % 2 == 0 && f.Version.Contains(".04")) detail = "Desktop LTS · amd64";
        if (p.Id == "other" || f.Trashed) detail = f.Partial ? "Incomplete" : f.Trashed ? f.Name : f.Folder + "  ·  " + p.Edition;
        Detail = detail;
        string hex = p.Id switch
        {
            "fed" or "fedwork" => "29569A",
            "gentoo" => "66509D",
            "mx" => "344B68",
            "cach" => "127E80",
            "back" => "236D99",
            "baz" or "baznv" or "bazdeck" => "6650CE",
            "macrium" => "2C6DB0",
            "mem" => "B04A52",
            "gp" => "785EA0",
            "rescue" => "B74853",
            "debian" or "debdvd" => "B42857",
            _ => "456584"
        };
        if (logos.TryGetValue(p.Icon, out var logo))
        {
            try { Symbol = Geometry.Parse("F1 " + logo.Path); Symbol.Freeze(); } catch (FormatException) { }
            hex = logo.Color;
        }
        if (Symbol == null)
            Monogram = p.Id switch
            {
                "fed" or "fedwork" => "f",
                "baz" or "baznv" or "bazdeck" => "B",
                "mx" => "MX",
                "back" => "BB",
                "cach" => "C",
                "gentoo" => "G",
                "gp" => "GP",
                "macrium" => "M",
                "mem" => "86",
                "rescue" => "SR",
                "grml" => "gr",
                "other" => f.Partial ? "…" : "ISO",
                _ => Title[..1]
            };
        var brand = "#" + (p.Icon switch
        {
            "almalinux" => "303B56",
            "linuxmint" => "539931",
            "popos" => "1E8A99",
            "manjaro" => "0D9375",
            "opensuse" => "448F23",
            "elementary" => "2683C4",
            "endeavouros" => "6950B5",
            "nobaralinux" => "396AB3",
            "truenas" => "147EA5",
            "solus" => "386790",
            _ => hex
        });
        originalBrand = (Color)ColorConverter.ConvertFromString(brand);
        RefreshColors();
        Set();
    }
}
