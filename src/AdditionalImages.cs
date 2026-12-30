namespace DiscShelf;

// Editions sharing a release index still get distinct, anchored filename matchers.
// % is a literal publisher variant, escaped before it goes into a pattern.
internal static class AdditionalImages
{
    static IEnumerable<Product> Series(string feed, string title, string icon, string site, string pattern,
        params (string Key, string Label)[] editions) =>
        editions.Select(e => new Product(e.Key=="" ? feed : feed+"-"+e.Key.Trim('-').ToLowerInvariant(), title, e.Label,
            pattern.Replace("%", Regex.Escape(e.Key)), site, icon) { Feed=feed, Variant=e.Key });

    static Product Ubuntu(string key, string title, string label, string site, string icon, string type="desktop") =>
        new(key+(type=="desktop" ? "" : "-"+type),title,label,
            key+@"-(?<v>\d{2}\.(?:04|10)(?:\.\d+)?)-"+type+@"-amd64\.iso",site,icon)
            { Feed="flavor", Variant=key };

    const string Fedora = "https://fedoraproject.org/";
    const string Devuan = "https://www.devuan.org/get-devuan";
    const string Proxmox = "https://www.proxmox.com/en/downloads";

    public static Product[] Products() =>
    [
        Ubuntu("kubuntu","Kubuntu","KDE Plasma","https://kubuntu.org/getkubuntu/","kubuntu"),
        Ubuntu("xubuntu","Xubuntu","Xfce Desktop","https://xubuntu.org/download/","xubuntu"),
        Ubuntu("xubuntu","Xubuntu","Xfce Minimal","https://xubuntu.org/download/","xubuntu","minimal"),
        Ubuntu("lubuntu","Lubuntu","LXQt","https://lubuntu.me/downloads/","lubuntu"),
        Ubuntu("ubuntu-mate","Ubuntu MATE","MATE","https://ubuntu-mate.org/","ubuntumate"),
        Ubuntu("ubuntu-budgie","Ubuntu Budgie","Budgie","https://ubuntubudgie.org/","ubuntubudgie"),
        Ubuntu("ubuntu-unity","Ubuntu Unity","Unity","https://ubuntuunity.org/","ubuntuunity"),
        Ubuntu("ubuntucinnamon","Ubuntu Cinnamon","Cinnamon","https://ubuntucinnamon.org/","ubuntucinnamon"),
        Ubuntu("ubuntustudio","Ubuntu Studio","KDE Plasma","https://ubuntustudio.org/","ubuntustudio"),
        Ubuntu("ubuntukylin","Ubuntu Kylin","UKUI","https://www.ubuntukylin.com/","ubuntukylin"),
        Ubuntu("edubuntu","Edubuntu","GNOME","https://www.edubuntu.org/","edubuntu"),
        ..Series("zorin","Zorin OS","zorin","https://zorin.com/os/download/",
            @"Zorin-OS-(?<v>\d+(?:\.\d+)?)-%-64-bit(?:-r(?<b>\d+))?\.iso",
            ("Core","Core"),("Lite","Lite"),("Education","Education")),
        ..Series("trisquel","Trisquel","trisquel","https://trisquel.info/en/download",
            @"%_(?<v>\d+(?:\.\d+)+)_amd64\.iso",("trisquel","MATE"),("triskel","Triskel · KDE Plasma"),
            ("trisquel-mini","Mini · LXDE"),("trisquel-sugar","Sugar"),("trisquel-netinst","Net install")),
        new("tuxedo","TUXEDO OS","KDE Plasma", @"TUXEDO-OS-(?<v>\d{8})(?<b>\d{4})\.iso","https://os.tuxedocomputers.com/","tuxedocomputers"),
        new("neon","KDE neon","User Edition", @"neon-user-(?:desk-)?(?<v>\d{8}-\d{4})\.iso","https://neon.kde.org/download","kdeneon"),
        new("lite","Linux Lite","Xfce", @"linux-lite-(?<v>\d+(?:\.\d+)+)-64bit\.iso","https://www.linuxliteos.com/download.php","linuxlite"),

        ..Series("deblive","Debian","debian","https://www.debian.org/CD/live/",
            @"debian-live-(?<v>\d+(?:\.\d+)+)-amd64-%\.iso",
            ("gnome","Live · GNOME"),("kde","Live · KDE Plasma"),("xfce","Live · Xfce"),("cinnamon","Live · Cinnamon"),
            ("mate","Live · MATE"),("lxqt","Live · LXQt"),("lxde","Live · LXDE"),
            ("standard","Live · Standard"),("debian-junior","Live · Debian Junior")),
        new("lmde","LMDE","Cinnamon · 64-bit", @"lmde-(?<v>\d+)-cinnamon-64bit\.iso","https://linuxmint.com/download_lmde.php","linuxmint"),
        new("deepin","deepin","Community · DDE", @"deepin-desktop-community-(?<v>\d+(?:\.\d+)+)-amd64\.iso","https://www.deepin.org/en/","deepin"),
        new("vanilla","Vanilla OS","Stable · amd64", @"Vanilla-OS-(?<v>\d+(?:\.\d+)*)-stable-amd64\.(?<b>\d{8})\.iso","https://vanillaos.org/","vanillaos"),
        ..Series("devuan","Devuan","devuan",Devuan,@"devuan_[a-z]+_(?<v>\d+(?:\.\d+)+)_amd64_%\.iso",
            ("desktop-live","Desktop live"),("minimal-live","Minimal live"),("desktop","Desktop installer"),
            ("netinstall","Net install"),("server","Server installer")),
        ..Series("antix","antiX","antix","https://antixlinux.com/download/",
            @"antiX-(?<v>\d+(?:\.\d+)*)_x64-%\.iso",("full","Full"),("core","Core")),
        ..Series("mx","MX Linux","mxlinux","https://mxlinux.org/download-links/",
            @"MX-(?<v>\d+(?:\.\d+)+)_%_x64\.iso",("Xfce","Xfce · Standard"),("KDE","KDE Plasma"),("Fluxbox","Fluxbox")),
        ..Series("siduction","siduction","siduction","https://siduction.org/",
            @"siduction-(?<v>\d+(?:\.\d+)+)-[a-z0-9_]+-%-amd64-(?<b>\d{8}-?\d{4})\.iso",
            ("kde","KDE Plasma"),("lxqt","LXQt"),("xfce","Xfce"),("nox","No X"),("xorg","Xorg")),
        ..Series("parrot","Parrot OS","parrotsecurity","https://parrotsec.org/download/",
            @"Parrot-%-(?<v>\d+(?:\.\d+)+)_amd64\.iso",("home","Home"),("security","Security"),
            ("spin-hyprland","Hyprland"),("spin-lxqt","LXQt")),
        new("qubes","Qubes OS","Installer · x86_64", @"Qubes-R(?<v>\d+(?:\.\d+)+)-x86_64\.iso","https://www.qubes-os.org/downloads/","qubesos"),
        ..Series("kali","Kali Linux","kalilinux","https://www.kali.org/get-kali/",
            @"kali-linux-(?<v>\d{4}\.\d+)-%-amd64\.iso",("installer-netinst","Net installer"),("installer-purple","Purple")),

        ..Series("garuda","Garuda Linux","garudalinux","https://garudalinux.org/downloads",
            @"garuda-%-linux-(?:garuda|lts|zen)-(?<v>\d{6})\.iso",
            ("dr460nized","Dr460nized · KDE Plasma"),("dr460nized-gaming","Dr460nized Gaming"),("mokka","Mokka"),
            ("kde-lite","KDE Lite"),("gnome","GNOME"),("cinnamon","Cinnamon"),("xfce","Xfce"),("hyprland","Hyprland"),("sway","Sway"),("i3","i3")),
        ..Series("man","Manjaro","manjaro","https://manjaro.org/products/download/x86/",
            @"manjaro-%-(?<v>\d+(?:\.\d+)+)-(?<b>\d+)-linux\d+\.iso",("xfce","Xfce"),("gnome","GNOME")),
        new("cach-handheld","CachyOS","Handheld · x86_64", @"cachyos-handheld-linux-(?<v>\d{6})\.iso","https://cachyos.org/download/","cachyos")
            { Feed="cach",Variant="handheld" },
        ..Series("artix","Artix Linux","artixlinux","https://artixlinux.org/download.php",
            @"artix-%-(?<v>\d{8})-x86_64\.iso",("community-gtk-openrc","Community GTK · OpenRC"),("plasma-openrc","KDE Plasma · OpenRC"),
            ("xfce-openrc","Xfce · OpenRC"),("cinnamon-openrc","Cinnamon · OpenRC"),("lxqt-openrc","LXQt · OpenRC"),
            ("mate-openrc","MATE · OpenRC"),("lxde-openrc","LXDE · OpenRC"),("base-openrc","Base · OpenRC"),
            ("base-runit","Base · runit"),("base-dinit","Base · dinit"),("base-s6","Base · s6")),

        ..Series("fed","Fedora","fedora",Fedora+"spins/",@"Fedora-%-Live-(?<v>\d+-[\d.]+)\.x86_64\.iso",
            ("Xfce","Xfce"),("Cinnamon","Cinnamon"),("Budgie","Budgie"),("COSMIC","COSMIC"),("LXQt","LXQt"),
            ("LXDE","LXDE"),("MATE_Compiz","MATE + Compiz"),("i3","i3"),("Sway","Sway"),("MiracleWM","Miracle WM"),("SoaS","Sugar on a Stick")),
        new("fed-net","Fedora","Everything · Net install", @"Fedora-Everything-netinst-x86_64-(?<v>\d+-[\d.]+)\.iso",Fedora+"everything/","fedora") { Feed="fed" },
        ..Series("fed","Fedora Atomic","fedora",Fedora+"atomic-desktops/",@"Fedora-%-Installer-(?<v>\d+-[\d.]+)\.x86_64\.iso",
            ("Silverblue","Silverblue · GNOME"),("Kinoite","Kinoite · KDE Plasma"),("BudgieAtomic","Budgie Atomic"),
            ("CosmicAtomic","COSMIC Atomic"),("SwayAtomic","Sway Atomic")),
        ..Series("fed","Fedora Labs","fedora",Fedora+"labs/",@"Fedora-%-Live-(?<v>\d+-[\d.]+)\.x86_64\.iso",
            ("Design_suite","Design Suite"),("Jam_KDE","Jam · Audio"),("Astronomy_KDE","Astronomy"),("Scientific_KDE","Scientific"),
            ("Python-Classroom","Python Classroom"),("Games","Games"),("Security","Security Lab")),
        ..Series("fed","Fedora Server","fedora",Fedora+"server/",@"Fedora-Server-%-x86_64-(?<v>\d+-[\d.]+)\.iso",
            ("dvd","DVD"),("netinst","Net install")),
        new("coreos","Fedora CoreOS","Stable · Live", @"fedora-coreos-(?<v>\d+\.\d{8}\.\d+\.\d+)-live-iso\.x86_64\.iso",Fedora+"coreos/","fedora"),
        ..Series("ultra","Ultramarine","ultramarine","https://ultramarine-linux.org/download/",
            @"ultramarine%-(?<v>\d+)-live-anaconda-x86_64\.iso",("","KDE Plasma"),("-gnome","GNOME"),("-xfce","Xfce"),("-niri","Niri")),
        ..Series("nob","Nobara","nobaralinux","https://nobaraproject.org/download.html",
            @"Nobara-(?<v>\d+)-Steam-%-(?<b>\d{4}-\d\d-\d\d)\.iso",("HTPC","Steam · HTPC"),("Handheld","Steam · Handheld")),
        ..Series("alma","AlmaLinux","almalinux","https://almalinux.org/get-almalinux/",
            @"AlmaLinux-(?<v>\d+\.\d+)-x86_64-%\.iso",("minimal","Minimal"),("boot","Boot · Network")),
        ..Series("rocky","Rocky Linux","rockylinux","https://rockylinux.org/download",
            @"Rocky-(?<v>\d+\.\d+)(?:-(?<b>\d{8}\.\d+))?-x86_64-%\.iso",
            ("minimal","Minimal"),("boot","Boot · Network")),
        // The publisher names the DVD "dvd" on 9 and "dvd1" on 10.
        new("rocky-dvd1","Rocky Linux","DVD", @"Rocky-(?<v>\d+\.\d+)(?:-(?<b>\d{8}\.\d+))?-x86_64-dvd1?\.iso",
            "https://rockylinux.org/download","rockylinux") { Feed="rocky" },
        ..Series("centos","CentOS Stream","centos","https://www.centos.org/download/",
            @"CentOS-Stream-(?<v>\d+)-(?<b>\d{8}\.\d+)-x86_64-%\.iso",("dvd1","DVD"),("boot","Boot · Network")),

        ..Series("tw","openSUSE Tumbleweed","opensuse","https://get.opensuse.org/tumbleweed/",
            @"openSUSE-Tumbleweed-%-x86_64-Snapshot(?<v>\d{8})-Media\.iso",
            ("NET","Network installer"),("KDE-Live","Live · KDE Plasma"),("GNOME-Live","Live · GNOME"),("XFCE-Live","Live · Xfce")),
        new("micro","openSUSE MicroOS","DVD · x86_64", @"openSUSE-MicroOS-DVD-x86_64-Snapshot(?<v>\d{8})-Media\.iso",
            "https://microos.opensuse.org/","opensuse") { Feed="tw" },
        new("gentoo-min","Gentoo","Minimal installer", @"install-amd64-minimal-(?<v>\d{8}T\d{6}Z)\.iso","https://www.gentoo.org/downloads/","gentoo")
            { Feed="gentoo", Variant="install-amd64-minimal" },
        ..Series("calculate","Calculate Linux","calculate","https://www.calculate-linux.org/",
            @"%-(?<v>\d{8})-x86_64\.iso",("cld","KDE Plasma"),("cldc","Cinnamon"),("cldl","LXQt"),
            ("cldm","MATE"),("cldx","Xfce"),("cldxs","Xfce Scientific"),("cds","Directory Server"),("cls","Scratch")),
        ..Series("mageia","Mageia","mageia","https://www.mageia.org/en/",
            @"Mageia-(?<v>\d+)-%x86_64\.iso",("Live-Plasma-","Live · KDE Plasma"),("Live-GNOME-","Live · GNOME"),
            ("Live-Xfce-","Live · Xfce"),("","Classic installer")),
        new("kaos","KaOS","KDE Plasma", @"KaOS-(?<v>\d{4}\.\d{2})-x86_64\.iso","https://kaosx.us/download/","kaos"),
        ..Series("solus","Solus","solus","https://getsol.us/download/",
            @"Solus-%-Release-(?<v>\d{4}-\d\d-\d\d)\.iso",("GNOME","GNOME"),("Plasma","KDE Plasma"),("Xfce","Xfce")),
        new("nix-min","NixOS","Minimal · x86_64", @"nixos-minimal-(?<v>\d+\.\d+\.\d+)\.[0-9a-f]+-x86_64-linux\.iso","https://nixos.org/download/","nixos")
            { Feed="nix" },
        new("void-glibc","Void Linux","Base · glibc", @"void-live-x86_64-(?<v>\d{8})-base\.iso","https://voidlinux.org/download/","voidlinux") { Feed="void" },
        ..Series("void","Void Linux","voidlinux","https://voidlinux.org/download/",
            @"void-live-x86_64-musl-(?<v>\d{8})-%\.iso",("xfce","Xfce · musl"),("base","Base · musl")),

        ..Series("free","FreeBSD","freebsd","https://www.freebsd.org/where/",
            @"FreeBSD-(?<v>\d+\.\d+)-RELEASE-amd64-%\.iso",("disc1","Disc 1"),("bootonly","Boot only")),
        ..Series("netbsd","NetBSD","netbsd","https://www.netbsd.org/releases/",
            @"NetBSD-(?<v>\d+\.\d+)-amd64%\.iso",("","CD"),("-dvd","DVD")),
        ..Series("ghost","GhostBSD","ghostbsd","https://www.ghostbsd.org/download",
            @"GhostBSD-(?<v>\d+\.\d+\.R\d+\.\d+(?:p\d+)?)%\.iso",("","MATE"),("-XFCE","Xfce")),
        new("haiku","Haiku","Anyboot · x86_64", @"haiku-r(?<v>\d+beta\d+)-x86_64-anyboot\.iso","https://www.haiku-os.org/get-haiku/","haiku"),
        ..Series("oi","OpenIndiana","openindiana","https://www.openindiana.org/downloads/",
            @"OI-hipster-%-(?<v>\d{8})\.iso",("gui","Hipster · Live desktop"),("text","Text installer"),("minimal","Minimal installer")),

        ..Series("xcp","XCP-ng","xcpng","https://xcp-ng.org/",
            @"xcp-ng-(?<v>\d+\.\d+\.\d+)-(?<b>\d{8}(?:\.\d+)?)%\.iso",("","Full installer"),("-netinstall","Net install")),
        new("omv","openmediavault","NAS installer", @"openmediavault_(?<v>\d+(?:\.\d+)+)-amd64\.iso","https://www.openmediavault.org/download.html","openmediavault"),
        new("pmg","Proxmox Mail Gateway","Installer", @"proxmox-mail-gateway_(?<v>[\d.]+-\d+)\.iso",Proxmox,"proxmox") { Feed="pve" },
        new("pdm","Proxmox Datacenter Manager","Installer", @"proxmox-datacenter-manager_(?<v>[\d.]+-\d+)\.iso",Proxmox,"proxmox") { Feed="pve" },
        new("grml-small","Grml","Small · amd64", @"grml-small-(?<v>\d{4}\.\d+)-amd64\.iso","https://grml.org/download/","grml") { Feed="grml" },
        new("clone","Clonezilla Live","Stable · amd64", @"clonezilla-live-(?<v>[\d.]+-\d+)-amd64\.iso","https://clonezilla.org/clonezilla-live.php","clonezilla"),
        new("clone-alt","Clonezilla Live","Alternative · Ubuntu", @"clonezilla-live-(?<v>\d{8})-[a-z]+-amd64\.iso","https://clonezilla.org/clonezilla-live.php","clonezilla") { Feed="clone" },
        new("rescuezilla","Rescuezilla","Recommended · 64-bit", @"rescuezilla-(?<v>\d+(?:\.\d+)+)-64bit\.[a-z]+\.iso","https://rescuezilla.com/download","rescuezilla")
    ];
}
