using System.Runtime.InteropServices;
using Microsoft.Win32;
using WindowsDesktop;

namespace WindowFocus;

internal sealed record DesktopInfo(Guid Id,int Number,string Name);

internal sealed class DesktopService
{
    [ComImport,Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint hwnd,[MarshalAs(UnmanagedType.Bool)] out bool current);
        [PreserveSig] int GetWindowDesktopId(nint hwnd,out Guid id);
        [PreserveSig] int MoveWindowToDesktop(nint hwnd,ref Guid id);
    }
    private static IManager Manager => (IManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"),true)!)!;
    private const string RegistryPath=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    public IReadOnlyList<DesktopInfo> List()
    {
        try
        {
            var list=VirtualDesktop.GetDesktops().Select((d,i)=>new DesktopInfo(d.Id,i+1,string.IsNullOrWhiteSpace(d.Name)?$"Desktop {i+1}":d.Name)).ToArray();
            if(list.Length>0)return list;
        }
        catch(Exception ex) when(ex is COMException or NotSupportedException or TypeInitializationException or InvalidOperationException or System.Reflection.TargetInvocationException or TypeLoadException or InvalidCastException)
        {
            // The documented COM API can remain usable when the internal desktop interface changes between Windows builds.
        }
        return ReadRegistry();
    }
    private static IReadOnlyList<DesktopInfo> ReadRegistry()
    {
        using var key=Registry.CurrentUser.OpenSubKey(RegistryPath);
        var bytes=key?.GetValue("VirtualDesktopIDs") as byte[] ?? Array.Empty<byte>();
        var list=new List<DesktopInfo>();
        for(int i=0;i+16<=bytes.Length;i+=16)
        {
            var id=new Guid(bytes.AsSpan(i,16));
            using var nameKey=key?.OpenSubKey("Desktops\\"+id.ToString("B"));
            list.Add(new(id,list.Count+1,nameKey?.GetValue("Name") as string ?? $"Desktop {list.Count+1}"));
        }
        return list;
    }
    public (Guid Id,bool? Current) Identify(nint h)
    {
        IManager? m=null;
        try
        {
            m=Manager;
            Guid id=m.GetWindowDesktopId(h,out var value)==0?value:Guid.Empty;
            bool? current=m.IsWindowOnCurrentVirtualDesktop(h,out bool isCurrent)==0?isCurrent:null;
            return (id,current);
        }
        catch(Exception ex) when(ex is COMException or InvalidCastException or TypeLoadException) { return (Guid.Empty,null); }
        finally { if(m is not null) Marshal.ReleaseComObject(m); }
    }
    public void SwitchTo(nint h)
    {
        var info=Identify(h);
        if(info.Current==true) return;
        if(info.Current is null)
        {
            if(Native.DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && (cloaked&2)!=0)
                throw new InvalidOperationException("Windows could not identify the virtual desktop for this hidden window.");
            return;
        }
        var target=VirtualDesktop.FromHwnd(h) ?? throw new InvalidOperationException("The window's desktop is unavailable.");
        target.Switch();
        for(int i=0;i<20;i++)
        {
            if(Identify(h).Current==true) return;
            Thread.Sleep(25);
        }
        throw new InvalidOperationException("Windows did not switch to the target desktop.");
    }
    public void BringHere(nint h)
    {
        if(Identify(h).Current==true) return;
        VirtualDesktop.MoveToDesktop(h,VirtualDesktop.Current);
        for(int i=0;i<20;i++){if(Identify(h).Current==true)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the current desktop.");
    }
    public void Move(nint h,Guid id)
    {
        var target=VirtualDesktop.GetDesktops().FirstOrDefault(d=>d.Id==id) ?? throw new InvalidOperationException("The desktop no longer exists.");
        if(VirtualDesktop.IsPinnedWindow(h)) throw new InvalidOperationException("This window is pinned to every desktop.");
        VirtualDesktop.MoveToDesktop(h,target);
        for(int i=0;i<20;i++){if(Identify(h).Id==id)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the selected desktop.");
    }
}
