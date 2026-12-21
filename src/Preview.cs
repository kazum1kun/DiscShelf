#if DEBUG
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.Json;
namespace DiscShelf;

public partial class MainWindow
{
    partial void PreviewHook(string[] args,ref bool handled)
    {
        if(args.Length==0 || args[0]!="--preview")return;
        handled=true;
        ShowActivated=false;
        ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;Top=-16000;Left=-16000;
        string path=Path.GetFullPath("work");
        void Log(string text) => File.AppendAllText(Path.Combine(path,"preview.log"),text+"\n");
        File.WriteAllText(Path.Combine(path,"preview.log"),"Preview\n");
        Application.Current.DispatcherUnhandledException+=(_,e)=>{Log(e.Exception.ToString());e.Handled=true;Environment.Exit(1);};
        async Task Save(string file)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var visual=(FrameworkElement)Content;
            visual.UpdateLayout();
            int width=(int)Math.Ceiling(visual.ActualWidth),height=(int)Math.Ceiling(visual.ActualHeight);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream=File.Create(Path.Combine(path,file+".png"));
            encoder.Save(stream);
            Log(file+" "+width+" "+height);
        }
        Loaded+=async(_,_)=>{
            try
            {
                Width=1250;Height=824;
                if(args.Contains("--cached"))
                {
                    library=Library.Default();
                    inventory=library.Scan();
                    items=inventory.Images.Select(f=>new Row(f)).ToList();
                    var previous=JsonSerializer.Deserialize<Dictionary<string,Release>>(File.ReadAllText(Path.Combine(path,"test-results-head.json")))!;
                    foreach(var row in items)if(previous.TryGetValue(row.File.Name,out var r))row.Set(r);
                    BuildNav();ShowDrive();Controls();lastCheck=DateTime.Now.ToShortTimeString();Ready();Refresh();
                }
                else
                {
                    await Start();
                    await Save("pending");
                    while(checks!=null)await Task.Delay(250);
                    File.WriteAllText(Path.Combine(path,"latest.json"),JsonSerializer.Serialize(items.Select(i=>new {i.File.Name,i.Local,i.Latest,i.Status,i.Error,i.Remote})));
                }
                await Save("library");
                Log($"Count={items.Count}, direct={items.Count(i=>i.Remote?.Available==true)}, checked={items.Count(i=>i.Remote!=null)}, bulk={BulkRows().Count}");
                foreach(var group in items.GroupBy(i=>i.Status))Log(group.Key+" "+group.Count());
                if(library==null)throw new Exception(offlineNote);
                foreach(var row in items.Where(i=>i.Error!=null||i.Product.Icon!=""&&i.Symbol==null))Log(row.File.Name+" "+(row.Error??"icon fallback"));
                ReviewUpdates(BulkRows());
                if (!args.Contains("--cached")) while(previewSizes!=null) await Task.Delay(200);
                await Save("bulk");Dismiss();
                var first=items.First(r=>r.Product.Id=="arch");
                ReviewUpdates([first]);await Save("update");Dismiss();
                Details(first);await Save("details");Dismiss();
                view="d:Windows";Refresh(true);await Save("windows");
                ConfirmRemove([first]);await Save("delete");Dismiss();
                ReviewFile(first,first.File.FullName);await Save("local");Dismiss();
                Details(items.First(r=>r.Product.Id=="baznv"));await Save("bazzite");Dismiss();
                view="all";Width=1000;Height=635;Refresh(true);await Save("small");
                view="review";Refresh(true);await Save("review");ReviewUpdates([first]);await Save("smalldialog");Dismiss();
                view="all";Refresh(true);
                Search.Text="pop"; if(visible.Count!=2)throw new Exception("Search");
                ResetFilters();Refresh(true);
                Width=1250;Height=824;
                string root=Directory.CreateDirectory(Path.Combine(path,"ui-check-"+Guid.NewGuid().ToString("N"))).FullName;
                string testFolder=Directory.CreateDirectory(Path.Combine(root,"Drive")).FullName;
                string testSource=Path.Combine(root,"Custom Rescue.iso");
                var bytes=new byte[1024*1024];System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(bytes,32769);
                File.WriteAllBytes(testSource,bytes);
                await Start(testFolder,choose:true);
                async Task Press(string text)
                {
                    if (library?.Root!=testFolder || items.Any(i=>!i.File.FullName.StartsWith(testFolder+@"\")))
                        throw new Exception("UI changes allowed only inside the generated workspace fixture.");
                    var button=Actions.Children.OfType<System.Windows.Controls.Button>().Single(b=>(string)b.Content==text);
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    for(int tries=0;Working&&tries<100;tries++)await Task.Delay(50);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    if(Working || Shade.Visibility==Visibility.Visible)throw new Exception("Failed "+text+" "+DialogTitle.Text);
                    Log("PASS "+text);
                }
                ReviewFile(null,testSource);await Press("Copy to library");
                bytes[^1]=23;File.WriteAllBytes(testSource,bytes);
                Details(items.Single());await Save("custom");Dismiss();
                ReviewFile(items.Single(),testSource);await Press("Replace image");
                view="trash";Refresh(true);await Save("trash");
                ConfirmRemove(visible);await Press("Delete permanently");
                ConfirmRemove([items.Single()]);await Press("Move to Trash");
                Restore(items.Single());await Press("Restore");
                if(File.ReadAllBytes(items.Single().File.FullName)[^1]!=23)throw new Exception("UI restore failure");
                ConfirmRemove([items.Single()]);await Press("Move to Trash");
                ConfirmRemove([items.Single()]);await Press("Delete permanently");
                if(items.Count!=0)throw new Exception("UI purge failure");
                Log("done");
            }
            catch(Exception e){Log(e.ToString());Environment.ExitCode=1;}
            finally{Close();}
        };
        Show();
    }
}
#endif
