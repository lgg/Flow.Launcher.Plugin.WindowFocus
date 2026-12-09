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
    private long nextInternalAttempt;
    private VirtualDesktopBinding? binding;
    public Exception? LastListingError {get;private set;}

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void EnsureBinding() => binding ??= new VirtualDesktopBinding(typeof(VirtualDesktop).Assembly);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private IReadOnlyList<DesktopInfo> ListNative()
    {
        EnsureBinding();
        return VirtualDesktop.GetDesktops().Select((d,i)=>new DesktopInfo(d.Id,i+1,string.IsNullOrWhiteSpace(d.Name)?$"Desktop {i+1}":d.Name)).ToArray();
    }

    public void Dispose()
    {
        binding?.Dispose();
        binding=null;
    }
    public string ListingStatus {get;private set;}="Not queried";
    public IReadOnlyList<DesktopInfo> List()
    {
        if(Environment.TickCount64>=nextInternalAttempt)
        {
            try
            {
                var list=ListNative();
                LastListingError=null;
                if(list.Count>0){ListingStatus="Shell desktop API";return list;}
                ListingStatus="Shell API returned no desktops; registry fallback";
                nextInternalAttempt=Environment.TickCount64+10000;
            }
            catch(Exception ex) when(ex is not OutOfMemoryException and not AccessViolationException and not StackOverflowException)
            {
                LastListingError=ex;
                nextInternalAttempt=Environment.TickCount64+10000;
                ListingStatus=$"Registry fallback ({ex.GetType().Name})";
            }
        }
        try { return ReadRegistry(); }
        catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            ListingStatus=$"Desktop discovery unavailable ({ex.GetType().Name})";
            return Array.Empty<DesktopInfo>();
        }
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
        if(key.Marker==0 || !WindowIdentity.IsAlive(key))throw new InvalidOperationException("The selected window is no longer available.");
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
        SwitchNative(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SwitchNative(Identity key)
    {
        EnsureBinding();
        var target=VirtualDesktop.FromHwnd(Require(key)) ?? throw new InvalidOperationException("The window's desktop is unavailable.");
        Require(key);
        target.Switch();
        for(int i=0;i<20;i++)
        {
            if(Identify(Require(key)).Current==true) return;
            Thread.Sleep(25);
        }
        throw new InvalidOperationException("Windows did not switch to the target desktop.");
    }
    public void BringHere(Identity key)
    {
        var h=Require(key);
        if(Identify(h).Current==true) return;
        BringNative(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void BringNative(Identity key)
    {
        EnsureBinding();
        var target=VirtualDesktop.Current;
        VirtualDesktop.MoveToDesktop(Require(key),target);
        for(int i=0;i<20;i++){if(Identify(Require(key)).Current==true)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the current desktop.");
    }
    public void Move(Identity key,Guid id)
    {
        Require(key);
        MoveNative(key,id);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void MoveNative(Identity key,Guid id)
    {
        EnsureBinding();
        var target=VirtualDesktop.GetDesktops().FirstOrDefault(d=>d.Id==id) ?? throw new InvalidOperationException("The desktop no longer exists.");
        if(VirtualDesktop.IsPinnedWindow(Require(key))) throw new InvalidOperationException("This window is pinned to every desktop.");
        VirtualDesktop.MoveToDesktop(Require(key),target);
        for(int i=0;i<20;i++){if(Identify(Require(key)).Id==id)return;Thread.Sleep(25);}
        throw new InvalidOperationException("Windows did not move the window to the selected desktop.");
    }
}
