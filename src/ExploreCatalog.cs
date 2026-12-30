namespace DiscShelf;

// Browse locally. Resolve an exact release only when someone chooses an edition.
internal sealed class ExploreEntry(string category, string summary, params string[] ids)
{
    public string Category { get; } = category;
    public string Summary { get; } = summary;
    public Product[] Editions { get; } = ids.Select(id => Catalog.Known.Single(p => p.Id == id)).ToArray();
    public string Title => Editions[0].Title;
    public string Icon => Editions[0].Icon;
    public Product? Match(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Editions[0];
        var terms=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        string project=Title+" "+Category+" "+Summary;
        return Editions.Where(p=>terms.All(term=>(project+" "+Label(p)).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p=>terms.Count(term=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault();
    }
    public static string Label(Product p) => p.Id is "ubuntu" or "ubserver" ? "LTS · " + p.Edition : p.Edition;
}

internal static class ExploreCatalog
{
    public static readonly ExploreEntry[] Entries =
    [
        new("Desktop", "A GNOME desktop with a long-term support release.", "ubuntu"),
        new("Desktop", "A familiar desktop with a choice of Cinnamon, MATE or Xfce.", "mint","mintmate","mintxfce"),
        new("Desktop", "Try GNOME Workstation or KDE Plasma from a live image.", "fedwork","fed"),
        new("Desktop", "Install a stable base over the network or from a full DVD.", "debian","debdvd"),
        new("Gaming", "A gaming desktop for PCs and handhelds. Choose your GPU or Deck.", "baz","baznv","bazdeck"),
        new("Desktop", "A rolling release with a hands-on, command-line installation.", "arch"),
        new("Desktop", "Describe a system in one configuration and rebuild it on another PC.", "nix"),
        new("Lightweight", "A compact base for servers, virtual machines and custom systems.", "standard","alpine","virt"),
        new("Desktop", "A desktop with separate downloads for NVIDIA and other graphics.", "pop","popnv"),
        new("Desktop", "An Arch-based desktop with a graphical installer.", "end"),
        new("Desktop", "An Arch-based desktop tuned for modern processors.", "cach"),
        new("Desktop", "A streamlined desktop built around Pantheon.", "elem"),
        new("Lightweight", "A Debian-based Xfce desktop with extra hardware support.", "mx"),
        new("Desktop", "A rolling desktop with KDE Plasma and graphical setup tools.", "man"),
        new("Desktop", "Install a fixed release of openSUSE from offline media.", "leap"),
        new("Desktop", "Follow rolling openSUSE snapshots with a DVD installer.", "tw"),
        new("Gaming", "A Fedora-based desktop focused on gaming and media creation.", "nob"),
        new("Desktop", "A live desktop featuring the Budgie environment.", "solus"),
        new("Lightweight", "A rolling Xfce desktop using runit for services.", "void"),
        new("Lightweight", "An Arch-based live system using OpenRC for services.", "artix"),
        new("Desktop", "Start a source-based Linux installation from a live desktop.", "gentoo"),
        new("Server", "A long-term support installer for headless machines.", "ubserver"),
        new("Server", "An enterprise Linux distribution with a full installation DVD.", "alma"),
        new("Server", "A BSD operating system for servers, networking and storage.", "free"),
        new("Server", "Host virtual machines and Linux containers on a dedicated server.", "pve"),
        new("Server", "Back up and restore Proxmox virtual machines and containers.", "pbs"),
        new("Server", "Build a dedicated network storage server with ZFS.", "true"),
        new("Security", "A privacy-focused live environment that uses Tor.", "tails"),
        new("Security", "A Debian-based installer for security testing and forensics.", "kali"),
        new("Security", "An Ubuntu-based desktop with security assessment tools.", "back"),
        new("Recovery", "Boot into a toolkit for filesystem repair and data recovery.", "rescue"),
        new("Recovery", "Inspect, resize and move disk partitions from a live desktop.", "gp"),
        new("Recovery", "A Debian-based live toolkit for system administration.", "grml")
    ];

    public static readonly string[] Categories = Entries.Select(e => e.Category).Distinct().Prepend("All").ToArray();
    static readonly Dictionary<string,Product> Products = Entries.SelectMany(e => e.Editions).ToDictionary(p => p.Id);
    public static bool Supports(Product product) => Products.GetValueOrDefault(product.Id) == product;
    public static bool CanAdd(Release release) => release.ExploreId is { } id &&
        Products.TryGetValue(id, out var product) && product.Matcher.IsMatch(release.Name) &&
        product.VersionOf(release.Name) == release.Version && release.Available &&
        release.Windows == null && release.Package == null && release.Hash.Length is 64 or 128;
}
