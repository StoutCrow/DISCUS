using System.Windows;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// An error nothing else caught is written to crash.log. One on the window's thread does not close the app,
// unless they keep coming: a fault in drawing throws on every pass, and then closing is the honest thing.
public partial class App
{
    private readonly Queue<DateTime> _recent = new();
    private bool _told;

    private void CatchErrors()
    {
        DispatcherUnhandledException += OnUiError; // also where an "async void" handler's error arrives
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                CrashLog.Write(SettingsDir, error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write(SettingsDir, e.Exception);
            e.SetObserved();
        };
    }

    private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog.Write(SettingsDir, e.Exception);
        var now = DateTime.UtcNow;
        _recent.Enqueue(now);
        while (now - _recent.Peek() > TimeSpan.FromSeconds(5))
            _recent.Dequeue();
        if (_recent.Count > 3 || MainWindow is not { IsLoaded: true })
            return; // not handled: Windows closes it, and the log says why
#if DEBUG
        if (Smoking)
            return; // an automated check must fail, not carry on
#endif
        e.Handled = true;
        if (_told)
            return;
        _told = true;
        Dispatcher.BeginInvoke(() => MessageBox.Show(MainWindow,
            $"Something went wrong. Disctop is still running; if it acts oddly, restart it.\n\nDetails are in {CrashLog.PathIn(SettingsDir)}",
            "Disctop", MessageBoxButton.OK, MessageBoxImage.Warning));
    }

#if DEBUG
    /// <summary>DISCUS_SMOKE_SHELVES=1: open every shelf, then close (tests/ShelfSmokeTests).</summary>
    internal static bool Smoking => Environment.GetEnvironmentVariable("DISCUS_SMOKE_SHELVES") == "1";
#endif
}
