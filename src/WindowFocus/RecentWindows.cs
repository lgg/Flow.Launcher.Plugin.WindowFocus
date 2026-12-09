namespace WindowFocus;

internal sealed class RecentWindows : IDisposable
{
    private readonly LinkedList<(nint Handle,uint Pid,uint Thread)> history=new();
    private readonly Native.WinEvent callback;
    private nint foregroundHook,destroyHook;

    public RecentWindows()
    {
        callback=OnEvent;
        foregroundHook=Native.SetWinEventHook(3,3,0,callback,0,0,2);
        destroyHook=Native.SetWinEventHook(0x8001,0x8001,0,callback,0,0,2);
        Record(Native.GetForegroundWindow());
    }

    private void OnEvent(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time)
    {
        if(window==0 || obj!=0 || child!=0)return;
        if(evt==0x8001)
        {
            for(var node=history.First;node is not null;)
            {
                var next=node.Next;
                if(node.Value.Handle==window)history.Remove(node);
                node=next;
            }
        }
        else if(evt==3)Record(window);
    }

    private void Record(nint h)
    {
        if(h==0)return;
        uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
        if(thread==0 || pid==0 || pid==Environment.ProcessId)return;
        var item=(h,pid,thread);
        history.Remove(item);
        history.AddFirst(item);
        while(history.Count>64)history.RemoveLast();
    }

    public int HookCount => (foregroundHook!=0?1:0)+(destroyHook!=0?1:0);
    public bool IsRecent(Identity k)
    {
        var expected=(k.Handle,k.Pid,k.Thread);
        int remaining=5;
        for(var node=history.First;node is not null && remaining-->0;node=node.Next)
            if(node.Value==expected)return true;
        return false;
    }

    public OpenWindow? Previous(IReadOnlyList<OpenWindow> windows)
    {
        var active=Native.GetForegroundWindow();
        var byIdentity=windows.GroupBy(w=>(w.Key.Handle,w.Key.Pid,w.Key.Thread)).ToDictionary(g=>g.Key,g=>g.First());
        var live=history.Where(byIdentity.ContainsKey).Select(k=>byIdentity[k]).ToArray();
        return windows.Any(w=>w.Key.Handle==active)?live.FirstOrDefault(w=>w.Key.Handle!=active):live.Skip(1).FirstOrDefault();
    }

    public void Dispose()
    {
        if(foregroundHook!=0)Native.UnhookWinEvent(foregroundHook);
        if(destroyHook!=0)Native.UnhookWinEvent(destroyHook);
        foregroundHook=destroyHook=0;
        history.Clear();
    }
}
