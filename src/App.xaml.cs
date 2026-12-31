using System.Windows;

namespace DiscShelf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "DiscShelf", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        var window = new MainWindow();
        MainWindow = window;

        window.Loaded += async (_, _) =>
        {
            window.LoadDefinitions();
            await window.Start(openExplore:true);
            await window.CheckDefinitions();
        };
        window.Show();
    }
}
