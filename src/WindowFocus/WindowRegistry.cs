using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WindowFocus;

internal sealed record OpenWindow(Identity Key,string Title,string App,string? Path,Area Bounds,Monitor? Monitor,Guid DesktopId,bool? CurrentDesktop,bool Minimized,bool Maximized,bool Lost,bool Topmost,string WindowClass="",bool Restricted=false,Guid ObservationId=default,LocalWindowInfo? Local=null);
internal sealed class WindowRegistry
{
    private readonly DesktopService desktops;
    public ObservedWindows Observations {get;}=new();
    public OpenWindow Decorate(OpenWindow w)=>w with{Local=Observations.Get(w.ObservationId,w.Key)};
    public IReadOnlyDictionary<string,int> LastExclusions {get;private set;}=new Dictionary<string,int>();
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
        var ambiguous=identities.Values.OfType<string>().GroupBy(id=>id,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return raw.OrderByDescending(x=>(x.I.Flags&1)!=0).ThenBy(x=>x.I.Bounds.Left).ThenBy(x=>x.I.Bounds.Top)
            .Select((x,i)=>new Monitor(x.H,x.I.Device,i+1,x.I.Bounds.Area,x.I.Work.Area,(x.I.Flags&1)!=0,identities[x.H] is { } id && !ambiguous.Contains(id)?id:null)).ToArray();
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
        var processCache=new Dictionary<uint,(string Name,string? Path,long Started,bool Restricted)>();
        var excluded=new Dictionary<string,int>(StringComparer.Ordinal);
        void Exclude(string reason)=>excluded[reason]=excluded.GetValueOrDefault(reason)+1;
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
                    if(!Native.IsWindowVisible(h)){Exclude("Hidden");continue;}
                    uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
                    if(pid==Environment.ProcessId || pid==0 || thread==0){Exclude("Host or invalid window");continue;}
                    var cls=Native.Class(h);
                    if(cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"){Exclude("System shell");continue;}
                    var ex=Native.GetWindowLongPtr(h,-20).ToInt64();
                    bool app=(ex&0x40000)!=0;
                    if(!app && ((ex&0x80)!=0 || Native.GetWindow(h,4)!=0)){Exclude("Tool or owned window");continue;}
                    if((ex&0x08000000)!=0){Exclude("Non-activatable");continue;}
                    var title=Native.Title(h);
                    if(string.IsNullOrWhiteSpace(title)){Exclude("No title");continue;}
                    if(Native.DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && cloaked!=0 &&
                        ((cloaked&2)==0 || (cloaked&1)!=0)){Exclude("Cloaked");continue;}
                    var desktop=lookup.Identify(h);
                    if(!processCache.TryGetValue(pid,out var info))
                    {
                        using var p=Process.GetProcessById((int)pid);
                        string? path=null;
                        try { path=p.MainModule?.FileName; } catch(Win32Exception) { } catch(InvalidOperationException) { }
                        info=(p.ProcessName,path,WindowIdentity.StartTime(p),Native.Restricted(pid)); processCache[pid]=info;
                    }
                    var key=WindowIdentity.Observe(h,pid,thread,info.Started);
                    if(key is null || key.Pid!=pid){Exclude("Identity changed");continue;}
                    var rect=Native.Bounds(h);
                    bool min=Native.IsIconic(h),max=Native.IsZoomed(h);
                    var mon=monitors.FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
                    bool lost=Geometry.IsLost(rect,workAreas);
                    if(WindowIdentity.MatchesHandle(key)) result.Add(new(key,title,info.Name,info.Path,rect,mon,desktop.Id,desktop.Current,min,max,lost,(ex&8)!=0,cls,info.Restricted||key.Started<=0));
                    else Exclude("Identity changed");
                }
                catch(ArgumentException) { Exclude("Window exited"); }
                catch(InvalidOperationException) { Exclude("Window exited"); }
                catch(Win32Exception) { Exclude("Access unavailable"); }
            }
        });
        LastExclusions=excluded;
        var observations=Observations.Reconcile(result.Select(w=>new ObservationEvidence(w.Key,w.Path??w.App,w.WindowClass)));
        return result.Select(w=>w with{ObservationId=observations[w.Key.Handle]}).ToArray();
    }
}
