namespace DiscShelf;

// Browse locally. Resolve an exact release only when someone chooses an edition.
internal sealed class ExploreEntry(string category, string family, string preferred, string summary,
    bool Added=false, bool NowDirect=false, Product[]? products=null)
{
    public string Category { get; } = category;
    public string Family { get; } = family;
    public string Summary { get; } = summary;
    public bool NewToExplore { get; } = Added;
    public bool NewlyDirect { get; } = NowDirect;
    public Product[] Editions { get; } = products ?? Group(preferred);
    public bool Archive => Editions[0].Archive;
    public bool MemTest => Editions[0].Id is "mem" or "mem-vhd";
    public static bool FixedVhd(Product product) => product.Archive || product.Id == "mem-vhd";

    // A single project can offer both an ISO and a fixed VHD. Keep the card,
    // search, cache badge and drive ownership scoped to the selected format.
    public ExploreEntry? ForFormat(bool vhd)
    {
        var choices = Editions.Where(p => FixedVhd(p) == vhd).ToArray();
        if (choices.Length == 0) return null;
        if (choices.Length == Editions.Length) return this;
        return new ExploreEntry(Category, Family, choices[0].Id, Summary, NewToExplore, NewlyDirect, choices);
    }
    static Product[] Group(string id)
    {
        var first = Catalog.BuiltIn.Single(p => p.Id == id);
        return [first, .. Catalog.BuiltIn.Where(p => p.Title == first.Title && p.Id != first.Id)];
    }
    public string Title => Editions[0].Title;
    public ProjectStats Stats => Community.For(Title);
    public string Icon => Editions[0].Icon;
    string Searchable => Title+" "+Category+" "+Family+" "+Summary;
    public Product? Match(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Editions[0];
        var terms=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        string project=Searchable;
        return Editions.Where(p=>terms.All(term=>(project+" "+Label(p)).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p=>terms.Count(term=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault();
    }
    public bool IsEditionSearch(string text) =>
        text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(term=>
            !Title.Contains(term,StringComparison.OrdinalIgnoreCase) &&
            Editions.Any(p=>Label(p).Contains(term,StringComparison.OrdinalIgnoreCase)) &&
            (!MemTest || Editions.Any(p=>!Label(p).Contains(term,StringComparison.OrdinalIgnoreCase))));
    public static string Label(Product p) => p.Id is "ubuntu" or "ubserver" ? "LTS · " + p.Edition : p.Edition;
}

internal static class ExploreCatalog
{
    internal static readonly ExploreEntry[] BuiltIn =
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
        new("Server", "Other systems", "unraid", "Install Unraid from a bundled disk or download the OS during setup."),
        new("Server", "Debian", "omv", "Turn a spare PC into a network file server with a web interface."),
        new("Security", "Debian", "tails", "A privacy-focused live environment that uses Tor."),
        new("Security", "Debian", "kali", "Choose a standard installer, net installer or Purple edition."),
        new("Security", "Ubuntu", "back", "An Ubuntu-based desktop with security assessment tools."),
        new("Security", "Debian", "parrot-home", "Choose a daily desktop or a dedicated security environment."),
        new("Security", "Other systems", "qubes", "Separate work, personal apps and untrusted files into virtual machines."),
        new("Recovery", "Independent", "mem", "Check RAM for memory errors with PassMark’s bootable diagnostic tool.", Added:true),
        new("Recovery", "Arch", "rescue", "Boot into a toolkit for filesystem repair and data recovery."),
        new("Recovery", "Debian", "gp", "Inspect, resize and move disk partitions from a live desktop."),
        new("Recovery", "Debian", "grml", "A full or compact live toolkit for system administration."),
        new("Recovery", "Debian", "clone", "Clone disks or save partition images for later restoration."),
        new("Recovery", "Ubuntu", "rescuezilla", "Back up or restore a disk using a graphical interface."),
        new("Desktop", "Arch", "omarchy", "An Arch desktop built around Hyprland and keyboard shortcuts.", Added:true),
        new("Desktop", "Ubuntu", "anduin-2.0", "A Windows-style GNOME desktop. Choose LTS or Fast Track.", Added:true),
        new("Desktop", "Arch", "pear", "A macOS-inspired Arch desktop with a dock and global menu.", Added:true),
        new("Desktop", "Independent", "aeryn", "Try the GNOME live session. The alpha installer cannot dual boot.", Added:true),
        new("Desktop", "Independent", "kdelinux", "KDE’s own Plasma system. Testing builds require individual review.", Added:true),
        new("Gaming", "Fedora", "raku-kde", "An image-based Fedora desktop with gaming tools and a choice of window managers.", Added:true),
        new("Lightweight", "Debian", "minios-xfce-standard", "A portable live desktop with minimal, standard and toolbox editions.", Added:true),
        new("Server", "Independent", "zima", "Build a home NAS for files, media and self-hosted applications.", Added:true),
        new("Desktop", "Fedora", "aurora-stable", "An image-based KDE desktop for everyday use. Choose your graphics hardware.", Added:true),
        new("Desktop", "Independent", "bluefin", "A GNOME desktop with an image-based system and developer tools.", Added:true),
        new("Gaming", "Arch", "chimera", "Boot a living room PC directly into a controller-friendly game library.", Added:true),
        new("Desktop", "Arch", "archcraft", "A minimalist Arch desktop with preconfigured window managers.", Added:true),
        new("Lightweight", "Debian", "puppy", "BookwormPup64 is a small live system that can run from memory.", Added:true),
        new("Lightweight", "Debian", "pepper-peppermint_debian-amd64", "An Xfce desktop on a Debian or Devuan base with few preinstalled apps.", Added:true),
        new("Lightweight", "Debian", "sparky-lxqt", "Choose a lightweight desktop on the stable Debian branch.", Added:true),
        new("Lightweight", "Ubuntu", "bodhi", "An Ubuntu base with the Moksha desktop and several kernel options.", Added:true),
        new("Lightweight", "Debian", "bunsen", "A Debian system with a ready-to-use Openbox window manager.", Added:true),
        new("Desktop", "Ubuntu", "rhino", "Rolling Ubuntu packages with a choice of Unicorn or Lomiri.", Added:true),
        new("Desktop", "Independent", "aosc", "An independent Linux desktop with its own package tools.", Added:true),
        new("Desktop", "Debian", "nitrux-mesa", "A desktop with separate Mesa and NVIDIA Open graphics images.", Added:true),
        new("Recovery", "Independent", "ventoy", "A bootable Ventoy installer. Adding this ISO does not repartition the drive.", Added:true),
        new("Gaming", "Debian", "pika-full", "A rolling gaming desktop for x86-64-v3 PCs. Pick the live desktop or network installer.", Added:true, NowDirect:true),
        new("Desktop", "Arch", "big-618", "A Brazilian desktop with a choice of Linux kernels.", Added:true, NowDirect:true),
        new("Lightweight", "Debian", "q4", "Try Plasma or Trinity live, or use the smaller installer on an older PC.", Added:true, NowDirect:true),
        new("Desktop", "Independent", "pcl-kde", "A rolling desktop with KDE, MATE or Xfce.", Added:true, NowDirect:true),
        new("Desktop", "Independent", "gnomeos", "Try the upstream GNOME desktop in a preview or nightly build.", Added:true, NowDirect:true),
        new("Gaming", "Arch", "steamdeck", "Recover or reinstall SteamOS on Steam Deck. Requires Valve’s license.", Added:true, NowDirect:true),
        new("Desktop", "Other systems", "fyde-iris", "A Chromium OS alternative for PCs with Intel or AMD graphics.", Added:true, NowDirect:true),
        new("Desktop", "Independent", "slack", "A traditional Linux system with a full 64-bit installation DVD.", Added:true, NowDirect:true)
    ];

    public static string PopularSource => $"DistroWatch  ·  Three-month page hit rank and reader ratings  ·  {Community.Date}";
    static readonly ExploreIndex Original = new(BuiltIn);
    static ExploreIndex Index => Catalog.Active?.Index ?? Original;
    public static ExploreEntry[] Entries => Index.Entries;
    public static readonly string[] Collections = ["All projects","New to Explore","Popular","Now direct","ISO images","Fixed VHDs"];
    public static IEnumerable<ExploreEntry> Browse(string? collection) => collection switch
    {
        "New to Explore" => Entries.Where(e=>e.NewToExplore),
        "Popular" => Index.Popular,
        "Now direct" => Entries.Where(e=>e.NewlyDirect),
        "ISO images" => Index.IsoEntries,
        "Fixed VHDs" => Index.VhdEntries,
        _ => Entries
    };

    public static string[] Categories => Index.Categories;
    public static string[] Families => Index.Families;
    static Dictionary<string,Product> Products => Index.Products;
    internal static Product? IsoEdition(string id) =>
        Products.TryGetValue(id, out var product) && !ExploreEntry.FixedVhd(product) ? product : null;
    internal static Product? ImageEdition(string id) => Products.GetValueOrDefault(id);
    public static bool Supports(Product product) => Products.GetValueOrDefault(product.Id) == product;
    public static bool CanAdd(Release release) => release.ExploreId is { } id &&
        Products.TryGetValue(id, out var product) && product.Matcher.IsMatch(release.Name) &&
        product.VersionOf(release.Name) == release.Version && release.Available &&
        release.Windows == null && (id is "mem" or "mem-vhd"
            ? release.Package is { } package && !release.AsVhd && package.Vhd == (id == "mem-vhd") && package.Matches(release)
            : release.Package == null && release.ValidImage);
}

internal sealed class ExploreIndex(ExploreEntry[] entries)
{
    public ExploreEntry[] Entries { get; } = entries;
    public string[] Categories { get; } = entries.Select(e=>e.Category).Distinct().Prepend("All").ToArray();
    public string[] Families { get; } = entries.Select(e=>e.Family).Distinct().Order().Prepend("All families").ToArray();
    public ExploreEntry[] IsoEntries { get; } = entries.Select(e=>e.ForFormat(false)).OfType<ExploreEntry>().ToArray();
    public ExploreEntry[] VhdEntries { get; } = entries.Select(e=>e.ForFormat(true)).OfType<ExploreEntry>().ToArray();
    public ExploreEntry[] Popular { get; } = entries.Where(e=>e.Stats.Rank!=null && e.Title==e.Stats.FeaturedTitle)
        .OrderBy(e=>e.Stats.Rank).Take(25).ToArray();
    public Dictionary<string,Product> Products { get; } = entries.SelectMany(e=>e.Editions).ToDictionary(p=>p.Id);
}
