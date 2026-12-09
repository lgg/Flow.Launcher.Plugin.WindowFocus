using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WindowFocus;

internal sealed record OpenWindow(Identity Key,string Title,string App,string? Path,Area Bounds,Monitor? Monitor,Guid DesktopId,bool? CurrentDesktop,bool Minimized,bool Maximized,bool Lost,bool Topmost,string WindowClass="");
internal sealed class WindowRegistry
{
    private readonly DesktopService desktops;
    public WindowRegistry(DesktopService desktops) => this.desktops=desktops;
    public static IReadOnlyList<Monitor> Monitors()
    {
        var raw=new List<(nint H,Native.MonitorInfo I)>();
        Native.InPhysicalPixels(()=>{
            var handles=new List<nint>();
            Native.Require(Native.EnumDisplayMonitors(0,0,(h,_,_,_)=>{handles.Add(h);return true;},0),"Unable to enumerate monitors.");
            foreach(var h in handles)
            {
                var mi=new Native.MonitorInfo{Size=Marshal.SizeOf<Native.MonitorInfo>(),Device=""};
                if(!Native.GetMonitorInfo(h,ref mi))throw new InvalidOperationException("The monitor topology changed. Search again.");
                if(!mi.Bounds.Area.Valid || !mi.Work.Area.Valid)throw new InvalidOperationException("Windows returned an invalid monitor work area.");
                raw.Add((h,mi));
            }
        });
        var identities=raw.ToDictionary(x=>x.H,x=>Native.DisplayInterface(x.I.Device));
        var ambiguous=identities.Values.Where(id=>id is not null).GroupBy(id=>id,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return raw.OrderByDescending(x=>(x.I.Flags&1)!=0).ThenBy(x=>x.I.Bounds.Left).ThenBy(x=>x.I.Bounds.Top)
            .Select((x,i)=>new Monitor(x.H,x.I.Device,i+1,x.I.Bounds.Area,x.I.Work.Area,(x.I.Flags&1)!=0,ambiguous.Contains(identities[x.H])?null:identities[x.H])).ToArray();
    }
    public static Monitor CurrentMonitor()
    {
        nint target=0;
        Native.InPhysicalPixels(()=>{ if(Native.GetCursorPos(out var p)) target=Native.MonitorFromPoint(p,2); });
        var list=Monitors();
        return list.FirstOrDefault(m=>m.Handle==target) ?? list.FirstOrDefault(m=>m.Primary) ?? throw new InvalidOperationException("No monitor is available.");
    }
    public IReadOnlyList<OpenWindow> Scan(IReadOnlyList<Monitor> monitors,CancellationToken token)
    {
        var result=new List<OpenWindow>();
        var processCache=new Dictionary<uint,(string Name,string? Path,long Started)>();
        var workAreas=monitors.Select(m=>m.Work).ToArray();
        using var lookup=desktops.CreateLookup();
        Native.InPhysicalPixels(()=>{
            var handles = new List<nint>();
            Native.Require(Native.EnumWindows((h,_)=>{handles.Add(h);return true;},0),"Unable to enumerate windows.");
            foreach(var h in handles)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if(!Native.IsWindowVisible(h)) continue;
                    uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
                    if(pid==Environment.ProcessId || pid==0 || thread==0) continue;
                    var cls=Native.Class(h);
                    if(cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") continue;
                    var ex=Native.GetWindowLongPtr(h,-20).ToInt64();
                    bool app=(ex&0x40000)!=0;
                    if(!app && ((ex&0x80)!=0 || Native.GetWindow(h,4)!=0)) continue;
                    if((ex&0x08000000)!=0) continue;
                    var title=Native.Title(h);
                    if(string.IsNullOrWhiteSpace(title)) continue;
                    if(Native.DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && cloaked!=0 &&
                        ((cloaked&2)==0 || (cloaked&1)!=0))continue;
                    var desktop=lookup.Identify(h);
                    if(!processCache.TryGetValue(pid,out var info))
                    {
                        using var p=Process.GetProcessById((int)pid);
                        string? path=null;
                        try { path=p.MainModule?.FileName; } catch(Win32Exception) { } catch(InvalidOperationException) { }
                        info=(p.ProcessName,path,WindowIdentity.StartTime(p)); processCache[pid]=info;
                    }
                    var key=WindowIdentity.Observe(h,pid,thread,info.Started);
                    if(key is null || key.Pid!=pid)continue;
                    var rect=Native.Bounds(h);
                    bool min=Native.IsIconic(h),max=Native.IsZoomed(h);
                    var mon=monitors.FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
                    bool lost=Geometry.IsLost(rect,workAreas);
                    if(WindowIdentity.MatchesHandle(key)) result.Add(new(key,title,info.Name,info.Path,rect,mon,desktop.Id,desktop.Current,min,max,lost,(ex&8)!=0,cls));
                }
                catch(ArgumentException) { }
                catch(InvalidOperationException) { }
                catch(Win32Exception) { }
            }
        });
        return result;
    }
}
