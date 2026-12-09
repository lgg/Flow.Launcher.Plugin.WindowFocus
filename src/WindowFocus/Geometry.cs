namespace WindowFocus;

internal readonly record struct Area(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool Valid => Width > 0 && Height > 0;
    public Area Intersect(Area b) => new(Math.Max(Left,b.Left), Math.Max(Top,b.Top), Math.Min(Right,b.Right), Math.Min(Bottom,b.Bottom));
}

internal static class Geometry
{
    public static bool IsLost(Area window, IEnumerable<Area> screens)
    {
        if (!window.Valid) return false;
        bool available=false;
        foreach(var screen in screens)
        {
            if(!screen.Valid)continue;
            available=true;
            var overlap=window.Intersect(screen);
            if(overlap.Width>=Math.Min(64,window.Width) && overlap.Height>=Math.Min(32,window.Height))return false;
        }
        return available;
    }

    public static Area Center(Area window, Area work)
    {
        if (!work.Valid) throw new ArgumentException("Invalid monitor work area.");
        int w = Math.Clamp(window.Width, 1, work.Width), h = Math.Clamp(window.Height, 1, work.Height);
        int x = work.Left + (work.Width - w) / 2, y = work.Top + (work.Height - h) / 2;
        return new(x,y,x+w,y+h);
    }

    public static bool PlacementMatches(Area actual,Area requested)
    {
        return actual.Valid && requested.Valid &&
            Math.Abs((long)actual.Left-requested.Left)<=8 && Math.Abs((long)actual.Top-requested.Top)<=8 &&
            Math.Abs((long)actual.Width-requested.Width)<=16 && Math.Abs((long)actual.Height-requested.Height)<=16;
    }

    public static bool IsCentered(Area window,Area work,int tolerance)
    {
        if(!window.Valid || !work.Valid)return false;
        var desired=Center(window,work);
        return Math.Abs(window.Left-desired.Left)<=tolerance && Math.Abs(window.Top-desired.Top)<=tolerance
            && window.Width<=work.Width+tolerance && window.Height<=work.Height+tolerance;
    }

    public static Area Transfer(Area window, Area from, Area to)
    {
        if (!from.Valid || !to.Valid) return Center(window,to);
        int w = Math.Clamp(window.Width,1,to.Width), h = Math.Clamp(window.Height,1,to.Height);
        double fx = (window.Left - from.Left) / (double)Math.Max(1,from.Width-window.Width);
        double fy = (window.Top - from.Top) / (double)Math.Max(1,from.Height-window.Height);
        int x = to.Left + (int)Math.Round(Math.Clamp(fx,0,1)*(to.Width-w));
        int y = to.Top + (int)Math.Round(Math.Clamp(fy,0,1)*(to.Height-h));
        return new(x,y,x+w,y+h);
    }
}
