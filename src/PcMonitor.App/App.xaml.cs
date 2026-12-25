using System.IO;
using System.Windows;

namespace PcMonitor.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private TrayController? _controller;

    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcMonitor");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args is ["--dump", var path])
        {
            Dump.Write(path);
            Shutdown();
            return;
        }

        _mutex = new Mutex(initiallyOwned: false, @"Local\PcMonitorOverlay");
        // --restart: wait for the previous instance to exit (relaunch as administrator).
        var wait = e.Args.Contains("--restart") ? TimeSpan.FromSeconds(10) : TimeSpan.Zero;
        bool owned;
        try { owned = _mutex.WaitOne(wait); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
        };

        _controller = new TrayController();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _controller?.Stop(); // a regular Windows shutdown is not a crash
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public static void Log(Exception exception)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(Path.Combine(DataDirectory, "errors.log"), $"{DateTime.Now:O} {exception}\n");
        }
        catch (IOException) { }
    }
}
