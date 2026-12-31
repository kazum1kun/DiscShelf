global using System.IO;
global using System.Net.Http;
global using System.Text.RegularExpressions;
using System.Globalization;

namespace DiscShelf;

public sealed record Product(string Id, string Title, string Edition, string Pattern, string Site, string Icon = "", bool Check = true)
{
    // Only the embedded catalog supplies native feed names and directory keys.
    internal IsoDefinition? Definition { get; init; }
    internal string Feed { get; init; } = Id;
    internal string Variant { get; init; } = "";
    internal bool Archive => Feed is "steamdeck" or "fyde" or "unraid";
    internal bool Bazzite => Feed is "baz" or "baznv" or "bazdeck";
    internal bool FixedIso => Definition?.Fixed ?? (Bazzite || Feed is "bluefin" or "aurora" or "raku" or "pepper");
    internal bool CompareContent => FixedIso || Feed == "nitrux";
    public Regex Matcher { get; } = new(@"^(?:" + Pattern + @")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    public string VersionOf(string name)
    {
        if (Definition?.Original is { } original && original.Matcher.IsMatch(IsoNames.PublisherName(name)))
            return original.VersionOf(name);
        var m = Matcher.Match(FixedIso ? IsoNames.PublisherName(name) : name);
        if (!m.Success) return "";
        string v = m.Groups["v"].Value, build = m.Groups["b"].Value;
        if (CompareContent) return "Stable";
        if (Id is "macrium") return v.Replace('_', '.');
        // A revision of 18.0 (18-r3) predates 18.1.
        if (Feed == "zorin" && !v.Contains('.') && build.Length>0) v += ".0";
        if (Feed == "gentoo") return v[..8] + "." + v[9..15];
        if (Icon == "windows") return WindowsMedia.Parse(this, name).Version;
        return build.Length > 0 ? v + "-" + build : v;
    }
}

public static class Catalog
{
    private const string PVE = "https://www.proxmox.com/en/downloads";
    private const string Fedora = "https://fedoraproject.org/";
    private const string Pop = "https://system76.com/download-pop/";
    private const string Bazzite = "https://bazzite.gg/";
    // Swap fully validated catalogs between scans. A failed download or parse
    // never changes the set the library and Explore are using.
    internal static DefinitionSet? Active { get; set; }
    public static Product[] Known => Active?.Known ?? BuiltIn;
    internal static readonly Product[] BuiltIn =
    [
        new("alma","AlmaLinux","DVD · x86_64", @"AlmaLinux-(?<v>\d+\.\d+)-x86_64-dvd\.iso","https://almalinux.org/get-almalinux/","almalinux"),
        new("alpine","Alpine Linux","Extended · x86_64", @"alpine-extended-(?<v>[\d.]+)-x86_64\.iso","https://alpinelinux.org/downloads/","alpinelinux"),
        new("standard","Alpine Linux","Standard · x86_64", @"alpine-standard-(?<v>[\d.]+)-x86_64\.iso","https://alpinelinux.org/downloads/","alpinelinux"),
        new("virt","Alpine Linux","Virtual · x86_64", @"alpine-virt-(?<v>[\d.]+)-x86_64\.iso","https://alpinelinux.org/downloads/","alpinelinux"),
        new("arch","Arch Linux","Live · x86_64", @"archlinux-(?<v>\d{4}\.\d\d\.\d\d)-x86_64\.iso","https://archlinux.org/download/","archlinux"),
        new("artix","Artix Linux","Community Qt · OpenRC", @"artix-community-qt-openrc-(?<v>\d{8})-x86_64\.iso","https://artixlinux.org/download.php","artixlinux"),
        new("baz","Bazzite","Stable · AMD / Intel", @"bazzite-stable-live-amd64\.iso",Bazzite,"bazzite"),
        new("baznv","Bazzite","Stable · NVIDIA Open", @"bazzite-nvidia-open-stable-live-amd64\.iso",Bazzite,"bazzite"),
        new("bazdeck","Bazzite","Stable · Deck", @"bazzite-deck-stable-live-amd64\.iso",Bazzite,"bazzite"),
        new("cach","CachyOS","Desktop · x86_64", @"cachyos-desktop-linux-(?<v>\d{6})\.iso","https://cachyos.org/download/","cachyos"),
        new("debian","Debian","Netinst · amd64", @"debian-(?<v>[\d.]+)-amd64-netinst\.iso","https://www.debian.org/distrib/","debian"),
        new("debdvd","Debian","DVD 1 · amd64", @"debian-(?<v>[\d.]+)-amd64-DVD-1\.iso","https://www.debian.org/distrib/","debian"),
        new("elem","elementary OS","Stable · amd64", @"elementaryos-(?<v>[\d.]+)-stable-amd64\.(?<b>\d{8})\.iso","https://elementary.io/","elementary"),
        new("end","EndeavourOS","Desktop · x86_64", @"EndeavourOS[_-][a-z0-9_-]+-(?<v>\d{4}\.\d{2}\.\d{2})\.iso","https://endeavouros.com/download/","endeavouros"),
        new("fed","Fedora","KDE Plasma Desktop", @"Fedora-KDE-Desktop-Live-(?<v>\d+-[\d.]+)\.x86_64\.iso",Fedora+"kde/","fedora"),
        new("fedwork","Fedora","Workstation · x86_64", @"Fedora-Workstation-Live(?:-x86_64)?-(?<v>\d+-[\d.]+)(?:\.x86_64)?\.iso",Fedora+"workstation/","fedora"),
        new("free","FreeBSD","Release DVD · amd64", @"FreeBSD-(?<v>\d+\.\d+)-RELEASE-amd64-dvd1\.iso","https://www.freebsd.org/where/","freebsd"),
        new("gentoo","Gentoo","LiveGUI · amd64", @"(?:gentoo-)?livegui-amd64-(?<v>\d{8}T\d{6}Z)\.iso","https://www.gentoo.org/downloads/","gentoo"),
        new("mint","Linux Mint","Cinnamon · 64-bit", @"linuxmint-(?<v>[\d.]+)-cinnamon-64bit\.iso","https://linuxmint.com/download.php","linuxmint"),
        new("mintmate","Linux Mint","MATE · 64-bit", @"linuxmint-(?<v>[\d.]+)-mate-64bit\.iso","https://linuxmint.com/download.php","linuxmint"),
        new("mintxfce","Linux Mint","Xfce · 64-bit", @"linuxmint-(?<v>[\d.]+)-xfce-64bit\.iso","https://linuxmint.com/download.php","linuxmint"),
        new("man","Manjaro","KDE Plasma · x86_64", @"manjaro-kde-(?<v>[\d.]+)-(?<b>\d+)-linux\d+\.iso","https://manjaro.org/products/download/x86/","manjaro"),
        new("mx","MX Linux","Xfce AHS · x64", @"MX-(?<v>[\d.]+)_Xfce[_-]ahs_x64\.iso","https://mxlinux.org/download-links/","mxlinux"),
        new("nix","NixOS","Graphical · x86_64", @"nixos-graphical-(?<v>\d+\.\d+\.\d+)\.[0-9a-f]+-x86_64-linux\.iso","https://nixos.org/download/","nixos"),
        new("nob","Nobara","Desktop · x86_64", @"Nobara-(?<v>\d+)-(?:Official|Desktop)-(?<b>\d{4}-\d\d-\d\d)\.iso","https://nobaraproject.org/download.html","nobaralinux"),
        new("leap","openSUSE Leap","Offline installer · x86_64", @"(?:openSUSE-)?Leap-(?<v>[\d.]+)-offline-installer-x86_64-Build(?<b>[\d.]+)\.install\.iso","https://get.opensuse.org/leap/","opensuse"),
        new("tw","openSUSE Tumbleweed","DVD · x86_64", @"openSUSE-Tumbleweed-DVD-x86_64-Snapshot(?<v>\d{8})-Media\.iso","https://get.opensuse.org/tumbleweed/","opensuse"),
        new("pop","Pop!_OS","Generic · amd64", @"pop-os_(?<v>\d+\.\d+)_amd64_generic_(?<b>\d+)\.iso",Pop,"popos"),
        new("popnv","Pop!_OS","NVIDIA · amd64", @"pop-os_(?<v>\d+\.\d+)_amd64_nvidia_(?<b>\d+)\.iso",Pop,"popos"),
        new("slack","Slackware","Install DVD · 64-bit", @"slackware64-(?<v>[\d.]+)-install-dvd\.iso","https://www.slackware.com/getslack/","slackware"),
        new("solus","Solus","Budgie", @"Solus-Budgie-Release-(?<v>\d{4}-\d\d-\d\d)\.iso","https://getsol.us/download/","solus"),
        new("ubuntu","Ubuntu","Desktop · amd64", @"ubuntu-(?<v>\d{2}\.\d{2}(?:\.\d+)?)-desktop-amd64\.iso","https://ubuntu.com/download/desktop","ubuntu"),
        new("ubserver","Ubuntu Server","Live installer · amd64", @"ubuntu-(?<v>\d{2}\.\d{2}(?:\.\d+)?)-live-server-amd64\.iso","https://ubuntu.com/download/server","ubuntu"),
        new("void","Void Linux","Xfce · x86_64", @"void-live-x86_64-(?<v>\d{8})-xfce\.iso","https://voidlinux.org/download/","voidlinux"),
        new("back","BackBox","Desktop · amd64", @"backbox-(?<v>[\d.]+)-desktop-amd64\.iso","https://linux.backbox.org/download/","backbox"),
        new("kali","Kali Linux","Installer · amd64", @"kali-linux-(?<v>\d{4}\.\d+)-installer-amd64\.iso","https://www.kali.org/get-kali/","kalilinux"),
        new("pbs","Proxmox Backup Server","Installer", @"proxmox-backup-server_(?<v>[\d.]+-\d+)\.iso",PVE,"proxmox"),
        new("pve","Proxmox VE","Installer", @"proxmox-ve_(?<v>[\d.]+-\d+)\.iso",PVE,"proxmox"),
        new("tails","Tails","DVD · amd64", @"tails-amd64-(?<v>[\d.]+)\.iso","https://tails.net/install/download-iso/","tails"),
        new("true","TrueNAS SCALE","Community · SCALE", @"TrueNAS-SCALE-(?<v>[\d.]+)\.iso","https://www.truenas.com/download/","truenas"),
        new("unraid","Unraid Installer","Bundled · Fixed VHD", UnraidInstaller.Pattern+@"(?:-bundled\.(?:vhd|img\.zip)|\.vhd)",UnraidInstaller.Site,"unraid"),
        new("unraid-online","Unraid Installer","Online · Fixed VHD", UnraidInstaller.Pattern+@"-online\.(?:vhd|img\.zip)",UnraidInstaller.Site,"unraid") { Feed="unraid" },
        new("unraid-iso","Unraid Installer ISO","Online · ISO", UnraidInstaller.Pattern+@"-online\.iso",UnraidInstaller.Site,"unraid"),
        new("gp","GParted Live","Live · amd64", @"gparted-live-(?<v>[\d.]+-\d+)-amd64\.iso","https://gparted.org/download.php","gparted"),
        new("grml","Grml","Full · amd64", @"grml-full-(?<v>\d{4}\.\d+)-amd64\.iso","https://grml.org/download/","grml"),
        new("macrium","Macrium Rescue","Custom rescue media", @"MacriumRescue[._-]*(?<v>[\d_]+)?\.iso","https://www.macrium.com/","macrium",false),
        new("mem","MemTest86","Free · UEFI ISO", @"memtest86(?:-iso)?(?:-v?(?<v>\d{1,4}(?:\.\d{1,6}){0,3}))?\.iso",MemTestPackage.IsoPage,"memtest86"),
        new("mem-vhd","MemTest86","Free · Fixed VHD", @"memtest86(?:-usb)?(?:-v?(?<v>\d{1,4}(?:\.\d{1,6}){0,3}))?\.vhd",MemTestPackage.UsbPage,"memtest86"),
        new("rescue","SystemRescue","Live · amd64", @"systemrescue-(?<v>[\d.]+)-amd64\.iso","https://www.system-rescue.org/Download/","systemrescue"),
        ..AdditionalImages.Products(),
        ..WindowsMedia.Products
    ];
    public static Product Identify(string name)
    {
        string original = IsoNames.PublisherName(name);
        var builtIn = BuiltIn.FirstOrDefault(p => p.Matcher.IsMatch(original));
        if (builtIn != null) return Active?.Replacements.GetValueOrDefault(builtIn.Id) ?? builtIn;
        return Active?.Identify(original) ??
            new Product("other", Path.GetFileNameWithoutExtension(name), Path.GetExtension(name).TrimStart('.').ToUpperInvariant() + " image", @"[^\\]+", "", "", false);
    }

    public static int Compare(string left, string right)
    {
        static long[] Parts(string s) => Regex.Matches(s, @"\d+").Select(x => long.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
        var a = Parts(left);
        var b = Parts(right);
        if (a.Length == 0 || b.Length == 0) throw new InvalidDataException("No comparable release number was found.");
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int diff = a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i));
            if (diff != 0) return diff;
        }
        return 0;
    }

    public static string Pretty(Product p, string v) => p.Feed switch
    {
        _ when p.Icon == "windows" => WindowsMedia.Display(v),
        "mem" or "mem-vhd" when v.Count(ch => ch == '.') == 2 => v[..v.LastIndexOf('.')] + " b" + v[(v.LastIndexOf('.') + 1)..],
        "gentoo" when v.Length >= 8 => v[..4] + "." + v[4..6] + "." + v[6..8],
        "tw" or "artix" or "void" or "calculate" or "oi" when v.Length == 8 => v[..4] + "." + v[4..6] + "." + v[6..],
        "cach" or "garuda" when v.Length == 6 => "20" + v[..2] + "." + v[2..4] + "." + v[4..],
        _ => v == "" ? "—" : v
    };
}
