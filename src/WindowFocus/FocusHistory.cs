namespace WindowFocus;

internal readonly record struct FocusKey(nint Handle,uint Pid,uint Thread)
{
    public static FocusKey From(Identity key) => new(key.Handle,key.Pid,key.Thread);
}

internal sealed class FocusHistory
{
    private const int PerMonitorLimit=32, TotalLimit=512;
    private readonly LinkedList<(FocusKey Key,nint Monitor)> entries=new();

    public void Record(FocusKey key,nint monitor)
    {
        if(key.Handle==0 || key.Pid==0 || key.Thread==0)return;
        if(entries.First is { } first && first.Value==(key,monitor))return;
        int onMonitor=1;
        for(var node=entries.First;node is not null;)
        {
            var next=node.Next;
            if(node.Value.Key==key || (monitor!=0 && node.Value.Monitor==monitor && ++onMonitor>PerMonitorLimit))
                entries.Remove(node);
            node=next;
        }
        entries.AddFirst((key,monitor));
        while(entries.Count>TotalLimit)entries.RemoveLast();
    }

    public void Remove(nint handle)
    {
        for(var node=entries.First;node is not null;)
        {
            var next=node.Next;
            if(node.Value.Key.Handle==handle)entries.Remove(node);
            node=next;
        }
    }

    public IEnumerable<FocusKey> ForMonitor(nint monitor)
    {
        if(monitor==0)yield break;
        foreach(var entry in entries)
            if(entry.Monitor==monitor)yield return entry.Key;
    }

    public IEnumerable<FocusKey> MostRecent() => entries.Select(x=>x.Key);

    public bool IsRecent(FocusKey key)
    {
        int remaining=5;
        for(var node=entries.First;node is not null && remaining-->0;node=node.Next)
            if(node.Value.Key==key)return true;
        return false;
    }

    public void Clear() => entries.Clear();
}
