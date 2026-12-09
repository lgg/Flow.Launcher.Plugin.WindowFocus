using System.Windows.Threading;

namespace WindowFocus;

internal sealed class StaWorker : IDisposable
{
    private readonly TaskCompletionSource<Dispatcher> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim serial = new(1,1);
    private readonly CancellationTokenSource lifetime = new();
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
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
        var ct=linked.Token;
        var dispatcher = await ready.Task.WaitAsync(ct).ConfigureAwait(false);
        await serial.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(dispatcher.HasShutdownStarted || stopped.Task.IsCompleted,this);
            return await dispatcher.InvokeAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                return operation();
            }, DispatcherPriority.Normal, ct).Task.ConfigureAwait(false);
        }
        finally { serial.Release(); }
    }

    public Task RunAsync(Action operation, CancellationToken token = default) =>
        RunAsync(() => { operation(); return true; }, token);

    public Task Completion => stopped.Task;

    public void Stop(Action? cleanup = null)
    {
        if (Interlocked.Exchange(ref disposing, 1) != 0) return;
        lifetime.Cancel();
        _ = ScheduleShutdown(cleanup);
    }

    private async Task ScheduleShutdown(Action? cleanup)
    {
        try
        {
            var dispatcher = await ready.Task.ConfigureAwait(false);
            await serial.WaitAsync().ConfigureAwait(false);
            try
            {
                if (dispatcher.HasShutdownStarted || stopped.Task.IsCompleted) return;
                await dispatcher.InvokeAsync(() =>
                {
                    try { cleanup?.Invoke(); }
                    catch(Exception ex) { stopped.TrySetException(ex); }
                    finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); }
                }, DispatcherPriority.Send).Task.ConfigureAwait(false);
            }
            finally { serial.Release(); }
        }
        catch (Exception ex)
        {
            stopped.TrySetException(ex);
        }
    }

    public void Dispose() => Stop();
}
