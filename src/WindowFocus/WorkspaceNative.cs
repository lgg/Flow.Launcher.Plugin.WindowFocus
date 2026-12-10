using System.IO;

namespace WindowFocus;

internal sealed class WorkspaceNative(DesktopService desktops,Profiles profiles,IReadOnlyList<DisplayReference> expected) : IWorkspacePlacement
{
    internal static IReadOnlyList<DisplayReference> Displays(IReadOnlyList<Monitor> monitors,Profiles profiles) =>
        monitors.Select(m=>new DisplayReference(m.LayoutId,profiles.MonitorName(m)+(m.StableId is null?" · session-only":""),m.Bounds,m.Work,m.Primary,m.StableId is not null)).ToArray();

    private nint Require(Identity key)
    {
        if(key.Marker<=0||!WindowIdentity.IsAlive(key)||Native.Restricted(key.Pid))throw new InvalidOperationException("The selected window is no longer available.");
        if(desktops.Identify(key.Handle).Current!=true)throw new InvalidOperationException("The window is not on the verified current desktop.");
        if(!Native.IsWindowVisible(key.Handle))throw new InvalidOperationException("The window is no longer visible.");
        if(key.Pid==(uint)Environment.ProcessId)throw new InvalidOperationException("Host windows are not eligible for workspace placement.");
        string cls=Native.Class(key.Handle);
        var ex=Native.GetWindowLongPtr(key.Handle,-20).ToInt64();
        if(cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ||
            (ex&0x08000000)!=0 || ((ex&0x40000)==0&&((ex&0x80)!=0||Native.GetWindow(key.Handle,4)!=0)))
            throw new InvalidOperationException("The selected window is no longer eligible.");
        string title=Native.Title(key.Handle);
        if(string.IsNullOrWhiteSpace(title)||Native.DwmGetWindowAttribute(key.Handle,14,out int cloaked,sizeof(int))==0&&cloaked!=0)
            throw new InvalidOperationException("The selected window is hidden or no longer user-facing.");
        using var process=System.Diagnostics.Process.GetProcessById((int)key.Pid);
        string? path=null;
        try{path=process.MainModule?.FileName;}catch(System.ComponentModel.Win32Exception){}
        if(WorkspaceMatching.IsIgnored(profiles.IgnoreRules,key,path??process.ProcessName,cls,title))
            throw new InvalidOperationException("The selected window is ignored.");
        if(!WindowIdentity.IsAlive(key))throw new InvalidOperationException("The selected window changed.");
        return key.Handle;
    }
    private Monitor RequireMonitor(string id)
    {
        var current=WindowRegistry.Monitors();
        var live=current.FirstOrDefault(m=>m.LayoutId==id);
        var original=expected.SingleOrDefault(m=>m.Id==id);
        if(live is null||original is null||live.Work!=original.Work||live.Bounds!=original.Bounds)
            throw new InvalidOperationException("Display topology changed. Refresh and retry.");
        return live;
    }
    private static Identity Parse(string value)=>Identity.TryParse(value,out var key)&&key is not null?key:
        throw new InvalidDataException("Invalid snapshot window identity.");
    internal static int ZIndex(nint handle)
    {
        int z=0;var cursor=handle;
        while(z<10000&&(cursor=Native.GetWindow(cursor,3))!=0)z++;
        return z;
    }
    private static string? Previous(nint handle)
    {
        var h=Native.GetWindow(handle,3);
        var key=h==0?null:WindowIdentity.TryGet(h);
        return key is {Marker:>0}?key.RecordKey:null;
    }
    public PlacementSnapshot Capture(LayoutPlacement placement)
    {
        RequireMonitor(placement.MonitorId);
        var h=Require(placement.Key);
        PlacementSnapshot? snapshot=null;
        Native.InPhysicalPixels(()=>{
            bool minimized=Native.IsIconic(h),maximized=!minimized&&Native.IsZoomed(h);
            var source=WindowRegistry.Monitors().FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
            if(source is null)throw new InvalidOperationException("The original monitor is unavailable.");
            string id=source.LayoutId;
            RequireMonitor(id);
            var bounds=minimized||maximized?Native.NormalBounds(h):Native.Bounds(h);
            if(!bounds.Valid)throw new InvalidOperationException("Original window placement is unavailable.");
            snapshot=new(placement.Key.RecordKey,id,bounds,minimized,maximized,ZIndex(h),(Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0,Previous(h),source.Work);
        });
        return snapshot??throw new InvalidOperationException("Original placement unavailable.");
    }
    public void VerifyZoneMember(LayoutPlacement placement,bool allowMinimized=false)
    {
        var monitor=RequireMonitor(placement.MonitorId);
        var h=Require(placement.Key);
        Native.InPhysicalPixels(()=>{
            if((!allowMinimized&&Native.IsIconic(h))||Native.IsZoomed(h)||Native.MonitorFromWindow(h,2)!=monitor.Handle||
                !Geometry.PlacementMatches(Native.Bounds(h),placement.Target))
                throw new InvalidOperationException("The stack member is no longer in its applied zone.");
        });
        Require(placement.Key);RequireMonitor(placement.MonitorId);
    }
    public void Move(LayoutPlacement placement)
    {
        RequireMonitor(placement.MonitorId);
        if(placement.Minimize){Show(placement.Key,7,()=>Native.IsIconic(placement.Key.Handle));return;}
        Position(placement.Key,placement.MonitorId,placement.Target,false);
        if(placement.Raise)Raise(placement.Key,placement.Peers);
    }
    public void VerifyPlacement(LayoutPlacement placement)
    {
        if(placement.Minimize)
        {
            var monitor=RequireMonitor(placement.MonitorId);
            var h=Require(placement.Key);
            if(!Native.IsIconic(h)||Native.MonitorFromWindow(h,2)!=monitor.Handle)
                throw new InvalidOperationException("The window is no longer minimized on its planned monitor.");
            return;
        }
        VerifyZoneMember(placement);
        if(!placement.Raise)return;
        var peers=(placement.Peers??Array.Empty<Identity>()).Where(WindowIdentity.IsAlive).ToArray();
        foreach(var peer in peers)RequireStackBand(placement.Key,peer);
        var handles=peers.Select(p=>p.Handle).ToHashSet();
        var cursor=placement.Key.Handle;
        for(int i=0;i<10000;i++)
        {
            cursor=Native.GetWindow(cursor,3);
            if(cursor==0){Require(placement.Key);return;}
            if(handles.Contains(cursor)&&peers.Any(p=>p.Handle==cursor&&WindowIdentity.IsAlive(p)))
                throw new InvalidOperationException("A planned stack predecessor is above its intended member.");
        }
        throw new InvalidOperationException("Final stack order could not be verified.");
    }
    private void Show(Identity key,int command,Func<bool> success)
    {
        var h=Require(key);
        if(success())return;
        Native.ShowWindowAsync(h,command);
        Wait(key,success,"The application refused the requested show state.");
    }
    private void Wait(Identity key,Func<bool> success,string error)
    {
        for(int i=0;i<24;i++)
        {
            if(!WindowIdentity.IsAlive(key))throw new InvalidOperationException("The window closed or changed during the operation.");
            if(success()){Require(key);return;}
            Thread.Sleep(25);
        }
        throw new InvalidOperationException(error);
    }
    private void Position(Identity key,string monitorId,Area target,bool raise,bool original=false)
    {
        Native.InPhysicalPixels(()=>{
            var monitor=RequireMonitor(monitorId);
            var h=Require(key);
            if(!target.Valid||(original?!target.Intersect(monitor.Work).Valid:target.Intersect(monitor.Work)!=target))throw new InvalidOperationException("The target is outside the verified work area.");
            if(Native.IsIconic(h)||Native.IsZoomed(h))
                Show(key,4,()=>!Native.IsIconic(h)&&!Native.IsZoomed(h));
            RequireMonitor(monitorId);Require(key);
            Native.Require(Native.SetWindowPos(h,0,target.Left,target.Top,target.Width,target.Height,
                Native.NoActivate|Native.NoOwnerZOrder|Native.AsyncPosition|(raise?0u:Native.NoZOrder)),"Unable to position workspace window.");
            Wait(key,()=>Geometry.PlacementMatches(Native.Bounds(h),target)&&Native.MonitorFromWindow(h,2)==monitor.Handle,
                "The application did not accept the requested placement.");
            RequireMonitor(monitorId);Require(key);
        });
    }
    public bool Changed(PlacementSnapshot before)
    {
        var key=Parse(before.Binding);
        if(!WindowIdentity.IsAlive(key))throw new InvalidOperationException("The original window no longer exists.");
        bool changed=false;
        Native.InPhysicalPixels(()=>{
            var h=Require(key);
            var monitor=RequireMonitor(before.MonitorId);
            changed=(Native.IsIconic(h)||Native.IsZoomed(h)?Native.NormalBounds(h):Native.Bounds(h))!=before.Bounds||Native.IsIconic(h)!=before.Minimized||
                (!Native.IsIconic(h)&&Native.IsZoomed(h))!=before.Maximized||Previous(h)!=before.PreviousBinding||ZIndex(h)!=before.ZOrder||
                Native.MonitorFromWindow(h,2)!=monitor.Handle||(before.OriginalWork.Valid&&before.OriginalWork!=monitor.Work)||
                ((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)!=before.Topmost;
        });
        return changed;
    }
    public bool IsRestored(PlacementSnapshot before)
    {
        var key=Parse(before.Binding);
        var monitor=RequireMonitor(before.MonitorId);
        var h=Require(key);
        bool restored=false;
        Native.InPhysicalPixels(()=>{
            bool minimized=Native.IsIconic(h),maximized=!minimized&&Native.IsZoomed(h);
            restored=minimized==before.Minimized&&maximized==before.Maximized&&
                Geometry.PlacementMatches(minimized||maximized?Native.NormalBounds(h):Native.Bounds(h),before.Bounds)&&
                Native.MonitorFromWindow(h,2)==monitor.Handle&&(!before.OriginalWork.Valid||before.OriginalWork==monitor.Work)&&
                ((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==before.Topmost&&
                (before.PreviousBinding is { } previous?Previous(h)==previous:ZIndex(h)==before.ZOrder);
        });
        Require(key);RequireMonitor(before.MonitorId);
        return restored;
    }
    public void Restore(PlacementSnapshot before)
    {
        var key=Parse(before.Binding);
        var monitor=RequireMonitor(before.MonitorId);
        if(before.OriginalWork.Valid&&before.OriginalWork!=monitor.Work)throw new InvalidOperationException("Original monitor work area changed.");
        var h=Require(key);
        if(((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)!=before.Topmost)
            throw new InvalidOperationException("Always-on-top state changed since the layout was applied.");
        if(!before.Bounds.Intersect(monitor.Work).Valid)
            throw new InvalidOperationException("Original placement is outside the current monitor; manual restore required.");
        Position(key,before.MonitorId,before.Bounds,false,true);
        if(before.Maximized)Show(key,3,()=>Native.IsZoomed(h)&&!Native.IsIconic(h));
        if(before.Minimized)Show(key,7,()=>Native.IsIconic(h));
        void VerifyState()
        {
            Native.InPhysicalPixels(()=>Wait(key,()=>Native.IsIconic(h)==before.Minimized&&(!Native.IsIconic(h)&&Native.IsZoomed(h))==before.Maximized&&
                Native.MonitorFromWindow(h,2)==monitor.Handle&&Geometry.PlacementMatches(before.Minimized||before.Maximized?Native.NormalBounds(h):Native.Bounds(h),before.Bounds)&&
                ((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==before.Topmost,
                "Original window geometry or show state could not be verified."));
            RequireMonitor(before.MonitorId);
        }
        VerifyState();
        try
        {
            if(before.PreviousBinding is { } previous)
            {
                var other=Parse(previous);
                if(WindowIdentity.IsAlive(other)&&desktops.Identify(other.Handle).Current==true)
                {
                    if(Native.GetWindow(h,3)!=other.Handle)
                    {
                        var after=Require(other);
                        bool otherTop=(Native.GetWindowLongPtr(after,-20).ToInt64()&8)!=0;
                        if(before.Topmost==otherTop)Below(key,other);
                        else if(!before.Topmost&&otherTop)Raise(key,restoreMinimized:false);
                        else throw new InvalidOperationException("Original stack band changed.");
                    }
                    if(!WindowIdentity.IsAlive(other)||Native.GetWindow(h,3)!=other.Handle)
                        throw new InvalidOperationException("Original stack neighbor changed or is not adjacent.");
                }
                else throw new InvalidOperationException("Original stack neighbor is unavailable.");
            }
            else
            {
                if(before.ZOrder==0&&ZIndex(h)!=0)Raise(key,restoreMinimized:false);
                if(ZIndex(h)!=before.ZOrder)throw new InvalidOperationException("Original z-order cannot be verified.");
            }
        }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            VerifyState();
            throw new InvalidOperationException("Geometry and show state restored; original z-order not verified: "+ex.Message,ex);
        }
        VerifyState();
    }
    public void RequireStackBand(Identity key,Identity active)
    {
        var h=Require(key);var after=Require(active);
        if(h==after)throw new InvalidOperationException("Cannot order a window beneath itself.");
        bool top=(Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0,other=(Native.GetWindowLongPtr(after,-20).ToInt64()&8)!=0;
        if(top!=other)throw new InvalidOperationException("Mixed always-on-top stack cannot be reordered safely.");
    }
    public void Below(Identity key,Identity active)
    {
        RequireStackBand(key,active);
        var h=key.Handle;var after=active.Handle;
        bool top=(Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0;
        Native.Require(Native.SetWindowPos(h,after,0,0,0,0,Native.NoActivate|Native.NoOwnerZOrder|Native.AsyncPosition|3),"Unable to order late stack member.");
        Wait(key,()=>WindowIdentity.IsAlive(active)&&Native.GetWindow(h,3)==after&&
            ((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==top,"The late window could not be placed beneath the active member.");
        RequireStackBand(key,active);
    }
    public void Raise(Identity key,IReadOnlyList<Identity>? peers=null,bool restoreMinimized=true)
    {
        var h=Require(key);
        var verified=(peers??Array.Empty<Identity>()).Where(WindowIdentity.IsAlive).ToArray();
        var byHandle=verified.ToLookup(p=>p.Handle);
        foreach(var peer in verified)RequireStackBand(key,peer);
        if(restoreMinimized&&Native.IsIconic(h))Show(key,4,()=>!Native.IsIconic(h));
        Require(key);
        bool top=(Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0;
        foreach(var peer in verified.Where(WindowIdentity.IsAlive))RequireStackBand(key,peer);
        Native.Require(Native.SetWindowPos(h,0,0,0,0,0,Native.NoActivate|Native.NoOwnerZOrder|Native.AsyncPosition|3),"Unable to raise stack member.");
        Wait(key,()=>{
            if(((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)!=top)return false;
            var cursor=h;
            for(int i=0;i<10000;i++)
            {
                cursor=Native.GetWindow(cursor,3);
                if(cursor==0)return true;
                if(peers is null?((Native.GetWindowLongPtr(cursor,-20).ToInt64()&8)!=0)==top:byHandle[cursor].Any(WindowIdentity.IsAlive))return false;
            }
            return false;
        },"Stack order could not be verified.");
        foreach(var peer in verified.Where(WindowIdentity.IsAlive))RequireStackBand(key,peer);
    }
    public void Focus(Identity key)
    {
        var h=Require(key);
        if(Native.IsIconic(h))Show(key,4,()=>!Native.IsIconic(h));
        Require(key);
        Native.SetForegroundWindow(h);
        Wait(key,()=>Native.GetForegroundWindow()==h,"Windows refused foreground activation.");
    }
}
