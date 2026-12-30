using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DiscShelf;

internal enum Appearance { Auto, Light, Dark }

internal static class Palette
{
    // All application surfaces and status colors are paired here. Controls
    // reference the resource keys so an open dialog follows Windows too.
    static readonly (string Key, string Light, string Dark)[] Colors =
    [
        ("Canvas",     "#F5F7FA", "#0E1520"),
        ("Surface",    "#FFFFFF", "#172231"),
        ("Header",     "#F9FAFC", "#1C293A"),
        ("Panel",      "#F2F6FA", "#202F42"),
        ("Field",      "#FFFFFF", "#101A28"),
        ("Hover",      "#F3F8FB", "#203147"),
        ("Selection",  "#DFEEF9", "#2A405C"),
        ("Line",       "#DEE5EB", "#2B3B50"),
        ("Rule",       "#EAF0F4", "#263547"),
        ("Edge",       "#D5DEE7", "#3D5068"),
        ("ScrollThumb","#ABBACA", "#7186A0"),
        ("Track",      "#E3EBF0", "#304156"),
        ("Shade",      "#66102034", "#A003080E"),
        ("Sidebar",    "#152338", "#0B121E"),
        ("DriveCard",  "#20334B", "#19283B"),
        ("Ink",        "#18283E", "#EDF3FC"),
        ("ValueInk",   "#40516B", "#CAD7E9"),
        ("Muted",      "#607188", "#A2B5CE"),
        ("HintInk",    "#66758B", "#95AAC4"),
        ("HeadingInk", "#52647B", "#B5C7DE"),
        ("Teal",       "#087963", "#5AE1BE"),
        ("OnTeal",     "#FFFFFF", "#08342E"),
        ("DangerBg",   "#B63446", "#BD354E"),
        ("InfoInk",    "#2556BD", "#98C1FF"),
        ("InfoBg",     "#E8F0FF", "#203B61"),
        ("GoodInk",    "#087456", "#73E5BE"),
        ("GoodBg",     "#E2F6EE", "#173F38"),
        ("GoodEdge",   "#BDE2D6", "#295E54"),
        ("WarnInk",    "#89520E", "#FFCB81"),
        ("WarnBg",     "#FFF1D5", "#48361F"),
        ("ErrorInk",   "#AB263D", "#FF99AB"),
        ("ErrorBg",    "#FCE9EC", "#482432"),
        ("ErrorEdge",  "#F1CFD6", "#774052"),
        ("NeutralInk", "#58697D", "#B9CCE0"),
        ("NeutralBg",  "#EEF2F6", "#2B3A50"),
    ];

    public static bool Dark { get; private set; }
    public static void Install(bool dark)
    {
        Dark = dark;
        foreach (var (key, light, night) in Colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }

    public static SolidColorBrush Get(string key) => (SolidColorBrush)Application.Current.FindResource(key);
    public static T Tone<T>(this T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(TextElement.ForegroundProperty, key);
        return element;
    }

    // Lift darker logos toward white without changing their hue.
    public static Color Logo(Color color)
    {
        if (!Dark) return color;
        static byte Lift(byte value) => (byte)(value + (255 - value + 4) / 5);
        while (0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB < 0.39)
            color = Color.FromRgb(Lift(color.R), Lift(color.G), Lift(color.B));
        return color;
    }
}

public partial class MainWindow
{
    readonly string appearanceFile;
    readonly Func<bool> systemDark;
    Appearance appearance;
    HwndSource? source;
    bool? captionDark;

    static bool WindowsIsDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return false; }
    }

    internal static Appearance LoadAppearance(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length < 32)
                return File.ReadAllText(path).Trim() switch
                {
                    "Light" => Appearance.Light,
                    "Dark" => Appearance.Dark,
                    _ => Appearance.Auto
                };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Appearance.Auto;
    }
    bool UseDark => appearance == Appearance.Dark || (appearance == Appearance.Auto && systemDark());

    void ThemeChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string value } || !Enum.TryParse<Appearance>(value, out var choice)
            || choice == appearance) return;
        appearance = choice;
        ApplyAppearance();
        string temp = appearanceFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(appearanceFile)!);
            File.WriteAllText(temp, appearance.ToString());
            File.Move(temp, appearanceFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            Note("Theme applied for this session. Couldn’t save the preference.", true);
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    void ApplyAppearance()
    {
        bool dark = UseDark;
        if (Palette.Dark != dark)
        {
            Palette.Install(dark);
            foreach (var row in items) row.RefreshColors();
            if (view == "explore") RefreshExplore();
        }
        if (source != null && captionDark != dark)
        {
            captionDark = dark;
            int enabled = dark ? 1 : 0;
            const int immersiveDarkMode = 20;
            _ = DwmSetWindowAttribute(source.Handle, immersiveDarkMode, ref enabled, sizeof(int));
        }
    }

    IntPtr ThemeMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int settingsChanged = 0x001A, themeChanged = 0x031A;
        if (appearance == Appearance.Auto && message is settingsChanged or themeChanged)
            Dispatcher.InvokeAsync(ApplyAppearance);
        return IntPtr.Zero;
    }

    void InitializeAppearance()
    {
        (appearance switch { Appearance.Light => LightTheme, Appearance.Dark => DarkTheme, _ => AutoTheme }).IsChecked = true;
        SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(ThemeMessage);
            ApplyAppearance();
        };
        Closed += (_, _) => { source?.RemoveHook(ThemeMessage); source = null; };
    }
}
