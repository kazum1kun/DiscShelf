using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DiscShelf;

public partial class MainWindow
{
    static readonly int[] Speeds = [6, 12, 24, 48, 0];
    string TransferFile => Path.Combine(Path.GetDirectoryName(appearanceFile)!, "transfers.json");

    static TransferOptions LoadTransfers(string file)
    {
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length <= 1024 &&
                JsonSerializer.Deserialize<TransferOptions>(File.ReadAllText(file)) is { } options &&
                Speeds.Contains(options.SpeedMiB)) return options;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    void TransferDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (Working) return;
        ShowDialog("Transfer settings", 550);
        var read = TransferEditor(Body,true);
        CancelButton();
        ActionButton("Save", () =>
        {
            var options = read();
            string file = TransferFile;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonSerializer.Serialize(options));
                    File.Move(temp,file,true);
                }
                finally { File.Delete(temp); }
                transferOptions = options;
                if (library!=null) library.Options = options;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Alert("Couldn’t save transfer settings", ex.Message); }
        }, "Primary");
    }

    Action TransferSettings(Panel advanced, bool downloads, bool memTest = false, bool windows = false, bool pcOnly = false, bool indexed = false)
    {
        var read = TransferEditor(advanced, downloads, memTest, windows, pcOnly, indexed);
        return () => library!.Options = read();
    }

    Func<TransferOptions> TransferEditor(Panel destination, bool downloads, bool memTest = false, bool windows = false, bool pcOnly = false, bool indexed = false)
    {
        var panel = new StackPanel();
        var choices = new WrapPanel();
        panel.Children.Add(choices);
        var options = Speeds;
        var box = new ComboBox
        {
            ItemsSource = options.Select(i => i == 0 ? "Unlimited" : i + " MiB/s").ToArray(),
            SelectedIndex = Array.IndexOf(options, transferOptions.SpeedMiB),
            FontSize = 13, Padding = new Thickness(8, 4, 8, 4), MinWidth = 106,
            ToolTip = "Limits writing and reading the drive."
        };
        System.Windows.Automation.AutomationProperties.SetName(box, "Drive speed limit");
        choices.Children.Add(new TextBlock { Text = "Drive speed", FontWeight = FontWeights.SemiBold, FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,9,0) });
        box.Margin = new Thickness(0,0,7,0);
        choices.Children.Add(box);
        if (pcOnly) choices.Children.Clear();
        CheckBox CheckOption(string label, bool enabled, string hint)
        {
            var c = new CheckBox { Content = label, IsChecked = enabled, ToolTip = hint, FontSize = 13,
                Margin = new Thickness(10, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
            choices.Children.Add(c);
            return c;
        }
        var checkDownload = downloads ? CheckOption(indexed ? "Verify other downloads" : windows ? "Verify non-Windows downloads" : "Verify download", transferOptions.VerifyDownload,
            memTest ? "Check the MemTest86 ZIP CRC and compare the PC file to the extracted image. Other images use publisher checksums."
                    : "Check downloaded and cached PC files against the publisher’s checksum.") : null;
        var checkDrive = CheckOption("Verify drive copy", transferOptions.VerifyCopy,
            "Read the saved image back from the drive and compare it to the source before replacement.");
        if (pcOnly) choices.Children.Remove(checkDrive);
        var hint = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        Body.Children.Add(hint);
        void Explain()
        {
            bool skipDownload = checkDownload?.IsChecked == false;
            bool skipCopy = !pcOnly && checkDrive.IsChecked == false;
            hint.Tone("WarnInk");
            hint.Visibility = Visible(skipDownload || skipCopy);
            hint.Text = (skipDownload, skipCopy) switch
            {
                (true, true) when indexed => "Only indexed downloads are checked. Drive checks are off.",
                (true, false) when indexed => "Only indexed downloads are checked before copying.",
                (true, true) when windows => "Only Windows downloads are checked. Drive checks are off.",
                (true, false) when windows => "Only Windows downloads are checked before copying.",
                (true, true) => "Download and drive verification are off.",
                (true, false) => "Download verification is off.",
                (false, true) => "Drive verification is off.",
                _ => ""
            };
        }
        void Changed(object sender, RoutedEventArgs e) => Explain();
        if (checkDownload != null) { checkDownload.Checked += Changed; checkDownload.Unchecked += Changed; }
        checkDrive.Checked += Changed;
        checkDrive.Unchecked += Changed;
        Explain();
        var card = new Border { Child = panel, Padding = new Thickness(12, 9, 12, 10),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 4, 0, 6) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        if (choices.Children.Count!=0) destination.Children.Insert(0,card);
        return () => new(options[box.SelectedIndex], checkDownload?.IsChecked ?? transferOptions.VerifyDownload,
            checkDrive.IsChecked == true);
    }

    // Keep alternatives in the same keyboard-accessible menu, including when a
    // drive action is unavailable but saving to the PC is still possible.
    void TransferActions(Button primary, bool requiresConsent, params MenuItem?[] alternatives)
    {
        var menu = new ContextMenu { Placement=PlacementMode.Bottom, MinWidth=184 };
        foreach (var choice in alternatives.OfType<MenuItem>()) menu.Items.Add(choice);
        var arrow = ActionButton("More  ▾", () => menu.IsOpen = true, close:false);
        arrow.ContextMenu = menu;
        menu.PlacementTarget = arrow;
        AutomationProperties.SetName(arrow,"More actions");
        arrow.ToolTip = "More actions";
        void RefreshButtons()
        {
            bool available = primary.IsEnabled;
            bool split = available && menu.Items.OfType<MenuItem>().Any(i=>i.IsEnabled);
            foreach (var item in menu.Items.OfType<MenuItem>()) item.Visibility=Visible(item.IsEnabled);
            primary.Visibility=Visible(available || requiresConsent);
            arrow.Visibility=Visible(menu.Items.OfType<MenuItem>().Any(i=>i.IsEnabled));
            primary.Tag=split ? "SplitMain" : null;
            arrow.Tag=split ? "SplitArrow" : null;
            arrow.Content=split ? "▾" : "More  ▾";
            arrow.Margin=new Thickness(split ? 1 : 7,4,0,0);
            arrow.Padding=new Thickness(split ? 10 : 14,5,split ? 10 : 14,5);
            arrow.Style=(Style)FindResource(split || !available && !requiresConsent ? "Primary" : typeof(Button));
        }
        primary.IsEnabledChanged+=(_,_)=>RefreshButtons();
        foreach (var item in menu.Items.OfType<MenuItem>()) item.IsEnabledChanged+=(_,_)=>RefreshButtons();
        RefreshButtons();
    }

    void MoreActions(params MenuItem?[] alternatives)
    {
        var more=ActionButton("More  ▾", null);
        var menu = new ContextMenu { PlacementTarget=more,Placement=PlacementMode.Bottom,MinWidth=184 };
        foreach (var item in alternatives.OfType<MenuItem>()) menu.Items.Add(item);
        more.ContextMenu=menu;
        more.Visibility=Visible(menu.Items.Count>0);
        more.Click+=(_,_)=>menu.IsOpen=true;
    }

    void InstalledActions(Row row, params MenuItem?[] alternatives)
    {
        MoreActions(alternatives);
        ActionButton("Show in library",()=>ShowInLibrary(row),"Primary");
    }

    static MenuItem DownloadChoice(Action action) => MenuChoice("Download to PC only", action);
}
