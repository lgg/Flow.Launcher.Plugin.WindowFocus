using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindowFocus;

internal sealed class WindowActions
{
    private readonly DesktopService desktops;
    public WindowActions(DesktopService desktops) => this.desktops=desktops;
    public static nint Check(OpenWindow w)
    {
        if(w.Key.Marker==0 || !WindowRegistry.Alive(w.Key)) throw new InvalidOperationException("The selected window has closed, changed, or cannot be safely identified. Search again; elevated windows may restrict access.");
        return w.Key.Handle;
    }
    public void Focus(OpenWindow w)
    {
        var h=Check(w);
        desktops.SwitchTo(h);
        Check(w);
        if(Native.IsIconic(h))
        {
            Native.ShowWindowAsync(h,9);
            for(int i=0;i<20 && Native.IsIconic(h);i++) Thread.Sleep(15);
        }
        Check(w);
        Native.SetForegroundWindow(h);
        for(int i=0;i<12;i++)
        {
            if(Native.GetForegroundWindow()==h) return;
            Thread.Sleep(15);
        }
        Native.FlashWindow(h,true);
        throw new InvalidOperationException("Windows refused foreground activation. The taskbar button was highlighted.");
    }
    public void Show(OpenWindow w,int command)
    {
        var h=Check(w);
        Native.ShowWindowAsync(h,command);
        for(int i=0;i<20;i++)
        {
            if(!WindowRegistry.Alive(w.Key)) throw new InvalidOperationException("The window closed.");
            bool success=command switch { 6=>Native.IsIconic(h),3=>Native.IsZoomed(h),9=>!Native.IsIconic(h),_=>false };
            if(success) return;
            Thread.Sleep(15);
        }
        throw new InvalidOperationException("The application did not accept the requested window state.");
    }
    public void Position(OpenWindow w,Monitor target,bool center)
    {
        var h=Check(w);
        if(!WindowRegistry.Monitors().Any(m=>m.Handle==target.Handle && m.Device==target.Device))
            throw new InvalidOperationException("The selected monitor is disconnected.");
        Native.InPhysicalPixels(()=>{
            bool minimized=Native.IsIconic(h),maximized=Native.IsZoomed(h);
            if(minimized||maximized) Show(w,9);
            if(Native.IsZoomed(h))
            {
                Native.ShowWindowAsync(h,9);
                for(int i=0;i<20 && Native.IsZoomed(h);i++) Thread.Sleep(15);
                if(Native.IsZoomed(h)) throw new InvalidOperationException("The window could not be restored to normal size.");
            }
            Check(w);
            var bounds=Native.Bounds(h);
            if(!bounds.Valid) throw new InvalidOperationException("Window bounds are unavailable.");
            var area=center?Geometry.Center(bounds,target.Work):Geometry.Transfer(bounds,w.Monitor?.Work??default,target.Work);
            Native.Require(Native.SetWindowPos(h,0,area.Left,area.Top,area.Width,area.Height,Native.NoActivate|Native.NoZOrder|Native.NoOwnerZOrder),"Unable to position window.");
            var actual=Native.Bounds(h);
            if(Geometry.IsLost(actual,new[]{target.Bounds})) throw new InvalidOperationException("The application refused to move to the selected monitor.");
            if(!center && maximized) Show(w,3);
        });
    }
    public void Recover(OpenWindow w,Monitor target) => Position(w,target,true);
    public void Bring(OpenWindow w,Monitor target)
    {
        desktops.BringHere(Check(w));
        Position(w,target,true);
        Focus(w);
    }
    public void MoveDesktop(OpenWindow w,Guid id) => desktops.Move(Check(w),id);
    public void Topmost(OpenWindow w)
    {
        var h=Check(w);
        bool top=(Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0;
        Native.Require(Native.SetWindowPos(h,new nint(top?-2:-1),0,0,0,0,Native.NoActivate|Native.NoOwnerZOrder|3),"Unable to change always-on-top.");
        if(((Native.GetWindowLongPtr(h,-20).ToInt64()&8)!=0)==top) throw new InvalidOperationException("Windows did not change always-on-top.");
    }
    public void Close(OpenWindow w) => Native.Require(Native.PostMessage(Check(w),0x0010,0,0),"Unable to request window close.");
    public static bool CanLaunch(OpenWindow w) => w.Path is not null && File.Exists(w.Path) &&
        w.App.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "explorer" or "brave" or "vivaldi" or "notepad" or "code";
    public void NewWindow(OpenWindow w)
    {
        Check(w);
        if(!CanLaunch(w)) throw new InvalidOperationException("This application has no supported new-window command.");
        string arg=w.App.ToLowerInvariant() switch { "chrome" or "msedge" or "brave" or "vivaldi" or "code"=>"--new-window","firefox"=>"-new-window about:blank","explorer"=>"/n",_=>"" };
        using var process=Process.Start(new ProcessStartInfo(w.Path!,arg){UseShellExecute=true});
    }
}
