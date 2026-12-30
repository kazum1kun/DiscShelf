namespace DiscShelf;

// Browse locally. Resolve an exact release only when someone chooses an edition.
internal sealed class ExploreEntry(string category, string family, string preferred, string summary)
{
    public string Category { get; } = category;
    public string Family { get; } = family;
    public string Summary { get; } = summary;
    public Product[] Editions { get; } = Group(preferred);
    static Product[] Group(string id)
    {
        var first = Catalog.Known.Single(p => p.Id == id);
        return [first, .. Catalog.Known.Where(p => p.Title == first.Title && p.Id != first.Id)];
    }
    public string Title => Editions[0].Title;
    public string Icon => Editions[0].Icon;
    public Product? Match(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Editions[0];
        var terms=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        string project=Title+" "+Category+" "+Family+" "+Summary;
        return Editions.Where(p=>terms.All(term=>(project+" "+Label(p)).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p=>terms.Count(term=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault();
    }
    public bool IsEditionSearch(string text) =>
        text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(term=>
            !Title.Contains(term,StringComparison.OrdinalIgnoreCase) &&
            Editions.Any(p=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)));
    public static string Label(Product p) => p.Id is "ubuntu" or "ubserver" ? "LTS · " + p.Edition : p.Edition;
}

internal static class ExploreCatalog
{
    public static readonly ExploreEntry[] Entries =
    [
        new("Desktop", "Ubuntu", "ubuntu", "A GNOME desktop with a long-term support release."),
        new("Desktop", "Ubuntu", "mint", "A familiar desktop with a choice of Cinnamon, MATE or Xfce."),
        new("Desktop", "Fedora", "fedwork", "Start with Workstation, KDE Plasma or one of the Fedora Spins."),
        new("Desktop", "Debian", "debian", "Try a live desktop or install Debian from a network image or DVD."),
        new("Gaming", "Fedora", "baz", "Choose a gaming desktop for your GPU or Steam Deck."),
        new("Desktop", "Arch", "arch", "A rolling release with a hands-on, command-line installation."),
        new("Desktop", "Ubuntu", "zorin-core", "A familiar layout for Windows users, with Lite and Education editions."),
        new("Desktop", "Ubuntu", "kubuntu", "An Ubuntu desktop with KDE Plasma and its suite of applications."),
        new("Gaming", "Arch", "garuda-dr460nized", "An Arch desktop with a dedicated gaming edition and tiling options."),
        new("Desktop", "Independent", "nix", "Define a system in one configuration and reproduce it on another PC."),
        new("Lightweight", "Independent", "standard", "A compact base for servers, virtual machines and custom systems."),
        new("Desktop", "Ubuntu", "pop", "Choose the image for your graphics hardware, including NVIDIA."),
        new("Desktop", "Arch", "end", "An Arch-based desktop with a graphical installer."),
        new("Desktop", "Arch", "cach", "An Arch system tuned for modern PCs, with a handheld edition."),
        new("Desktop", "Ubuntu", "elem", "A streamlined desktop built around Pantheon."),
        new("Lightweight", "Debian", "mx", "Debian with extra hardware support, KDE, Xfce or Fluxbox."),
        new("Desktop", "Arch", "man", "A rolling desktop with graphical tools for setup and maintenance."),
        new("Desktop", "openSUSE", "leap", "Install a fixed release of openSUSE from offline media."),
        new("Desktop", "openSUSE", "tw", "Follow rolling snapshots or try a live desktop before installing."),
        new("Gaming", "Fedora", "nob", "A gaming system for desktops, living room PCs and handhelds."),
        new("Desktop", "Independent", "solus", "An independent desktop with Budgie, GNOME, Plasma or Xfce."),
        new("Lightweight", "Independent", "void", "Choose a base system or Xfce with either glibc or musl."),
        new("Lightweight", "Arch", "artix", "An Arch alternative with OpenRC, runit, dinit or s6."),
        new("Desktop", "Gentoo", "gentoo", "Build a source-based system from a live desktop or minimal installer."),
        new("Lightweight", "Ubuntu", "xubuntu", "An Xfce desktop with a choice of standard or minimal software."),
        new("Lightweight", "Ubuntu", "lubuntu", "A compact Ubuntu desktop built around LXQt."),
        new("Desktop", "Ubuntu", "neon", "Try recent KDE Plasma releases on an Ubuntu base."),
        new("Desktop", "Debian", "lmde", "Linux Mint Debian Edition pairs Cinnamon with a Debian base."),
        new("Desktop", "Fedora", "fed-silverblue", "Image-based desktops with system rollbacks, including Silverblue and Kinoite."),
        new("Desktop", "Independent", "mageia-live-plasma", "A community desktop with a choice of live images or a classic installer."),
        new("Lightweight", "Debian", "antix-full", "A small live system for older hardware, available with or without a desktop."),
        new("Desktop", "Debian", "deepin", "Try the Deepin Desktop Environment and its integrated apps."),
        new("Desktop", "Fedora", "ultra", "A Fedora desktop with Plasma, GNOME, Niri or Xfce."),
        new("Desktop", "Ubuntu", "tuxedo", "A KDE Plasma desktop from the TUXEDO laptop team."),
        new("Desktop", "Debian", "vanilla", "An atomic desktop with a read-only system and containerized apps."),
        new("Desktop", "Ubuntu", "ubuntu-budgie", "A panel-based Budgie desktop with a sidebar for applets and notifications."),
        new("Desktop", "Ubuntu", "ubuntu-mate", "A classic two-panel desktop with the MATE application suite."),
        new("Desktop", "Ubuntu", "ubuntucinnamon", "Combine Ubuntu packages with the Cinnamon desktop."),
        new("Desktop", "Ubuntu", "ubuntu-unity", "Use the Unity launcher, global menus and keyboard-driven search."),
        new("Desktop", "Ubuntu", "ubuntukylin", "A UKUI desktop designed for Chinese-language users."),
        new("Desktop", "Ubuntu", "ubuntustudio", "A creative workstation for audio, video, photography and graphics."),
        new("Desktop", "Ubuntu", "edubuntu", "A classroom desktop with educational software for students and teachers."),
        new("Desktop", "Fedora", "fed-design_suite", "Explore software for design, music, science, teaching and games."),
        new("Lightweight", "Ubuntu", "lite", "An Xfce desktop with tools to help new Linux users get started."),
        new("Desktop", "Debian", "devuan-desktop-live", "Use Debian-style packages with a choice of init systems."),
        new("Desktop", "Debian", "siduction-kde", "A rolling desktop following Debian’s unstable branch."),
        new("Desktop", "Independent", "kaos", "A focused KDE Plasma system built around Qt applications."),
        new("Desktop", "Gentoo", "calculate-cld", "Get a preconfigured Gentoo-based desktop with binary packages."),
        new("Desktop", "Ubuntu", "trisquel-trisquel", "A desktop built with free software, including a lightweight Mini edition."),
        new("Server", "Ubuntu", "ubserver", "A long-term support installer for headless machines."),
        new("Server", "Enterprise Linux", "alma", "Choose a full enterprise Linux DVD, minimal image or network installer."),
        new("Server", "Enterprise Linux", "rocky-minimal", "Run an enterprise Linux server and track its installed major version."),
        new("Server", "Enterprise Linux", "centos-dvd1", "Follow a continuous stream of packages ahead of Red Hat Enterprise Linux."),
        new("Server", "Fedora", "fed-dvd", "Set up a server from a DVD or a compact network installer."),
        new("Server", "Fedora", "coreos", "A minimal, automatically updating host for container workloads."),
        new("Server", "openSUSE", "micro", "A container host with transactional updates and a read-only base."),
        new("Server", "BSD", "free", "A BSD operating system for servers, networking and storage."),
        new("Server", "BSD", "netbsd", "A portable Unix-like system with a CD or full DVD installer."),
        new("Desktop", "BSD", "ghost", "Try a FreeBSD-based live desktop with MATE or Xfce."),
        new("Desktop", "Other systems", "haiku", "Explore a BeOS-inspired desktop in the current 64-bit beta."),
        new("Desktop", "Other systems", "oi-gui", "Explore illumos with a live desktop or a text installer."),
        new("Server", "Debian", "pve", "Host virtual machines and Linux containers on a dedicated server."),
        new("Server", "Debian", "pbs", "Back up and restore Proxmox virtual machines and containers."),
        new("Server", "Debian", "pmg", "Filter spam and malware before mail reaches your server."),
        new("Server", "Debian", "pdm", "Manage multiple Proxmox environments from a central console."),
        new("Server", "Enterprise Linux", "xcp", "Run virtual machines on a dedicated Xen virtualization host."),
        new("Server", "Debian", "true", "Build a dedicated network storage server with ZFS."),
        new("Server", "Debian", "omv", "Turn a spare PC into a network file server with a web interface."),
        new("Security", "Debian", "tails", "A privacy-focused live environment that uses Tor."),
        new("Security", "Debian", "kali", "Choose a standard installer, net installer or Purple edition."),
        new("Security", "Ubuntu", "back", "An Ubuntu-based desktop with security assessment tools."),
        new("Security", "Debian", "parrot-home", "Choose a daily desktop or a dedicated security environment."),
        new("Security", "Other systems", "qubes", "Separate work, personal apps and untrusted files into virtual machines."),
        new("Recovery", "Arch", "rescue", "Boot into a toolkit for filesystem repair and data recovery."),
        new("Recovery", "Debian", "gp", "Inspect, resize and move disk partitions from a live desktop."),
        new("Recovery", "Debian", "grml", "A full or compact live toolkit for system administration."),
        new("Recovery", "Debian", "clone", "Clone disks or save partition images for later restoration."),
        new("Recovery", "Ubuntu", "rescuezilla", "Back up or restore a disk using a graphical interface.")
    ];

    public static readonly string[] Categories = Entries.Select(e => e.Category).Distinct().Prepend("All").ToArray();
    public static readonly string[] Families = Entries.Select(e => e.Family).Distinct().Order().Prepend("All families").ToArray();
    static readonly Dictionary<string,Product> Products = Entries.SelectMany(e => e.Editions).ToDictionary(p => p.Id);
    public static bool Supports(Product product) => Products.GetValueOrDefault(product.Id) == product;
    public static bool CanAdd(Release release) => release.ExploreId is { } id &&
        Products.TryGetValue(id, out var product) && product.Matcher.IsMatch(release.Name) &&
        product.VersionOf(release.Name) == release.Version && release.Available &&
        release.Windows == null && release.Package == null && release.Hash.Length is 64 or 128;
}
