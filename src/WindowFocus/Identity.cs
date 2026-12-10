using System.Globalization;

namespace WindowFocus;

internal sealed record Identity(nint Handle, uint Pid, uint Thread, long Started, long Marker)
{
    public bool SameWindow(Identity other) => Handle==other.Handle && Pid==other.Pid && Thread==other.Thread && Started==other.Started;
    public Identity Observation => this with { Marker=0 };
    public string RecordKey => FormattableString.Invariant($"{Handle.ToInt64():X}:{Pid}:{Thread}:{Started}:{Marker:X}");

    public static bool TryParse(string value,out Identity? identity)=>TryParseCore(value,false,out identity);
    public static bool TryParseObservation(string value,out Identity? identity)=>TryParseCore(value,true,out identity);
    private static bool TryParseCore(string value,bool observation,out Identity? identity)
    {
        identity = null;
        if(string.IsNullOrEmpty(value)||value.Length>128)return false;
        var fields = value.Split(':');
        if (fields.Length != 5 ||
            !long.TryParse(fields[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long handle) ||
            !uint.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint pid) ||
            !uint.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out uint thread) ||
            !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out long started) ||
            !long.TryParse(fields[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long marker) ||
            handle == 0 || pid == 0 || thread == 0 || started <= 0 || marker < 0 || (!observation&&marker==0))
            return false;
        identity = new Identity(new nint(handle), pid, thread, started, marker);
        return true;
    }
}
