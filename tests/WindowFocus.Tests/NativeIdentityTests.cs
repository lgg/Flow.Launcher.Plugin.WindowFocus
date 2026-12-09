using System.IO;
using System.Runtime.InteropServices;
using WindowFocus;

internal static class NativeIdentityTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowText(nint hwnd, string title);

    public static void Run(Action<bool,string> assert)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("SKIP native identity tests (Windows only)");
            return;
        }

        nint first = 0, second = 0;
        string folder=Path.Combine(Path.GetTempPath(),"WindowFocus-tests-"+Guid.NewGuid().ToString("N"));
        try
        {
            first = CreateWindowEx(0, "STATIC", "Window Focus identity test", 0x80000000, 0, 0, 100, 100, 0, 0, 0, 0);
            second = CreateWindowEx(0, "STATIC", "Window Focus identity test", 0x80000000, 0, 0, 100, 100, 0, 0, 0, 0);
            assert(first != 0 && second != 0, "Create native windows with identical titles");
            var observed=WindowIdentity.TryGet(first);
            assert(observed is {Marker:0,Started:>0} && Native.GetProp(first,Native.Marker)==0,"Observation never writes a window property");
            assert(WindowIdentity.TryGet(first)==observed && Native.GetProp(first,Native.Marker)==0,"Repeated observation remains read-only");
            var one=WindowIdentity.Bind(observed!);
            var two=WindowIdentity.TryGet(second,mark:true);
            assert(one is not null && one.SameWindow(observed!) && one.Marker>0,"Explicit binding promotes a read-only identity");
            assert(WindowIdentity.IsAlive(observed!),"Existing read-only observation remains valid after explicit binding");
            assert(one is {Marker:>0} && two is {Marker:>0}, "Assign native identity markers");
            assert(one != two && one!.RecordKey != two!.RecordKey, "Identical titles do not share identity");
            assert(WindowIdentity.TryGet(first) == one, "Repeated enumeration retains the same live identity");
            assert(WindowIdentity.IsAlive(one!), "Live native identity validates");
            assert(!WindowIdentity.IsAlive(one! with{Marker=one!.Marker ^ 1}), "Incorrect native marker rejected");
            var path=Path.Combine(folder,"settings.json");
            var exported=Path.Combine(folder,"portable.json");
            var profiles=new Profiles(path);
            profiles.Set(one!,new Profile("Work","Development",true));
            profiles.Set(two!,new Profile("Personal","Home",false));
            assert(profiles.Get(one!).Alias=="Work" && profiles.Get(two!).Alias=="Personal","Distinct aliases for identical titles");
            assert(SetWindowText(first,"Changed tab title"),"Change native window title");
            assert(WindowIdentity.TryGet(first)==one && profiles.Get(one!).Alias=="Work","Alias survives a real title change");
            profiles=new Profiles(path);
            assert(profiles.LoadError is null && profiles.Get(one!).Favorite && profiles.Get(two!).Group=="Home","Live aliases and groups survive settings reload");
            var monitor=new WindowFocus.Monitor(1,"test-display",1,new Area(0,0,800,600),new Area(0,0,800,560),true);
            profiles.RenameMonitor(monitor,"Main");
            profiles.Options(false,true);
            assert(!profiles.AdvancedDesktopActions,"Advanced desktop integration defaults to disabled");
            assert(!profiles.UseDialogEditor,"Inline naming is the default");
            profiles.SetDialogEditor(true);
            assert(new Profiles(path).UseDialogEditor,"Dialog preference persists");
            profiles.SetAdvancedDesktopActions(true);
            profiles.Export(exported);
            var portable=new Profiles(exported);
            assert(!portable.AdvancedDesktopActions,"Portable settings cannot enable advanced desktop operations");
            assert(portable.Get(one!).Alias=="" && portable.Get(two!).Alias=="","Portable settings exclude live aliases");
            assert(portable.MonitorName(monitor)=="M1 · Main" && !portable.PreferNamed && portable.CurrentOnly,"Portable settings retain monitor names and options");
            profiles.Options(true,false);
            profiles.Import(exported);
            assert(profiles.AdvancedDesktopActions,"Import preserves explicit local advanced-desktop consent");
            assert(!profiles.PreferNamed && profiles.CurrentOnly && profiles.Get(one!).Alias=="Work","Import updates preferences without discarding live aliases");
            bool blocked=false;
            try { profiles.Export(path); } catch(InvalidOperationException) { blocked=true; }
            assert(blocked && new Profiles(path).Get(one!).Alias=="Work","Export cannot overwrite active settings");
            assert(DestroyWindow(first), "Destroy native test window");
            first = 0;
            assert(!WindowIdentity.IsAlive(one!), "Destroyed window identity is rejected");
            assert(WindowIdentity.IsAlive(two!), "Other same-title window remains valid");
            profiles.Options(true,true);
            var reloaded=new Profiles(path);
            assert(reloaded.Get(one!).Alias=="" && reloaded.Get(two!).Alias=="Personal","Closed aliases absent from live search without removing live aliases");
            assert(reloaded.ReadWorkspace().Profiles.Any(p=>p.Details.Alias=="Work"&&p.Binding==one!.RecordKey),"Closed durable profile remains available for rebinding");
            var broken=Path.Combine(folder,"broken.json");
            File.WriteAllText(broken,"{invalid json");
            var recovered=new Profiles(broken);
            assert(recovered.LoadError is not null,"Malformed settings detected");
            recovered.Options(false,false);
            assert(Directory.GetFiles(folder,"broken.json.invalid-*").Length==1 && new Profiles(broken).LoadError is null,"Malformed settings backed up before recovery");
        }
        finally
        {
            if(first != 0) DestroyWindow(first);
            if(second != 0) DestroyWindow(second);
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }
    }
}
