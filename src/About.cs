using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiscShelf;

public partial class MainWindow
{
    const string ProjectUrl = "https://kaze.moe/kaz/DiscShelf";
    const string AuthorUrl = "https://github.com/kazum1kun";

    void AboutClick(object sender, RoutedEventArgs e)
    {
        ShowDialog("About DiscShelf", 500);
        var assembly = typeof(MainWindow).Assembly;
        var author = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()!.Company;
        var header = new DockPanel { Margin = new Thickness(0, 3, 0, 14) };
        var logo = new Image { Source = Icon, Width = 64, Height = 64, Margin = new Thickness(0, 0, 15, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        header.Children.Add(logo);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = $"Version {Web.AppVersion}", FontSize = 16, FontWeight = FontWeights.SemiBold });
        info.Children.Add(new TextBlock { Text = "By " + author, FontSize = 14, Margin = new Thickness(0, 3, 0, 0) }.Tone("ValueInk"));
        header.Children.Add(info);
        Body.Children.Add(header);
        Say("Browse, update and manage boot images on your drives.");
        var links = new WrapPanel { Margin = new Thickness(0, 0, 0, 13) };
        Body.Children.Add(links);
        Link("Project on kaze.moe  ↗", () => OpenWeb(ProjectUrl), links);
        Link("GitHub · @kazum1kun  ↗", () => OpenWeb(AuthorUrl), links);

        Say("Acknowledgements", "Ink", 14, true);
        Say("Built with .NET and WPF. SharpZipLib handles archive extraction and CRC checks.", "ValueInk", 13);
        Say("Artwork and catalog data from the projects, Simple Icons, font-logos, DistroWatch and DistroScope.", "ValueInk", 13);
        var credits = More("Credits and licenses");
        Say("Names and logos belong to their respective owners. The project README lists individual artwork credits.", "Muted", 13, inPanel: credits);
        Link("Simple Icons  ↗", () => OpenWeb("https://github.com/simple-icons/simple-icons"), credits);
        Link("font-logos  ↗", () => OpenWeb("https://github.com/lukas-w/font-logos"), credits);
        Link("DistroWatch  ↗", () => OpenWeb("https://distrowatch.com/"), credits);
        Link("DistroScope release data  ↗", () => OpenWeb("https://www.distroscope.com/en/api/"), credits);
        string License(string name)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream("DiscShelf." + name)!);
            return reader.ReadToEnd().Trim();
        }
        Field("SharpZipLib · MIT", License("SharpZipLib-LICENSE.txt"), credits);
        Field("Simple Icons · CC0 1.0", License("Simple-Icons-LICENSE.md"), credits);
        ActionButton("Distro catalog…", () => CatalogDialog());
        ActionButton("Close", () => { }, "Primary");
    }
}
