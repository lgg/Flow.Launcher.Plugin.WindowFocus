namespace WindowFocus;

internal sealed class RecentWindows : IDisposable
{
    private readonly object gate = new();
    private readonly LinkedList<Identity> history = new();
    private readonly Native.WinEvent callback;
    private readonly Action invalidate;
    private readonly List<nint> hooks = new();

    public RecentWindows(Action invalidate)
    {
        this.invalidate = invalidate;
        callback = OnEvent;
        AddHook(3, 3);
        AddHook(0x8000, 0x8003);
        AddHook(0x800B, 0x800C);
        Record(Native.GetForegroundWindow());
    }

    private void AddHook(uint first, uint last)
    {
        var handle = Native.SetWinEventHook(first, last, 0, callback, 0, 0, 2);
        if (handle != 0) hooks.Add(handle);
    }

    private void OnEvent(nint hook, uint evt, nint window, int obj, int child, uint thread, uint time)
    {
        if (window == 0 || obj != 0 || child != 0) return;
        try
        {
            Native.GetWindowThreadProcessId(window,out uint pid);
            if(pid==Environment.ProcessId)return;
            if (evt == 3) Record(window);
            invalidate();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            invalidate();
        }
    }

    private void Record(nint h)
    {
        if (h == 0 || !Native.IsWindowVisible(h)) return;
        Native.GetWindowThreadProcessId(h, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return;
        var key = WindowIdentity.TryGet(h);
        if (key is null || key.Marker == 0) return;
        lock (gate)
        {
            history.Remove(key);
            history.AddFirst(key);
            while (history.Count > 64) history.RemoveLast();
        }
    }

    public int HookCount => hooks.Count;

    public bool IsRecent(Identity k)
    {
        lock (gate) return history.Take(5).Contains(k);
    }

    public OpenWindow? Previous(IReadOnlyList<OpenWindow> windows)
    {
        lock (gate)
        {
            var byIdentity = windows.ToDictionary(w => w.Key);
            var active = Native.GetForegroundWindow();
            var live=history.Where(byIdentity.ContainsKey).ToArray();
            var current=windows.FirstOrDefault(w=>w.Key.Handle==active)?.Key;
            return (current is null?live.Skip(1):live.Where(k=>k!=current)).Select(k=>byIdentity[k]).FirstOrDefault();
        }
    }

    public void Dispose()
    {
        foreach (var hook in hooks) Native.UnhookWinEvent(hook);
        hooks.Clear();
    }
}
