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

    public static void Run(Action<bool,string> assert)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("SKIP native identity tests (Windows only)");
            return;
        }

        nint first = 0, second = 0;
        try
        {
            first = CreateWindowEx(0, "STATIC", "Window Focus identity test", 0x80000000, 0, 0, 100, 100, 0, 0, 0, 0);
            second = CreateWindowEx(0, "STATIC", "Window Focus identity test", 0x80000000, 0, 0, 100, 100, 0, 0, 0, 0);
            assert(first != 0 && second != 0, "Create native windows with identical titles");
            var one = WindowIdentity.TryGet(first);
            var two = WindowIdentity.TryGet(second);
            assert(one is {Marker:>0} && two is {Marker:>0}, "Assign native identity markers");
            assert(one != two && one!.RecordKey != two!.RecordKey, "Identical titles do not share identity");
            assert(WindowIdentity.TryGet(first) == one, "Repeated enumeration retains the same live identity");
            assert(WindowIdentity.IsAlive(one!), "Live native identity validates");
            assert(!WindowIdentity.IsAlive(one! with{Marker=one!.Marker ^ 1}), "Incorrect native marker rejected");
            assert(DestroyWindow(first), "Destroy native test window");
            first = 0;
            assert(!WindowIdentity.IsAlive(one!), "Destroyed window identity is rejected");
            assert(WindowIdentity.IsAlive(two!), "Other same-title window remains valid");
        }
        finally
        {
            if(first != 0) DestroyWindow(first);
            if(second != 0) DestroyWindow(second);
        }
    }
}
