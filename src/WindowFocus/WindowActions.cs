using System.IO;
using System.Diagnostics;

namespace WindowFocus;

internal sealed class WindowActions
{
    private readonly DesktopService desktops;
    public WindowActions(DesktopService desktops) => this.desktops=desktops;
    public static nint Check(OpenWindow w)
    {
        if(w.Key.Marker==0 || !WindowIdentity.IsAlive(w.Key)) throw new InvalidOperationException("The selected window has closed, changed, or cannot be safely identified. Search again; elevated windows may restrict access.");
        return w.Key.Handle;
    }
    public void Focus(OpenWindow w)
    {
        var h=Check(w);
        desktops.SwitchTo(w.Key);
        Check(w);
        if(Native.IsIconic(h))
        {
            Show(w,9);
        }
        Check(w);
        Native.SetForegroundWindow(h);
        for(int i=0;i<24;i++)
        {
            if(!WindowIdentity.IsAlive(w.Key)) throw new InvalidOperationException("The window closed during activation.");
            if(Native.GetForegroundWindow()==h) return;
            if(i==8) Native.SetForegroundWindow(h);
            Thread.Sleep(15);
        }
        Check(w);
        Native.Highlight(h);
        throw new InvalidOperationException("Windows refused foreground activation. The taskbar button was highlighted.");
    }
    public void Show(OpenWindow w,int command)
    {
        var h=Check(w);
        bool wasMinimized=Native.IsIconic(h);
        bool already=command switch { 6=>Native.IsIconic(h),3=>!Native.IsIconic(h)&&Native.IsZoomed(h),9=>!Native.IsIconic(h)&&!Native.IsZoomed(h),_=>false };
        if(already)return;
        Native.ShowWindowAsync(h,command);
        for(int i=0;i<20;i++)
        {
            if(!WindowIdentity.IsAlive(w.Key)) throw new InvalidOperationException("The window closed.");
            bool success=command switch { 6=>Native.IsIconic(h),3=>!Native.IsIconic(h)&&Native.IsZoomed(h),9=>!Native.IsIconic(h)&&(wasMinimized||!Native.IsZoomed(h)),_=>false };
            if(success) return;
            Thread.Sleep(15);
        }
        throw new InvalidOperationException("The application did not accept the requested window state.");
    }
    public void Position(OpenWindow w,Monitor target,bool center)
    {
        var h=Check(w);
        var liveMonitors=WindowRegistry.Monitors();
        target=liveMonitors.FirstOrDefault(m=>m.Handle==target.Handle && m.Device==target.Device)
            ?? throw new InvalidOperationException("The selected monitor is disconnected.");
        Native.InPhysicalPixels(()=>{
            bool minimized=Native.IsIconic(h),maximized=Native.IsZoomed(h);
            if(minimized||maximized) Show(w,9);
            maximized|=Native.IsZoomed(h);
            if(Native.IsZoomed(h)) Show(w,9);
            Check(w);
            var bounds=Native.Bounds(h);
            if(!bounds.Valid) throw new InvalidOperationException("Window bounds are unavailable.");
            var source=liveMonitors.FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
            var area=center?Geometry.Center(bounds,target.Work):Geometry.Transfer(bounds,source?.Work??default,target.Work);
            MoveTo(area);
            var actual=Native.Bounds(h);
            if(center && actual.Valid)
            {
                var corrected=Geometry.Center(actual,target.Work);
                if(Math.Abs(actual.Left-corrected.Left)>8 || Math.Abs(actual.Top-corrected.Top)>8) MoveTo(corrected);
                actual=Native.Bounds(h);
            }
            if(!actual.Valid || Geometry.IsLost(actual,new[]{target.Work}) || Native.MonitorFromWindow(h,2)!=target.Handle || (center && !Geometry.IsCentered(actual,target.Work,16)))
                throw new InvalidOperationException("The application refused to move to the selected monitor.");
            void MoveTo(Area a)
            {
                Check(w);
                Native.Require(Native.SetWindowPos(h,0,a.Left,a.Top,a.Width,a.Height,Native.NoActivate|Native.NoZOrder|Native.NoOwnerZOrder|Native.AsyncPosition),"Unable to position window.");
                for(int attempt=0;attempt<24;attempt++)
                {
                    Check(w);
                    var now=Native.Bounds(h);
                    if(now.Valid && Math.Abs(now.Left-a.Left)<=8 && Math.Abs(now.Top-a.Top)<=8 && Math.Abs(now.Width-a.Width)<=16 && Math.Abs(now.Height-a.Height)<=16) return;
                    Thread.Sleep(25);
                }
            }
            if(!center && maximized) Show(w,3);
            if(!center && minimized) Show(w,6);
        });
    }
    public void Recover(OpenWindow w,Monitor target) => Position(w,target,true);
    public void CenterOnOwnMonitor(OpenWindow w)
    {
        var h=Check(w);
        var monitors=WindowRegistry.Monitors();
        nint handle=0;
        Native.InPhysicalPixels(()=>handle=Native.MonitorFromWindow(h,2));
        Position(w,monitors.FirstOrDefault(m=>m.Handle==handle)??WindowRegistry.CurrentMonitor(),true);
    }
    public bool RecoverIfLost(OpenWindow w,Monitor target)
    {
        var h=Check(w);
        if(Native.IsIconic(h) || desktops.Identify(h).Current!=true) return false;
        bool lost=false;
        var monitors=WindowRegistry.Monitors();
        Native.InPhysicalPixels(()=>lost=Geometry.IsLost(Native.Bounds(h),monitors.Select(m=>m.Work)));
        if(!lost)return false;
        Recover(w,target);
        return true;
    }
    public void Bring(OpenWindow w,Monitor target)
    {
        desktops.BringHere(w.Key);
        Position(w,target,true);
        Focus(w);
    }
    public void MoveDesktop(OpenWindow w,Guid id) => desktops.Move(w.Key,id);
    public void Topmost(OpenWindow w,bool enabled)
    {
        var h=Check(w);
        if(((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==enabled)return;
        Native.Require(Native.SetWindowPos(h,new nint(enabled?-1:-2),0,0,0,0,Native.NoActivate|Native.NoOwnerZOrder|Native.AsyncPosition|3),"Unable to change always-on-top.");
        for(int i=0;i<20;i++)
        {
            Check(w);
            if(((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==enabled)return;
            Thread.Sleep(25);
        }
        throw new InvalidOperationException("Windows did not change always-on-top.");
    }
    public void Close(OpenWindow w) => Native.Require(Native.PostMessage(Check(w),0x0010,0,0),"Unable to request window close.");
    public static bool IsLaunchSupported(OpenWindow w) => w.Path is not null &&
        w.App.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "explorer" or "brave" or "vivaldi" or "notepad" or "code";
    public static bool CanLaunch(OpenWindow w) => IsLaunchSupported(w) && File.Exists(w.Path);
    public void NewWindow(OpenWindow w)
    {
        Check(w);
        if(!CanLaunch(w)) throw new InvalidOperationException("This application has no supported new-window command.");
        Launch(w.App,w.Path!);
    }
    public static readonly string[] SupportedApps={"chrome","msedge","firefox","explorer","brave","vivaldi","notepad","code"};
    public static string? InstalledPath(string app)
    {
        if(!SupportedApps.Contains(app,StringComparer.OrdinalIgnoreCase))return null;
        string exe=app+".exe";
        if(app is "explorer" or "notepad")
        {
            string system=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),exe);
            if(File.Exists(system))return system;
        }
        foreach(var hive in new[]{Microsoft.Win32.Registry.CurrentUser,Microsoft.Win32.Registry.LocalMachine})
        {
            using var key=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"+exe);
            string? path=(key?.GetValue(null) as string)?.Trim('"');
            if(path is not null && Path.IsPathFullyQualified(path) && File.Exists(path) && Path.GetFileName(path).Equals(exe,StringComparison.OrdinalIgnoreCase))
                return path;
        }
        return null;
    }
    public static void Launch(string app,string path)
    {
        if(!SupportedApps.Contains(app,StringComparer.OrdinalIgnoreCase) || !File.Exists(path) || !Path.GetFileName(path).Equals(app+".exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected application executable is unavailable.");
        string arg=app.ToLowerInvariant() switch {"chrome" or "msedge" or "brave" or "vivaldi" or "code"=>"--new-window","firefox"=>"-new-window about:blank","explorer"=>"/n",_=>""};
        using var process=Process.Start(new ProcessStartInfo(path,arg){UseShellExecute=true});
    }
}
