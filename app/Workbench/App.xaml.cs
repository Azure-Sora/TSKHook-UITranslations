using System.Windows;

namespace TSKHook.Workbench.Desktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--labels", var game])
        {
            try
            {
                new LocalLabelsWindow(game) { WindowStartupLocation = WindowStartupLocation.CenterScreen }.Show();
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "无法打开本地修词", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
            }
            return;
        }
        new MainWindow(e.Args).Show();
    }
}
