using Kariera.Shell.Logic;

namespace Kariera.Shell;

/// <summary>Last-resort handler. It writes type and method names only (see <see cref="CrashReport"/>) and tells the user in Polish; it never logs content.</summary>
internal static class CrashHandler
{
    public static void Install(ShellPaths paths, ShellText text)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Handle(paths, text, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Handle(paths, text, ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(paths, e.Exception); e.SetObserved(); };
    }

    public static void Log(ShellPaths paths, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(paths.Logs);
            var version = typeof(CrashHandler).Assembly.GetName().Version?.ToString() ?? "?";
            File.WriteAllText(Path.Combine(paths.Logs, $"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt"),
                CrashReport.Format(ex, DateTimeOffset.UtcNow, version));
        }
        catch (Exception) { /* logging must never throw */ }
    }

    private static void Handle(ShellPaths paths, ShellText text, Exception ex)
    {
        Log(paths, ex);
        try { MessageBox.Show(text.Get(ShellTextKeys.CrashBody), text.Get(ShellTextKeys.CrashTitle), MessageBoxButtons.OK, MessageBoxIcon.Error); }
        catch (Exception) { }
        Environment.Exit(1);
    }
}
