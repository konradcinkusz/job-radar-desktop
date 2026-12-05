namespace Kariera.Shell;

/// <summary>Runs work on the WinForms UI thread (WebView2 objects are bound to it). Capture it once the UI thread has a message loop.</summary>
internal sealed class UiThread(SynchronizationContext context)
{
    public static UiThread Capture() => new(SynchronizationContext.Current ?? throw new InvalidOperationException("Call on the UI thread after WinForms is initialised."));

    public Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(async _ =>
        {
            try { tcs.SetResult(await work().ConfigureAwait(true)); }
            catch (Exception e) { tcs.SetException(e); }
        }, null);
        return tcs.Task;
    }
}
