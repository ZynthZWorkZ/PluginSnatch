using System.Windows;
using PluginSnatch.App.ViewModels;

namespace PluginSnatch.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var mainWindow = new MainWindow(new MainViewModel());
        mainWindow.Show();
    }
}
