using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WindowFocus;

internal sealed record Monitor(nint Handle,string Device,int Number,Area Bounds,Area Work,bool Primary);

internal sealed record OpenWindow(Identity Key,string Title,string App,string? Path,Area Bounds,Monitor? Monitor,Guid DesktopId,bool? CurrentDesktop,bool Minimized,bool Maximized,bool Lost,bool Topmost);
internal sealed class WindowRegistry
{
    private readonly DesktopService desktops;
    private static readonly object identityGate=new();
    public WindowRegistry(DesktopService desktops) => this.desktops=desktops;
    public static IReadOnlyList<Monitor> Monitors()
    {
        var raw=new List<(nint H,Native.MonitorInfo I)>();
        Native.InPhysicalPixels(()=>Native.Require(Native.EnumDisplayMonitors(0,0,(h,_,_,_)=>{
            var mi=new Native.MonitorInfo{Size=Marshal.SizeOf<Native.MonitorInfo>(),Device=""};
            if(Native.GetMonitorInfo(h,ref mi)) raw.Add((h,mi));
            return true;
        },0),"Unable to enumerate monitors."));
        return raw.OrderByDescending(x=>(x.I.Flags&1)!=0).ThenBy(x=>x.I.Bounds.Left).ThenBy(x=>x.I.Bounds.Top)
            .Select((x,i)=>new Monitor(x.H,x.I.Device,i+1,x.I.Bounds.Area,x.I.Work.Area,(x.I.Flags&1)!=0)).ToArray();
    }
    public static Monitor CurrentMonitor()
    {
        nint target=0;
        Native.InPhysicalPixels(()=>{ if(Native.GetCursorPos(out var p)) target=Native.MonitorFromPoint(p,2); });
        var list=Monitors();
        return list.FirstOrDefault(m=>m.Handle==target) ?? list.FirstOrDefault(m=>m.Primary) ?? throw new InvalidOperationException("No monitor is available.");
    }
    private static Identity Key(nint h,bool mark)
    {
        uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
        if(thread==0 || pid==0) throw new InvalidOperationException("The window has closed.");
        using var proc=Process.GetProcessById((int)pid);
        long started;
        try { started=proc.StartTime.ToUniversalTime().Ticks; }
        catch(Win32Exception) { started=0; }
        lock(identityGate)
        {
            long token=Native.GetProp(h,Native.Marker).ToInt64();
            if(token==0 && mark && started!=0)
            {
                long candidate=BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8)) & long.MaxValue;
                if(candidate==0) candidate=1;
                if(Native.SetProp(h,Native.Marker,new nint(candidate))) token=Native.GetProp(h,Native.Marker).ToInt64();
            }
            if(Native.GetWindowThreadProcessId(h,out uint currentPid)!=thread || currentPid!=pid)
                throw new InvalidOperationException("The window changed during identification.");
            return new(h,pid,thread,started,token);
        }
    }
    public static Identity? TryIdentity(nint h)
    {
        try { return Key(h,true); }
        catch(ArgumentException) { return null; }
        catch(InvalidOperationException) { return null; }
        catch(Win32Exception) { return null; }
    }
    public static bool Alive(Identity key)
    {
        if(!Native.IsWindow(key.Handle)) return false;
        try { return Key(key.Handle,false)==key; }
        catch(ArgumentException) { return false; }
        catch(InvalidOperationException) { return false; }
        catch(Win32Exception) { return false; }
    }
    public IReadOnlyList<OpenWindow> Scan()
    {
        var monitors=Monitors();
        var result=new List<OpenWindow>();
        var processCache=new Dictionary<uint,(string Name,string? Path)>();
        Native.InPhysicalPixels(()=>Native.Require(Native.EnumWindows((h,_)=>{
            try
            {
                if(!Native.IsWindowVisible(h)) return true;
                var cls=Native.Class(h);
                if(cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
                var ex=Native.GetWindowLongPtr(h,-20).ToInt64();
                bool app=(ex&0x40000)!=0;
                if(!app && ((ex&0x80)!=0 || Native.GetWindow(h,4)!=0)) return true;
                if((ex&0x08000000)!=0) return true;
                var title=Native.Title(h);
                if(string.IsNullOrWhiteSpace(title)) return true;
                Native.GetWindowThreadProcessId(h,out uint pid);
                if(pid==Environment.ProcessId || pid==0) return true;
                var desktop=desktops.Identify(h);
                if(Native.DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && cloaked!=0
                    && (desktop.Current!=false || (cloaked&2)==0 || (cloaked&1)!=0)) return true;
                if(!processCache.TryGetValue(pid,out var info))
                {
                    using var p=Process.GetProcessById((int)pid);
                    string? path=null;
                    try { path=p.MainModule?.FileName; } catch(Win32Exception) { } catch(InvalidOperationException) { }
                    info=(p.ProcessName,path); processCache[pid]=info;
                }
                var key=Key(h,true);
                if(key.Pid!=pid)return true;
                title=Native.Title(h);
                if(string.IsNullOrWhiteSpace(title))return true;
                var rect=Native.Bounds(h);
                bool min=Native.IsIconic(h),max=Native.IsZoomed(h);
                var mon=monitors.FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
                bool lost=Geometry.IsLost(rect,monitors.Select(m=>m.Work));
                if(Alive(key)) result.Add(new(key,title,info.Name,info.Path,rect,mon,desktop.Id,desktop.Current,min,max,lost,(ex&8)!=0));
            }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
            catch(Win32Exception) { }
            return true;
        },0),"Unable to enumerate windows."));
        return result;
    }
}
