using WindowFocus;

internal static class StaWorkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static void Run(Action<bool,string> assert)
    {
        using var worker=new StaWorker();
        var caller=Environment.CurrentManagedThreadId;
        var thread=worker.RunAsync(()=>Environment.CurrentManagedThreadId).WaitAsync(Timeout).GetAwaiter().GetResult();
        assert(thread!=caller,"Native work is isolated from the calling thread");
        assert(worker.RunAsync(()=>Thread.CurrentThread.GetApartmentState()).WaitAsync(Timeout).GetAwaiter().GetResult()==ApartmentState.STA,"Native worker has STA apartment");
        using var entered=new ManualResetEventSlim();
        using var release=new ManualResetEventSlim();
        using var cancellation=new CancellationTokenSource();
        var first=worker.RunAsync(()=>{
            entered.Set();
            if(!release.Wait(Timeout))throw new TimeoutException("Test operation timed out");
            return Environment.CurrentManagedThreadId;
        });
        try
        {
            assert(entered.Wait(Timeout),"Native operation entered worker");
            var ran=false;
            var canceled=worker.RunAsync(()=>{ran=true;},cancellation.Token);
            var second=worker.RunAsync(()=>Environment.CurrentManagedThreadId);
            assert(!second.IsCompleted,"Native requests cannot overlap");
            cancellation.Cancel();
            bool wasCanceled=false;
            try { canceled.WaitAsync(Timeout).GetAwaiter().GetResult(); }
            catch(OperationCanceledException) { wasCanceled=true; }
            assert(wasCanceled && !ran,"Obsolete queued operation canceled without execution");
            release.Set();
            assert(first.WaitAsync(Timeout).GetAwaiter().GetResult()==thread && second.WaitAsync(Timeout).GetAwaiter().GetResult()==thread,"Native requests use one stable STA thread");
        }
        finally { release.Set(); }

        bool fault=false;
        try { worker.RunAsync<int>(()=>throw new InvalidOperationException("test failure")).WaitAsync(Timeout).GetAwaiter().GetResult(); }
        catch(InvalidOperationException ex) when(ex.Message=="test failure") { fault=true; }
        assert(fault,"Worker propagates operation failure");
        assert(worker.RunAsync(()=>42).WaitAsync(Timeout).GetAwaiter().GetResult()==42,"Worker remains usable after operation failure");
        int cleanupThread=0;
        worker.Stop(()=>cleanupThread=Environment.CurrentManagedThreadId);
        worker.Completion.WaitAsync(Timeout).GetAwaiter().GetResult();
        assert(cleanupThread==thread,"Worker cleanup executes in its STA apartment");
        bool rejected=false;
        try { worker.RunAsync(()=>true).WaitAsync(Timeout).GetAwaiter().GetResult(); }
        catch(ObjectDisposedException) { rejected=true; }
        assert(rejected,"Stopped worker rejects new operations");
    }
}
