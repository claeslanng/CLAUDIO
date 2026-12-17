using System.Windows;
using Claudio.Services;

namespace Claudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, a) => { Log(a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log(a.Exception); a.SetObserved(); };
        base.OnStartup(e);
        Theme.Find(Store.LoadSettings().Theme).Apply();

        if (e.Args.Length >= 3 && e.Args[0] == "--render-styles")
        {
            try { Controls.StylePreview.Render(e.Args[1], e.Args[2]); }
            catch (Exception ex) { Log(ex); }
            Shutdown();
            return;
        }

        if (e.Args.Length >= 1 && e.Args[0] == "--register")
        {
            try { FileAssociation.Register(Environment.ProcessPath!); }
            catch (Exception ex) { Log(ex); }
            Shutdown();
            return;
        }

        if (!SingleInstance.TryClaim() && SingleInstance.SendToRunning(e.Args))
        {
            // Another CLAUDIO is open: it got our files, so we're done.
            Shutdown();
            return;
        }

        // Keep the Windows registration current (exe path, per-format icons) once you've opted in.
        if (AppPaths.Profile.Length == 0 && FileAssociation.IsRegistered())
        {
            try { FileAssociation.Register(Environment.ProcessPath!); }
            catch (Exception ex) { Log(ex); }
        }

        var window = new MainWindow();
        MainWindow = window;
        SingleInstance.StartServer(paths => Dispatcher.BeginInvoke(() => window.OpenFromOtherInstance(paths)));
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SingleInstance.Stop();
        base.OnExit(e);
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.AppendAllText(AppPaths.ErrorLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
