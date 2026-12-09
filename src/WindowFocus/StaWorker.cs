using System.Windows.Threading;

namespace WindowFocus;

internal sealed class StaWorker : IDisposable
{
    private readonly TaskCompletionSource<Dispatcher> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int disposing;

    public StaWorker()
    {
        var thread = new Thread(ThreadMain) { IsBackground = true, Name = "Window Focus native operations" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void ThreadMain()
    {
        try
        {
            ready.TrySetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
            stopped.TrySetResult();
        }
        catch (Exception ex)
        {
            ready.TrySetException(ex);
            stopped.TrySetException(ex);
        }
    }

    public async Task<T> RunAsync<T>(Func<T> operation, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposing) != 0, this);
        var dispatcher = await ready.Task.WaitAsync(token).ConfigureAwait(false);
        return await dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposing) != 0, this);
            return operation();
        }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
    }

    public Task RunAsync(Action operation, CancellationToken token = default) =>
        RunAsync(() => { operation(); return true; }, token);

    public Task Completion => stopped.Task;

    public void Stop(Action? cleanup = null)
    {
        if (Interlocked.Exchange(ref disposing, 1) != 0) return;
        _ = ScheduleShutdown(cleanup);
    }

    private async Task ScheduleShutdown(Action? cleanup)
    {
        try
        {
            var dispatcher = await ready.Task.ConfigureAwait(false);
            if (dispatcher.HasShutdownStarted) return;
            await dispatcher.InvokeAsync(() =>
            {
                try { cleanup?.Invoke(); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); }
            }, DispatcherPriority.Send).Task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            stopped.TrySetException(ex);
        }
    }

    public void Dispose() => Stop();
}
