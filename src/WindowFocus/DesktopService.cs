using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using WindowsDesktop;

namespace WindowFocus;

internal sealed record DesktopInfo(Guid Id,int Number,string Name);

internal sealed class DesktopService : IDisposable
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
    private VirtualDesktopBinding? binding;
    public bool AdvancedEnabled {get;set;}

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void EnsureBinding() => binding ??= new VirtualDesktopBinding(typeof(VirtualDesktop).Assembly);

    public void Dispose()
    {
        binding?.Dispose();
        binding=null;
    }
    public string ListingStatus {get;private set;}="Not queried";
    public IReadOnlyList<DesktopInfo> List()
    {
        try
        {
            var list=ReadRegistry();
            ListingStatus=list.Count>0?"Registry metadata (read-only)":"Desktop names unavailable";
            return list;
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            ListingStatus=$"Desktop metadata unavailable ({ex.GetType().Name})";
            return Array.Empty<DesktopInfo>();
        }
    }

    private void RequireAdvanced()
    {
        if(!AdvancedEnabled)throw new InvalidOperationException("Cross-desktop actions are disabled for stability. Switch desktops manually, or explicitly enable advanced desktop actions in Window Focus settings.");
    }
    private static IReadOnlyList<DesktopInfo> ReadRegistry()
    {
        using var key=Registry.CurrentUser.OpenSubKey(RegistryPath);
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        using var session=Registry.CurrentUser.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{process.SessionId}\VirtualDesktops");
        var bytes=key?.GetValue("VirtualDesktopIDs") as byte[] ?? session?.GetValue("VirtualDesktopIDs") as byte[] ?? Array.Empty<byte>();
        var list=new List<DesktopInfo>();
        for(int i=0;i+16<=bytes.Length;i+=16)
        {
            var id=new Guid(bytes.AsSpan(i,16));
            if(id==Guid.Empty || list.Any(d=>d.Id==id))continue;
            using var nameKey=key?.OpenSubKey("Desktops\\"+id.ToString("B"));
            var name=nameKey?.GetValue("Name") as string;
            list.Add(new(id,list.Count+1,string.IsNullOrWhiteSpace(name)?$"Desktop {list.Count+1}":name));
        }
        return list;
    }
    public sealed class Lookup : IDisposable
    {
        private IManager? manager;
        internal Lookup()
        {
            try { manager=Manager; }
            catch(Exception ex) when(ex is COMException or InvalidCastException or TypeLoadException) { }
        }
        public (Guid Id,bool? Current) Identify(nint h)
        {
            if(manager is null)return (Guid.Empty,null);
            try
            {
                Guid id=manager.GetWindowDesktopId(h,out var value)==0?value:Guid.Empty;
                bool? current=manager.IsWindowOnCurrentVirtualDesktop(h,out bool isCurrent)==0?isCurrent:null;
                return (id,current);
            }
            catch(COMException) { return (Guid.Empty,null); }
        }
        public void Dispose()
        {
            if(manager is not null)
            {
                Marshal.ReleaseComObject(manager);
                manager=null;
            }
        }
    }

    public Lookup CreateLookup() => new();
    public (Guid Id,bool? Current) Identify(nint h)
    {
        using var lookup=CreateLookup();
        return lookup.Identify(h);
    }

    private static nint Require(Identity key)
    {
        if(key.Marker==0 || !WindowIdentity.MatchesHandle(key))throw new InvalidOperationException("The selected window is no longer available.");
        return key.Handle;
    }
    public void SwitchTo(Identity key)
    {
        var h=Require(key);
        var info=Identify(h);
        if(info.Current==true) return;
        if(info.Current is null)
        {
            if(Native.DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && (cloaked&2)!=0)
                throw new InvalidOperationException("Windows could not identify the virtual desktop for this hidden window.");
            return;
        }
        RequireAdvanced();
        SwitchNative(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SwitchNative(Identity key)
    {
        EnsureBinding();
        var target=VirtualDesktop.FromHwnd(Require(key)) ?? throw new InvalidOperationException("The window's desktop is unavailable.");
        Require(key);
        target.Switch();
        using var lookup=CreateLookup();
        for(int i=0;i<20;i++)
        {
            if(lookup.Identify(Require(key)).Current==true) return;
            Thread.Sleep(25);
        }
        throw new InvalidOperationException("Windows did not switch to the target desktop.");
    }
    public void BringHere(Identity key)
    {
        var h=Require(key);
        if(Identify(h).Current==true) return;
        RequireAdvanced();
        BringNative(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void BringNative(Identity key)
    {
        EnsureBinding();
        var target=VirtualDesktop.Current;
        VirtualDesktop.MoveToDesktop(Require(key),target);
        using var lookup=CreateLookup();
        for(int i=0;i<20;i++){if(lookup.Identify(Require(key)).Current==true)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the current desktop.");
    }
    public void Move(Identity key,Guid id)
    {
        Require(key);
        RequireAdvanced();
        MoveNative(key,id);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void MoveNative(Identity key,Guid id)
    {
        EnsureBinding();
        var target=VirtualDesktop.GetDesktops().FirstOrDefault(d=>d.Id==id) ?? throw new InvalidOperationException("The desktop no longer exists.");
        if(VirtualDesktop.IsPinnedWindow(Require(key))) throw new InvalidOperationException("This window is pinned to every desktop.");
        VirtualDesktop.MoveToDesktop(Require(key),target);
        using var lookup=CreateLookup();
        for(int i=0;i<20;i++){if(lookup.Identify(Require(key)).Id==id)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the selected desktop.");
    }
}
