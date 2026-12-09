namespace WindowFocus;

internal sealed record Monitor(nint Handle,string Device,int Number,Area Bounds,Area Work,bool Primary,string? StableId=null)
{
    private static readonly string Session=Guid.NewGuid().ToString("N");
    public string LayoutId=>StableId??FormattableString.Invariant($"session:{Session}:{Device}:{Handle.ToInt64():X}:{Bounds.Left}:{Bounds.Top}:{Bounds.Right}:{Bounds.Bottom}");
}
