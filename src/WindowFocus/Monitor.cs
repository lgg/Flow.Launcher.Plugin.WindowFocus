namespace WindowFocus;

internal sealed record Monitor(nint Handle, string Device, int Number, Area Bounds, Area Work, bool Primary,string? StableId=null);
