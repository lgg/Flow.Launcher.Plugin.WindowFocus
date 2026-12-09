namespace WindowFocus;

internal sealed class RecentWindows : IDisposable
{
    private readonly object gate=new();
    private readonly LinkedList<Identity> history=new();
    private readonly Native.WinEvent callback;
    private nint hook;
    public RecentWindows()
    {
        callback=OnForeground;
        hook=Native.SetWinEventHook(3,3,0,callback,0,0,2);
        Record(Native.GetForegroundWindow());
    }
    private void OnForeground(nint h,uint evt,nint window,int obj,int child,uint thread,uint time)
    {
        if(obj==0 && child==0) Record(window);
    }
    private void Record(nint h)
    {
        if(h==0)return;
        Native.GetWindowThreadProcessId(h,out uint pid);
        if(pid==0||pid==Environment.ProcessId)return;
        var key=WindowRegistry.TryIdentity(h);
        if(key is null||key.Marker==0)return;
        lock(gate)
        {
            history.Remove(key);
            history.AddFirst(key);
            while(history.Count>32)history.RemoveLast();
        }
    }
    public bool IsRecent(Identity k)
    {
        lock(gate)return history.Take(5).Contains(k);
    }
    public OpenWindow? Previous(IReadOnlyList<OpenWindow> windows)
    {
        lock(gate)
        {
            var matching=history.Select(k=>windows.FirstOrDefault(w=>w.Key==k)).OfType<OpenWindow>().ToArray();
            return matching.Skip(1).FirstOrDefault();
        }
    }
    public void Dispose(){if(hook!=0){Native.UnhookWinEvent(hook);hook=0;}}
}
