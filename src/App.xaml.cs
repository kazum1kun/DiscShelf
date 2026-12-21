using System.Windows;

namespace DiscShelf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException+=(_,args)=>{
            MessageBox.Show(args.Exception.Message,"DiscShelf",MessageBoxButton.OK,MessageBoxImage.Warning);
            args.Handled=true;
        };
        var window=new MainWindow();
        MainWindow=window;
        if(window.Preview(e.Args))return;
        window.Loaded+=async(_,_)=>await window.Start();
        window.Show();
    }
}

public partial class MainWindow
{
    internal bool Preview(string[] args)
    {
        bool handled=false;
        PreviewHook(args,ref handled);
        return handled;
    }
    partial void PreviewHook(string[] args,ref bool handled);
}
