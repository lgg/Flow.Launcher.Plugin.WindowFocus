using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace WindowFocus;

internal static class WindowIdentity
{
    private static readonly object identityGate = new();

    internal static long StartTime(Process process)
    {
        try { return process.StartTime.ToUniversalTime().Ticks; }
        catch(Win32Exception) { return 0; }
        catch(InvalidOperationException) { return 0; }
    }

    internal static Identity? Observe(nint h,uint pid,uint thread,long started)
    {
        if(thread==0 || pid==0 || Native.GetWindowThreadProcessId(h,out uint currentPid)!=thread || currentPid!=pid)return null;
        long marker=started>0?Native.GetProp(h,Native.Marker).ToInt64():0;
        return new(h,pid,thread,started,marker);
    }

    public static Identity? TryGet(nint h,bool mark=false)
    {
        try
        {
            uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
            if(thread==0 || pid==0)return null;
            using var proc=Process.GetProcessById((int)pid);
            var observed=Observe(h,pid,thread,StartTime(proc));
            return mark && observed is not null?Bind(observed):observed;
        }
        catch(ArgumentException) { return null; }
        catch(InvalidOperationException) { return null; }
        catch(Win32Exception) { return null; }
    }

    public static Identity? Bind(Identity expected)
    {
        lock(identityGate)
        {
            var current=TryGet(expected.Handle);
            if(current is null || expected.Started<=0 || !current.SameWindow(expected) ||
                (expected.Marker!=0 && current.Marker!=expected.Marker))return null;
            if(current.Marker!=0)return current;
            long candidate=BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8)) & long.MaxValue;
            if(candidate==0)candidate=1;
            if(!Native.SetProp(expected.Handle,Native.Marker,new nint(candidate)))return null;
            var marked=TryGet(expected.Handle);
            return marked is not null && marked.SameWindow(expected) && marked.Marker==candidate?marked:null;
        }
    }

    public static bool MatchesHandle(Identity key) => Native.IsWindow(key.Handle) &&
        Native.GetWindowThreadProcessId(key.Handle,out uint pid)==key.Thread && pid==key.Pid &&
        (key.Marker==0 || Native.GetProp(key.Handle,Native.Marker).ToInt64()==key.Marker);

    public static bool IsAlive(Identity key)
    {
        if(!MatchesHandle(key))return false;
        var current=TryGet(key.Handle);
        return current is not null && current.SameWindow(key) && (key.Marker==0 || current.Marker==key.Marker);
    }
}
