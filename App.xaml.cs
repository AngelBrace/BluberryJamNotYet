using System.IO;
using System.Windows;

namespace BluberryJam;

public partial class App : Application
{
    public App()
    {
        Logger.Reset();
        DispatcherUnhandledException += (s, e) =>
        {
            Logger.Log(e.Exception);
            MessageBox.Show($"Error: {e.Exception.Message}\n\nDetails saved to Desktop\\BluberryJam-error.log",
                            "BluberryJam Error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Logger.Log(ex);
        };
    }

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        if (e.Args.Any(arg => arg == "--rewrite-plain"))
        {
            var count = ChatLog.RewritePlainFiles();
            Console.WriteLine($"Rewrote {count} text logs.");
            Shutdown(0);
            return;
        }

        var capture = Array.IndexOf(e.Args, "--capture");
        if (capture >= 0)
        {
            AppPaths.CaptureFolder = capture + 1 < e.Args.Length && !e.Args[capture + 1].StartsWith("--")
                ? e.Args[capture + 1]
                : Path.Combine(AppContext.BaseDirectory, "Capture");
        }

        if (capture >= 0 || e.Args.Any(arg => arg == "--demo"))
            AppPaths.UseDemo();

        new MainWindow().Show();
    }
}
