using System.IO;
using System.Diagnostics;

namespace WindowFocus;

internal sealed class WindowActions
{
    private readonly DesktopService desktops;
    private readonly Profiles? profiles;
    public WindowActions(DesktopService desktops,Profiles? profiles=null){this.desktops=desktops;this.profiles=profiles;}
    public OpenWindow BindAllowed(OpenWindow window)
    {
        if(window.Restricted||Native.Restricted(window.Key.Pid))throw new InvalidOperationException("The selected window is restricted by Windows integrity policy.");
        if(profiles is not null&&profiles.IgnoreRules.Count>0)
        {
            var current=WindowIdentity.TryGet(window.Key.Handle);
            if(current is null||!current.SameWindow(window.Key)||(window.Key.Marker!=0&&current.Marker!=window.Key.Marker))
                throw new InvalidOperationException("The selected window changed. Search again.");
            if(WorkspaceMatching.IsIgnored(profiles.IgnoreRules,current,window.Path??window.App,Native.Class(current.Handle),Native.Title(current.Handle)))
                throw new InvalidOperationException("This window is ignored. Restore it in Workspace first.");
        }
        return Bind(window);
    }
    public static OpenWindow Bind(OpenWindow w)
    {
        if(w.Key.Marker!=0){if(!WindowIdentity.IsAlive(w.Key))throw new InvalidOperationException("The selected window has closed. Search again.");return w;}
        if(!WindowIdentity.IsAlive(w.Key) || !string.Equals(Native.Title(w.Key.Handle),w.Title,StringComparison.Ordinal))
            throw new InvalidOperationException("The selected window changed. Search again.");
        var key=WindowIdentity.Bind(w.Key) ?? throw new InvalidOperationException("This window cannot be safely identified. It may be elevated or closed.");
        return w with{Key=key};
    }
    public static nint Check(OpenWindow w)
    {
        if(w.Key.Marker==0 || !WindowIdentity.IsAlive(w.Key)) throw new InvalidOperationException("The selected window has closed, changed, or cannot be safely identified. Search again; elevated windows may restrict access.");
        return w.Key.Handle;
    }
    public void Focus(OpenWindow w)
    {
        w=BindAllowed(w);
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
            if(!WindowIdentity.MatchesHandle(w.Key)) throw new InvalidOperationException("The window closed during activation.");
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
        w=BindAllowed(w);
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
        w=BindAllowed(w);
        var h=Check(w);
        var liveMonitors=WindowRegistry.Monitors();
        target=liveMonitors.FirstOrDefault(m=>m.Handle==target.Handle && m.Device==target.Device)
            ?? throw new InvalidOperationException("The selected monitor is disconnected.");
        Native.InPhysicalPixels(()=>{
            bool minimized=Native.IsIconic(h),maximized=Native.IsZoomed(h);
            Exception? failure=null;
            try
            {
                if(minimized||maximized) Show(w,9);
                maximized|=Native.IsZoomed(h);
                if(Native.IsZoomed(h)) Show(w,9);
                Check(w);
                var bounds=Native.Bounds(h);
                if(!bounds.Valid) throw new InvalidOperationException("Window bounds are unavailable.");
                var source=liveMonitors.FirstOrDefault(m=>m.Handle==Native.MonitorFromWindow(h,2));
                var area=center?Geometry.Center(bounds,target.Work):Geometry.Transfer(bounds,source?.Work??default,target.Work);
                var actual=MoveTo(area);
                if(!Geometry.PlacementMatches(actual,area) && actual.Valid)
                {
                    var corrected=center?Geometry.Center(actual,target.Work):Geometry.Transfer(
                        new Area(bounds.Left,bounds.Top,bounds.Left+actual.Width,bounds.Top+actual.Height),
                        source?.Work??default,target.Work);
                    if(!Geometry.PlacementMatches(actual,corrected)) actual=MoveTo(corrected);
                    area=corrected;
                }
                Check(w);
                if(!Geometry.PlacementMatches(actual,area) || Geometry.IsLost(actual,new[]{target.Work}) ||
                    Native.MonitorFromWindow(h,2)!=target.Handle || (center && !Geometry.IsCentered(actual,target.Work,16)))
                    throw new InvalidOperationException("The application did not accept the requested window placement.");
            }
            catch(Exception ex)
            {
                failure=ex;
                throw;
            }
            finally
            {
                if((!center || failure is not null) && WindowIdentity.MatchesHandle(w.Key))
                {
                    try
                    {
                        if(maximized && (Native.IsIconic(h)||!Native.IsZoomed(h))) Show(w,3);
                        if(minimized && !Native.IsIconic(h)) Show(w,6);
                    }
                    catch(Exception restoreError) when(failure is not null)
                    {
                        throw new AggregateException("Window placement and restoration both failed.",failure,restoreError);
                    }
                }
            }

            Area MoveTo(Area a)
            {
                Check(w);
                Native.Require(Native.SetWindowPos(h,0,a.Left,a.Top,a.Width,a.Height,Native.NoActivate|Native.NoZOrder|Native.NoOwnerZOrder|Native.AsyncPosition),"Unable to position window.");
                var actual=default(Area);
                for(int attempt=0;attempt<24;attempt++)
                {
                    Check(w);
                    actual=Native.Bounds(h);
                    if(Geometry.PlacementMatches(actual,a))return actual;
                    Thread.Sleep(25);
                }
                return actual;
            }
        });
    }
    public void Recover(OpenWindow w,Monitor target) => Position(w,target,true);
    public void CenterOnOwnMonitor(OpenWindow w)
    {
        w=BindAllowed(w);
        var h=Check(w);
        var monitors=WindowRegistry.Monitors();
        nint handle=0;
        Native.InPhysicalPixels(()=>handle=Native.MonitorFromWindow(h,2));
        Position(w,monitors.FirstOrDefault(m=>m.Handle==handle)??WindowRegistry.CurrentMonitor(),true);
    }
    public bool RecoverIfLost(OpenWindow w,Monitor target)
    {
        w=BindAllowed(w);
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
        w=BindAllowed(w);
        desktops.BringHere(w.Key);
        Position(w,target,true);
        Focus(w);
    }
    public void MoveDesktop(OpenWindow w,Guid id) => desktops.Move(BindAllowed(w).Key,id);
    public void Topmost(OpenWindow w,bool enabled)
    {
        w=BindAllowed(w);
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
    public void Close(OpenWindow w) => Native.Require(Native.PostMessage(Check(BindAllowed(w)),0x0010,0,0),"Unable to request window close.");
    public static bool IsLaunchSupported(OpenWindow w) => w.Path is not null &&
        w.App.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "explorer" or "brave" or "vivaldi" or "notepad" or "code";
    public static bool CanLaunch(OpenWindow w) => IsLaunchSupported(w) && File.Exists(w.Path);
    public void NewWindow(OpenWindow w)
    {
        w=BindAllowed(w);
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
