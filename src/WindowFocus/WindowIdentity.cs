using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace WindowFocus;

internal static class WindowIdentity
{
    private static readonly object identityGate = new();
    private static Identity Key(nint h,bool mark)
    {
        uint thread=Native.GetWindowThreadProcessId(h,out uint pid);
        if(thread==0 || pid==0) throw new InvalidOperationException("The window has closed.");
        using var proc=Process.GetProcessById((int)pid);
        long started;
        try { started=proc.StartTime.ToUniversalTime().Ticks; }
        catch(Win32Exception) { started=0; }
        lock(identityGate)
        {
            long token=Native.GetProp(h,Native.Marker).ToInt64();
            if(token==0 && mark && started!=0 && Native.GetWindowThreadProcessId(h,out uint verifiedPid)==thread && verifiedPid==pid)
            {
                long candidate=BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8)) & long.MaxValue;
                if(candidate==0) candidate=1;
                if(Native.SetProp(h,Native.Marker,new nint(candidate))) token=Native.GetProp(h,Native.Marker).ToInt64();
            }
            if(Native.GetWindowThreadProcessId(h,out uint currentPid)!=thread || currentPid!=pid)
                throw new InvalidOperationException("The window changed during identification.");
            return new(h,pid,thread,started,started==0?0:token);
        }
    }
    public static Identity? TryGet(nint h)
    {
        try { return Key(h,true); }
        catch(ArgumentException) { return null; }
        catch(InvalidOperationException) { return null; }
        catch(Win32Exception) { return null; }
    }
    public static bool MatchesHandle(Identity key) => Native.IsWindow(key.Handle) && Native.GetWindowThreadProcessId(key.Handle,out uint pid)==key.Thread && pid==key.Pid && Native.GetProp(key.Handle,Native.Marker).ToInt64()==key.Marker;
    public static bool IsAlive(Identity key)
    {
        if(!MatchesHandle(key)) return false;
        try { return Key(key.Handle,false)==key; }
        catch(ArgumentException) { return false; }
        catch(InvalidOperationException) { return false; }
        catch(Win32Exception) { return false; }
    }
}
