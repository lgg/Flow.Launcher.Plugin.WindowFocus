namespace WindowFocus;

internal sealed class RecentWindows : IDisposable
{
    private readonly FocusHistory history=new();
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
        if(evt==0x8001)history.Remove(window);
        else if(evt==3)Record(window);
    }

    private void Record(nint h)
    {
        if(h==0)return;
        uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
        if(thread==0 || pid==0 || pid==Environment.ProcessId)return;
        history.Record(new(h,pid,thread),Native.MonitorFromWindow(h,0));
    }

    public nint RenameMonitor()
    {
        var foreground=Native.GetForegroundWindow();
        var monitor=Native.MonitorFromWindow(foreground,0);
        if(foreground!=0)
        {
            uint thread=Native.GetWindowThreadProcessId(foreground,out uint pid);
            if(thread!=0 && pid!=0 && pid!=Environment.ProcessId)
                history.Record(new(foreground,pid,thread),monitor);
        }
        if(monitor==0 && Native.GetCursorPos(out var cursor))
            monitor=Native.MonitorFromPoint(cursor,2);
        return monitor;
    }

    public OpenWindow? PreferredRename(IEnumerable<OpenWindow> candidates,nint monitor)
    {
        if(monitor==0)return null;
        var eligible=candidates.Where(w=>w.Monitor?.Handle==monitor && !w.Minimized && !w.Lost &&
            w.CurrentDesktop!=false && !w.Restricted && w.Key.Started>0).GroupBy(w=>FocusKey.From(w.Key)).ToDictionary(g=>g.Key,g=>g.First());
        foreach(var key in history.ForMonitor(monitor))
        {
            if(!eligible.TryGetValue(key,out var w))continue;
            if(WindowIdentity.MatchesHandle(w.Key) && Native.IsWindowVisible(w.Key.Handle) &&
                !Native.IsIconic(w.Key.Handle) && Native.MonitorFromWindow(w.Key.Handle,0)==monitor)
                return w;
        }
        return null;
    }

    public int HookCount => (foregroundHook!=0?1:0)+(destroyHook!=0?1:0);
    public bool IsRecent(Identity k) => history.IsRecent(FocusKey.From(k));

    public OpenWindow? LastActive(IReadOnlyList<OpenWindow> windows)
    {
        var byIdentity=windows.GroupBy(w=>FocusKey.From(w.Key)).ToDictionary(g=>g.Key,g=>g.First());
        return history.MostRecent().Where(byIdentity.ContainsKey).Select(k=>byIdentity[k]).FirstOrDefault();
    }
    public OpenWindow? Previous(IReadOnlyList<OpenWindow> windows)
    {
        var active=Native.GetForegroundWindow();
        var byIdentity=windows.GroupBy(w=>FocusKey.From(w.Key)).ToDictionary(g=>g.Key,g=>g.First());
        var live=history.MostRecent().Where(byIdentity.ContainsKey).Select(k=>byIdentity[k]).ToArray();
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
