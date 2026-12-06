using System.IO;
using System.Windows;
using System.Windows.Threading;
using EnvoiNAS.Core;

namespace EnvoiNAS;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { File.AppendAllText(Path.Combine(AppFiles.LogDir, "erreurs-appli.txt"), $"{DateTime.Now}  {e.Exception}\r\n\r\n"); } catch { /* rien */ }
        if (MainWindow != null)
            Dialogs.Error(MainWindow, "Oups, un problème inattendu",
                "L'appli a rencontré un problème : " + e.Exception.Message + "\n\nRien n'a été effacé. Vous pouvez réessayer.");
        e.Handled = true;
    }
}
