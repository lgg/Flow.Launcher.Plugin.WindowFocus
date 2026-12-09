using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;

namespace WindowFocus;

internal static class Native
{
    [DllImport("kernel32.dll",SetLastError=true)] private static extern nint OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)] bool inherit,uint pid);
    [DllImport("kernel32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool OpenProcessToken(nint process,uint access,out nint token);
    [DllImport("advapi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetTokenInformation(nint token,int type,nint buffer,uint length,out uint needed);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthority(nint sid,uint index);
    private static readonly Lazy<int?> OwnIntegrity=new(()=>Integrity((uint)Environment.ProcessId));
    private static int? Integrity(uint pid)
    {
        nint process=OpenProcess(0x1000,false,pid);
        if(process==0)return null;
        try
        {
            if(!OpenProcessToken(process,8,out nint token))return null;
            try
            {
                GetTokenInformation(token,25,0,0,out uint size);
                if(size< (uint)IntPtr.Size||size>65536)return null;
                nint buffer=Marshal.AllocHGlobal((int)size);
                try
                {
                    if(!GetTokenInformation(token,25,buffer,size,out _))return null;
                    nint sid=Marshal.ReadIntPtr(buffer);
                    if(sid==0)return null;
                    nint countPtr=GetSidSubAuthorityCount(sid);
                    if(countPtr==0)return null;
                    byte count=Marshal.ReadByte(countPtr);
                    if(count==0)return null;
                    nint rid=GetSidSubAuthority(sid,(uint)(count-1));
                    return rid==0?null:Marshal.ReadInt32(rid);
                }
                finally{Marshal.FreeHGlobal(buffer);}
            }
            finally{CloseHandle(token);}
        }
        finally{CloseHandle(process);}
    }
    internal static bool Restricted(uint pid)=>OwnIntegrity.Value is not { } own||Integrity(pid) is not { } other||other>own;

    internal const string Marker = "lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2";
    internal const uint NoActivate = 0x0010, NoZOrder = 0x0004, NoOwnerZOrder = 0x0200, AsyncPosition = 0x4000;
    internal delegate bool EnumWindow(nint hwnd, nint state);
    internal delegate bool EnumMonitor(nint monitor,nint dc,nint rect,nint state);
    internal delegate void WinEvent(nint hook,uint evt,nint hwnd,int obj,int child,uint thread,uint time);
    [StructLayout(LayoutKind.Sequential)] internal struct Rect
    {
        public int Left,Top,Right,Bottom;
        public readonly Area Area => new(Left,Top,Right,Bottom);
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] internal struct MonitorInfo
    {
        public int Size;
        public Rect Bounds,Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Placement
    {
        public int Length,Flags,ShowCmd;
        public Point Min,Max;
        public Rect Normal;
    }
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumWindows(EnumWindow callback,nint state);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetWindowText(nint hwnd,StringBuilder text,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetClassName(nint hwnd,StringBuilder text,int max);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool ShowWindowAsync(nint hwnd,int command);
    [StructLayout(LayoutKind.Sequential)] private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags,Count,Timeout;
    }
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool FlashWindowEx(ref FlashInfo info);
    internal static void Highlight(nint hwnd)
    {
        var info=new FlashInfo{Size=(uint)Marshal.SizeOf<FlashInfo>(),Window=hwnd,Flags=2,Count=3};
        FlashWindowEx(ref info);
    }
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowPlacement(nint hwnd,ref Placement placement);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point,uint flags);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumDisplayMonitors(nint dc,nint rect,EnumMonitor callback,nint state);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] internal static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool SetProp(nint hwnd,string name,nint value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern nint GetProp(nint hwnd,string name);
    [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool PostMessage(nint hwnd,uint msg,nint wp,nint lp);
    [DllImport("user32.dll")] internal static extern nint SetWinEventHook(uint min,uint max,nint module,WinEvent callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint hwnd,uint attribute,out int value,int size);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string device,uint index,ref DisplayDevice output,uint flags);

    internal static string? DisplayInterface(string device)
    {
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(uint i=0;i<32;i++)
        {
            var d=new DisplayDevice{Size=Marshal.SizeOf<DisplayDevice>(),Name="",Description="",Id="",Key=""};
            if(!EnumDisplayDevices(device,i,ref d,1))break;
            if((d.Flags&1)!=0&&!string.IsNullOrWhiteSpace(d.Id))ids.Add(d.Id);
        }
        return ids.Count==1?ids.Single().ToUpperInvariant():null;
    }

    internal static string Title(nint h)
    {
        var sb=new StringBuilder(2048); GetWindowText(h,sb,sb.Capacity); return sb.ToString();
    }
    internal static string Class(nint h)
    {
        var sb=new StringBuilder(256); GetClassName(h,sb,sb.Capacity); return sb.ToString();
    }
    internal static void Require(bool ok,string message)
    {
        if(!ok) throw new Win32Exception(Marshal.GetLastWin32Error(),message);
    }
    internal static void InPhysicalPixels(Action action)
    {
        nint old=SetThreadDpiAwarenessContext(new nint(-4));
        if(old==0) throw new InvalidOperationException("Could not enter per-monitor DPI awareness.");
        try { action(); } finally { if(old!=0) SetThreadDpiAwarenessContext(old); }
    }
    internal static Area Bounds(nint h)
    {
        if (!IsIconic(h)) return GetWindowRect(h,out var r)?r.Area:default;
        return NormalBounds(h);
    }
    internal static Area NormalBounds(nint h)
    {
        var p=new Placement{Length=Marshal.SizeOf<Placement>()};
        if(!GetWindowPlacement(h,ref p)) return default;
        var mi=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>(),Device=""};
        var a=p.Normal.Area;
        if((GetWindowLongPtr(h,-20).ToInt64()&0x80)==0 && GetMonitorInfo(MonitorFromWindow(h,2),ref mi))
        {
            int dx=mi.Work.Left-mi.Bounds.Left,dy=mi.Work.Top-mi.Bounds.Top;
            return new(a.Left+dx,a.Top+dy,a.Right+dx,a.Bottom+dy);
        }
        return a;
    }
}
