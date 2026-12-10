namespace WindowFocus;

internal sealed record ObservationEvidence(Identity Key,string Application,string WindowClass);
internal sealed record LocalWindowInfo(Profile? Details=null,bool Ignored=false);
internal sealed class ObservedWindows
{
    private sealed record Entry(Guid Id,ObservationEvidence Evidence,LocalWindowInfo Info);
    private Dictionary<nint,Entry> entries=new();
    public IReadOnlyDictionary<nint,Guid> Reconcile(IEnumerable<ObservationEvidence> windows)
    {
        var next=new Dictionary<nint,Entry>();
        foreach(var window in windows)
        {
            if(entries.TryGetValue(window.Key.Handle,out var old)&&Same(old.Evidence,window))
                next.Add(window.Key.Handle,old with{Evidence=window});
            else next.Add(window.Key.Handle,new(Guid.NewGuid(),window,new()));
        }
        entries=next;
        return next.ToDictionary(x=>x.Key,x=>x.Value.Id);
    }
    private static bool Same(ObservationEvidence a,ObservationEvidence b)=>
        a.Key.SameWindow(b.Key)&&(a.Key.Marker==0||a.Key.Marker==b.Key.Marker)&&
        string.Equals(a.Application,b.Application,StringComparison.OrdinalIgnoreCase)&&a.WindowClass==b.WindowClass;
    public LocalWindowInfo Get(Guid id,Identity key)=>
        entries.TryGetValue(key.Handle,out var entry)&&entry.Id==id&&entry.Evidence.Key==key?entry.Info:new();
    public void Edit(Guid id,Identity key,Func<LocalWindowInfo,LocalWindowInfo> edit)
    {
        if(id==Guid.Empty||!entries.TryGetValue(key.Handle,out var entry)||entry.Id!=id||entry.Evidence.Key!=key)
            throw new InvalidOperationException("The observed window changed. Refresh.");
        entries[key.Handle]=entry with{Info=edit(entry.Info)};
    }
}
