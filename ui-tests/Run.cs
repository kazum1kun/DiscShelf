using System.Net;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DiscShelf;

// Offline WPF exercises compiled separately from the shipped app. Every image
// and download lives in a disposable test folder. Never call Library.Default.
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -16000, Left = -16000 };
        w.Loaded += async (_, _) =>
        {
            try { await w.Exercise(e.Args.Contains("--screenshots")); Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); Shutdown(1); }
        };
        w.Show();
    }
}

public partial class MainWindow
{
    sealed class Fake(byte[] data) : HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (++Calls == 2)
            {
                Second.SetResult();
                await Continue.Task.WaitAsync(ct);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req, Content = new ByteArrayContent(data) };
        }
    }

    public async Task Exercise(bool screenshots)
    {
        var work = Directory.CreateDirectory(Path.GetFullPath("work")).FullName;
        var root = Directory.CreateDirectory(Path.Combine(work, "ui-" + Guid.NewGuid().ToString("N"))).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(root, "Drive")).FullName;
        static void Test(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException("FAIL " + title);
            Console.WriteLine("PASS " + title);
        }
        static async Task Until(Func<bool> condition)
        {
            for (int i = 0; i < 600 && !condition(); i++) await Task.Delay(25);
            if (!condition()) throw new TimeoutException("WPF action did not finish");
        }
        async Task Capture(string name, FrameworkElement? part = null)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!screenshots) return;
            var ui = part ?? (FrameworkElement)Content;
            ui.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ui.ActualWidth), (int)Math.Ceiling(ui.ActualHeight), 96,96, PixelFormats.Pbgra32);
            if (part == null) bitmap.Render(ui);
            else
            {
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                    dc.DrawRectangle(new VisualBrush(ui), null, new Rect(0,0,ui.ActualWidth,ui.ActualHeight));
                bitmap.Render(drawing);
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(work, name + ".png"));
            encoder.Save(stream);
        }
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Run(string label) => Click(Actions.Children.OfType<Button>().Single(b => (string)b.Content == label));
        StackPanel Preferences() => Body.Children.OfType<Border>().Select(b=>b.Child).OfType<StackPanel>().Single();
        ComboBox Speed() => Preferences().Children.OfType<DockPanel>().Single().Children.OfType<ComboBox>().Single();
        CheckBox OptionBox(string label) => Preferences().Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>().Single(c=>(string)c.Content==label);
        void Toggle(CheckBox c)
        {
            c.IsChecked = !c.IsChecked;
            c.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        string Summary() => string.Join(" ", Body.Children.OfType<TextBlock>().Select(x=>x.Text));
        try
        {
            var bytes = new byte[6 * 1024 * 1024];
            System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(bytes, 32769);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var arch = new Release("2026.12.01", "archlinux-2026.12.01-x86_64.iso", "https://example.com/arch.iso", sha, Size:bytes.Length);
            var alpine = new Release("3.24.0", "alpine-virt-3.24.0-x86_64.iso", "https://example.com/alpine.iso", sha, Size:bytes.Length);
            var fake = new Fake(bytes);
            using var client = new HttpClient(fake);
            File.WriteAllText(Path.Combine(folder,"archlinux-2025.01.01-x86_64.iso"), "old arch");
            File.WriteAllText(Path.Combine(folder,"alpine-virt-3.22.0-x86_64.iso"), "old alpine");
            library = new Library(folder) { Client=client, DownloadFolder=Path.Combine(root,"Cache") };
            inventory = library.Scan();
            items = inventory.Images.Select(f=>new Row(f)).OrderBy(x=>x.Product.Id=="arch"?0:1).ToList();
            items[0].Set(arch); items[1].Set(alpine);
            BuildNav(); ShowDrive(); Refresh(); Controls(); Ready();
            ReviewUpdates([items[0]]);
            Test((string)Speed().SelectedItem == "12 MiB/s" && OptionBox("Verify download").IsChecked==true &&
                OptionBox("Verify drive copy").IsChecked==true,"Safe default controls");
            Speed().SelectedItem = "Unlimited";
            await Capture("settings12", (FrameworkElement)Preferences().Parent);
            Toggle(OptionBox("Verify download")); Toggle(OptionBox("Verify drive copy"));
            await Capture("skip12");
            Dismiss();
            Test(transferOptions == new TransferOptions(), "Dismissing a dialog does not silently change the settings");
            ReviewUpdates(items);
            Toggle(Body.Children.OfType<CheckBox>().Single(c=>c.Content.ToString()!.StartsWith("Keep previous")));
            await Capture("review12");
            Run("Update 2");
            await fake.Second.Task.WaitAsync(TimeSpan.FromSeconds(12));
            Test(Working && visible.Count==2 && items.Any(i=>i.File.Name==arch.Name && i.State==Mode.Current && i.LastDigest==sha)
                && items.Count(i=>i.File.Trashed)==1 && navigation["updates"].count.Text=="1" && navigation["trash"].count.Text=="1" &&
                BulkRows().Count==1,"First result, update count and Trash refreshed before second download");
            fake.Continue.SetResult();
            await Until(()=>Job.Text.StartsWith("Copying") && Bar.Value>0);
            Click(PauseTransfer);
            await Task.Delay(150);
            double held=Bar.Value;
            await Capture("paused12");
            await Capture("bar12", ProgressCard);
            await Task.Delay(330);
            Test(PauseLabel.Text=="Resume" && Rate.Text.Contains("Paused") && Bar.Value==held && Working, "Pause holds the live transfer");
            Click(PauseTransfer);
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(items.Count(r=>!r.File.Trashed && r.State==Mode.Current && r.LastDigest==sha)==2 &&
                items.Count(r=>r.File.Trashed)==2 && Summary().Contains("Drive copy verified"),"Resume completes batch and preserves verified state");
            Test(library.Client == client && library.DownloadFolder == Path.Combine(root,"Cache"), "Post-batch scan retains the active library session");
            Dismiss();
            var newer = arch with {Name="archlinux-2027.01.01-x86_64.iso", Version="2027.01.01", Url="https://example.com/other.iso", Hash=new string('0',64)};
            var row=items.Single(i=>i.File.Name==arch.Name);
            row.Set(newer); Refresh();
            ReviewUpdates([row]);
            Speed().SelectedItem="Unlimited";
            Toggle(OptionBox("Verify download")); Toggle(OptionBox("Verify drive copy"));
            Run("Download to PC only");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(row.ListDetail.StartsWith("On PC") && row.File.Name==arch.Name && Summary().Contains("Download verification skipped")
                && !Summary().Contains("Drive copy verified"),"PC-only list label, no false verification");
            Dismiss(); ReviewUpdates([row]);
            Test((string)Speed().SelectedItem=="Unlimited" && OptionBox("Verify download").IsChecked==false &&
                OptionBox("Verify drive copy").IsChecked==false, "Selections remembered during the session");
            Run("Update drive");
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(items.Any(i=>i.File.Name==newer.Name && i.LastDigest==null && i.State==Mode.Current) &&
                Summary().Contains("Download verification skipped") && Summary().Contains("Drive verification skipped") &&
                !Summary().Contains("verified") && fake.Calls==3,"Unlimited update uses cache and reports both skipped checks");
            Dismiss();
            var local=Path.Combine(root,"sample.img");
            File.WriteAllBytes(local,bytes);
            ReviewFile(null,local);
            Test(OptionBox("Verify drive copy").IsChecked==false && (string)Speed().SelectedItem=="Unlimited","Copy settings also in the Add image dialog");
            Speed().SelectedItem="6 MiB/s";
            Run("Copy to library");
            await Until(()=>Working && Bar.Value>0 && Job.Text.StartsWith("Copying"));
            Click(PauseTransfer);
            Click(Stop);
            await Until(()=>!Working && Shade.Visibility==Visibility.Visible);
            Test(!File.Exists(Path.Combine(folder,"sample.img")) && !items.Any(r=>r.File.Partial) &&
                !library.Pause.Paused && DialogTitle.Text=="Copy not completed","Cancel while paused cleans temporary copy");
        }
        finally
        {
            if (!Working && Path.GetDirectoryName(root)==work && Regex.IsMatch(Path.GetFileName(root), "^ui-[0-9a-f]{32}$"))
                Directory.Delete(root,true);
        }
    }
}
