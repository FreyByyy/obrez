using System.IO;
using System.Windows;

namespace Obrez;

public partial class App : Application
{
    void OnStartup(object sender, StartupEventArgs e)
    {
        var w = new MainWindow();
        w.Show();
        if (e.Args.Length > 0 && File.Exists(e.Args[0])) _ = w.OpenFile(e.Args[0]);
    }
}
