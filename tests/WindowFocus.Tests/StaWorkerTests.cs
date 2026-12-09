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

        using var runningEntered=new ManualResetEventSlim();
        using var runningRelease=new ManualResetEventSlim();
        using var runningCancellation=new CancellationTokenSource();
        var running=worker.RunAsync(()=>{
            runningEntered.Set();
            if(!runningRelease.Wait(Timeout))throw new TimeoutException("Test operation timed out");
            return 7;
        },runningCancellation.Token);
        try
        {
            assert(runningEntered.Wait(Timeout),"In-flight native operation started");
            runningCancellation.Cancel();
            bool waitCanceled=false;
            try { running.WaitAsync(runningCancellation.Token).GetAwaiter().GetResult(); }
            catch(OperationCanceledException) { waitCanceled=true; }
            assert(waitCanceled,"Caller can cancel its wait for an in-flight operation");
            var queued=worker.RunAsync(()=>8);
            assert(!queued.IsCompleted && !running.IsCompleted,"Canceling a wait does not release the active native operation");
            runningRelease.Set();
            assert(running.WaitAsync(Timeout).GetAwaiter().GetResult()==7 && queued.WaitAsync(Timeout).GetAwaiter().GetResult()==8,"Native work drains in order after cancellation");
        }
        finally { runningRelease.Set(); }

        bool fault=false;
        try { worker.RunAsync<int>(()=>throw new InvalidOperationException("test failure")).WaitAsync(Timeout).GetAwaiter().GetResult(); }
        catch(InvalidOperationException ex) when(ex.Message=="test failure") { fault=true; }
        assert(fault,"Worker propagates operation failure");
        assert(worker.RunAsync(()=>42).WaitAsync(Timeout).GetAwaiter().GetResult()==42,"Worker remains usable after operation failure");
        using var shutdownEntered=new ManualResetEventSlim();
        using var shutdownRelease=new ManualResetEventSlim();
        var active=worker.RunAsync(()=>{
            shutdownEntered.Set();
            if(!shutdownRelease.Wait(Timeout))throw new TimeoutException("Test operation timed out");
            return 9;
        });
        int cleanupThread=0;
        try
        {
            assert(shutdownEntered.Wait(Timeout),"Operation active during shutdown");
            var queued=worker.RunAsync(()=>10);
            worker.Stop(()=>cleanupThread=Environment.CurrentManagedThreadId);
            bool canceledOnStop=false;
            try { queued.WaitAsync(Timeout).GetAwaiter().GetResult(); }
            catch(OperationCanceledException) { canceledOnStop=true; }
            assert(canceledOnStop,"Shutdown cancels queued operations");
            assert(!worker.Completion.IsCompleted,"Shutdown does not dispose an active native operation");
        }
        finally { shutdownRelease.Set(); }
        assert(active.WaitAsync(Timeout).GetAwaiter().GetResult()==9,"Active operation exits before cleanup");
        worker.Completion.WaitAsync(Timeout).GetAwaiter().GetResult();
        assert(cleanupThread==thread,"Worker cleanup executes in its STA apartment");
        bool rejected=false;
        try { worker.RunAsync(()=>true).WaitAsync(Timeout).GetAwaiter().GetResult(); }
        catch(ObjectDisposedException) { rejected=true; }
        assert(rejected,"Stopped worker rejects new operations");
    }
}
