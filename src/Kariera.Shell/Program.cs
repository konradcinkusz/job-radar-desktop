using Kariera.Shell.Hosting;
using Kariera.Shell.Logic;

namespace Kariera.Shell;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var text = ShellText.LoadFrom(typeof(Program).Assembly);
        var paths = new ShellPaths(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        CrashHandler.Install(paths, text);

        using var mutex = new Mutex(true, SingleInstanceNames.Mutex, out var firstInstance);
        if (!firstInstance)
        {
            // Ask the running instance to show its window, then leave.
            try { using var ev = EventWaitHandle.OpenExisting(SingleInstanceNames.ActivateEvent); ev.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            return;
        }

        if (ShellApplication.FindMissingWebView2() is not null)
        {
            ShellApplication.OfferWebView2Download(text);
            return;
        }

        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstanceNames.ActivateEvent);
        var platform = new Kariera.Host.Composition.PlatformServices();
        var app = new ShellApplication(text, paths, new InProcessHostLauncher(platform, Path.Combine(paths.Root, "data")), platform);
        var waiter = new Thread(() =>
        {
            while (activate.WaitOne()) app.BeginInvokeActivate();
        }) { IsBackground = true, Name = "Kariera.Activate" };
        waiter.Start();

        _ = app.StartAsync();
        Application.Run(app);
    }
}
