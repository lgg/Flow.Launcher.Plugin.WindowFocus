using System.IO;

namespace WindowFocus;

internal enum OutsidePolicy { Keep, Minimize, Relocate }
internal enum MissingMonitorPolicy { Skip, Primary }
internal enum LatePolicy { Manual, Automatic, Confirm }
internal enum LayoutMode { Grid, Freeform }
internal enum IgnoreKind { LiveWindow, Application, Class, TitlePattern }

internal sealed record DurableProfile(Guid Id, Profile Details, string? Binding, string? Application=null, string? WindowClass=null);
internal sealed record DisplayReference(string Id,string Name,Area Bounds,Area Work,bool Primary,bool Stable=true);
internal sealed record IgnoreRule(Guid Id,IgnoreKind Kind,string Pattern,bool Enabled=true);
internal sealed record NormalRect(double X,double Y,double Width,double Height)
{
    public bool Valid => double.IsFinite(X)&&double.IsFinite(Y)&&double.IsFinite(Width)&&double.IsFinite(Height)
        && X>=0 && X<1 && Y>=0 && Y<1 && Width>0 && Height>0 && X+Width>X && Y+Height>Y && X+Width<=1.000000001 && Y+Height<=1.000000001;
    public Area ToPixels(Area work,int gap=0)
    {
        if(!Valid || !work.Valid || gap<0 || gap>200)throw new InvalidDataException("Invalid placement geometry.");
        int left=work.Left+(int)Math.Round(X*work.Width,MidpointRounding.AwayFromZero);
        int right=work.Left+(int)Math.Round(Math.Min(1,X+Width)*work.Width,MidpointRounding.AwayFromZero);
        int top=work.Top+(int)Math.Round(Y*work.Height,MidpointRounding.AwayFromZero);
        int bottom=work.Top+(int)Math.Round(Math.Min(1,Y+Height)*work.Height,MidpointRounding.AwayFromZero);
        var area=new Area(left+gap/2,top+gap/2,right-(gap-gap/2),bottom-(gap-gap/2));
        if(!area.Valid)throw new InvalidDataException("The zone is too small for the selected gap.");
        return area;
    }
    public static NormalRect Capture(Area actual,Area work)
    {
        var clipped=actual.Intersect(work);
        if(!work.Valid||!clipped.Valid)throw new InvalidDataException("Window does not intersect the monitor work area.");
        return new((clipped.Left-work.Left)/(double)work.Width,(clipped.Top-work.Top)/(double)work.Height,
            clipped.Width/(double)work.Width,clipped.Height/(double)work.Height);
    }
}
internal sealed record Zone(Guid Id,NormalRect Rect,List<Guid> Stack,Guid? Active=null);
internal sealed record MonitorLayout(string MonitorId,LayoutMode Mode,int Rows,int Columns,List<Zone> Zones,
    List<double>? RowWeights=null,List<double>? ColumnWeights=null,bool Snap=false);
internal sealed record WorkspacePreset(Guid Id,string Name,long Revision,List<MonitorLayout> Layouts,
    OutsidePolicy Outside=OutsidePolicy.Keep,string? OutsideMonitor=null,MissingMonitorPolicy Missing=MissingMonitorPolicy.Skip,
    LatePolicy Late=LatePolicy.Manual,int Gap=0,bool Undo=true,Guid? Focus=null);
internal sealed record WorkspaceDraft(WorkspacePreset Preset,long BaseRevision);
internal sealed record PlacementSnapshot(string Binding,string MonitorId,Area Bounds,bool Minimized,bool Maximized,int ZOrder,bool Topmost=false,string? PreviousBinding=null,Area OriginalWork=default);
internal sealed record WorkspaceUndo(DateTimeOffset Created,List<PlacementSnapshot> Windows);
internal sealed class WorkspaceState
{
    public WorkspaceState() { }
    public int Schema {get;set;}=1;
    public List<DurableProfile> Profiles {get;set;}=new();
    public List<DisplayReference> Displays {get;set;}=new();
    public List<IgnoreRule> IgnoreRules {get;set;}=new();
    public List<WorkspacePreset> Presets {get;set;}=new();
    public WorkspaceDraft? Draft {get;set;}
    public Guid? ActivePreset {get;set;}
    public long? ActiveRevision {get;set;}
    public Guid ActiveSession {get;set;}=Guid.NewGuid();
    public bool Partial {get;set;}
    public bool LatePaused {get;set;}
    public WorkspaceUndo? Undo {get;set;}
    public List<string> LateHandled {get;set;}=new();
    public Dictionary<Guid,Guid> SessionStacks {get;set;}=new();
    public List<string> Acknowledged {get;set;}=new();

    public void RememberDisplays(IReadOnlyList<DisplayReference> displays,bool keepUnreferenced=true)
    {
        var referenced=Presets.SelectMany(p=>p.Layouts.Select(m=>m.MonitorId).Append(p.OutsideMonitor))
            .Concat(Draft is { } draft?draft.Preset.Layouts.Select(m=>m.MonitorId).Append(draft.Preset.OutsideMonitor):Array.Empty<string?>())
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        var incoming=displays.Select(d=>d.Id).ToHashSet(StringComparer.Ordinal);
        Displays.RemoveAll(d=>incoming.Contains(d.Id)||!referenced.Contains(d.Id));
        Displays.AddRange(displays.Where(d=>keepUnreferenced||referenced.Contains(d.Id)));
    }

    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition,string message)
    {
        if(!condition)throw new InvalidDataException(message);
    }
    private static bool ValidArea(Area a)=>((long)a.Right-a.Left) is >0 and <=100000 && ((long)a.Bottom-a.Top) is >0 and <=100000 && Math.Abs((long)a.Left)<=1000000&&Math.Abs((long)a.Top)<=1000000;
    private static bool ValidId(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=1024;
    private static bool Unique<T>(IEnumerable<T> values)=>values.Distinct().Count()==values.Count();
    public void Validate()
    {
        Require(Schema==1,"Unsupported workspace schema.");
        Require(Profiles is not null && Displays is not null && IgnoreRules is not null && Presets is not null && Acknowledged is not null && LateHandled is not null && SessionStacks is not null,"Missing workspace collections.");
        Require(Profiles.Count<=10000 && Displays.Count<=65536 && IgnoreRules.Count<=1024 && Presets.Count<=512 && Acknowledged.Count<=20000 && LateHandled.Count<=10000 && SessionStacks.Count<=10000,"Workspace exceeds storage limits.");
        Require(Profiles.All(p=>p is not null && p.Id!=Guid.Empty && p.Details is not null && p.Details.Alias is not null && p.Details.Group is not null && p.Details.Alias.Length<=2048 && p.Details.Group.Length<=2048 && (p.Binding is null||Identity.TryParse(p.Binding,out _)) && (p.Application?.Length??0)<=2048 && (p.WindowClass?.Length??0)<=512),"Invalid window profile.");
        Require(Unique(Profiles.Select(p=>p.Id)) && Unique(Profiles.Where(p=>p.Binding is not null).Select(p=>p.Binding)),"Duplicate profile or binding.");
        Require(Displays.All(d=>d is not null && ValidId(d.Id)&&d.Name is not null&&d.Name.Length<=1024&&ValidArea(d.Bounds)&&ValidArea(d.Work)&&d.Work.Intersect(d.Bounds)==d.Work)&&Unique(Displays.Select(d=>d.Id)),"Invalid display references.");
        Require(IgnoreRules.All(r=>r is not null&&r.Id!=Guid.Empty&&Enum.IsDefined(r.Kind)&&ValidId(r.Pattern)&&(r.Kind!=IgnoreKind.LiveWindow||Identity.TryParse(r.Pattern,out _)))&&Unique(IgnoreRules.Select(r=>r.Id)),"Invalid ignore rules.");
        Require(Acknowledged.All(a=>Identity.TryParseObservation(a,out _))&&Unique(Acknowledged),"Invalid Inbox acknowledgements.");
        Require(LateHandled.All(a=>Identity.TryParse(a,out _))&&Unique(LateHandled),"Invalid late-window state.");
        var ids=Profiles.Select(p=>p.Id).ToHashSet();
        Require(Presets.All(p=>p is not null)&&Unique(Presets.Select(p=>p.Id)),"Duplicate preset IDs.");
        foreach(var preset in Presets)ValidatePreset(preset,ids);
        if(Draft is not null)
        {
            Require(Draft.Preset is not null&&Draft.BaseRevision>=0,"Invalid draft.");
            ValidatePreset(Draft.Preset,ids);
        }
        Require(ActiveSession!=Guid.Empty&&(ActivePreset is null?ActiveRevision is null:Presets.Any(p=>p.Id==ActivePreset)&&ActiveRevision is >=0),"Invalid active preset.");
        Require(SessionStacks.All(pair=>pair.Key!=Guid.Empty&&ids.Contains(pair.Value)),"Invalid stack session.");
        if(Undo is not null)Require(Undo.Windows is not null&&Undo.Windows.Count<=10000&&Undo.Windows.All(w=>w is not null&&Identity.TryParse(w.Binding,out _)&&(w.PreviousBinding is null||Identity.TryParse(w.PreviousBinding,out _))&&ValidId(w.MonitorId)&&ValidArea(w.Bounds)&&!(w.Minimized&&w.Maximized))&&Unique(Undo.Windows.Select(w=>w.Binding)),"Invalid undo snapshot.");
    }
    public static void ValidatePreset(WorkspacePreset preset,IReadOnlySet<Guid> profiles)
    {
        Require(preset.Id!=Guid.Empty && !string.IsNullOrWhiteSpace(preset.Name)&&preset.Name.Length<=120&&preset.Revision>=0&&preset.Layouts is not null&&preset.Layouts.Count<=128,"Invalid preset.");
        Require(Enum.IsDefined(preset.Outside)&&Enum.IsDefined(preset.Missing)&&Enum.IsDefined(preset.Late)&&preset.Gap is >=0 and <=200,"Invalid preset options.");
        Require(preset.Outside!=OutsidePolicy.Relocate||ValidId(preset.OutsideMonitor),"Select an outside-window destination.");
        Require(preset.Layouts.All(m=>m is not null&&ValidId(m.MonitorId))&&Unique(preset.Layouts.Select(m=>m.MonitorId)),"Duplicate or invalid monitor layout.");
        var assigned=new HashSet<Guid>();
        var zones=new HashSet<Guid>();
        foreach(var monitor in preset.Layouts)
        {
            Require(Enum.IsDefined(monitor.Mode)&&monitor.Rows is >=1 and <=5&&monitor.Columns is >=1 and <=5&&monitor.Zones is not null&&monitor.Zones.Count<=512,"Invalid monitor geometry.");
            WorkspaceGeometry.ValidateWeights(monitor.Rows,monitor.RowWeights);
            WorkspaceGeometry.ValidateWeights(monitor.Columns,monitor.ColumnWeights);
            foreach(var zone in monitor.Zones)
            {
                Require(zone is not null&&zone.Id!=Guid.Empty&&zones.Add(zone.Id)&&zone.Rect is not null&&zone.Rect.Valid&&zone.Stack is not null&&zone.Stack.Count<=10000,"Invalid zone.");
                Require(zone.Stack.All(id=>profiles.Contains(id)&&assigned.Add(id)),"Unknown or repeated profile assignment.");
                Require(zone.Stack.Count==0?zone.Active is null:zone.Active.HasValue&&zone.Stack.Contains(zone.Active.Value),"Invalid active stack member.");
            }
            if(monitor.Mode==LayoutMode.Grid)
                for(int i=0;i<monitor.Zones.Count;i++)
                    for(int j=i+1;j<monitor.Zones.Count;j++)
                        Require(!WorkspaceGeometry.Overlaps(monitor.Zones[i].Rect,monitor.Zones[j].Rect),"Grid zones overlap.");
        }
        Require(preset.Focus is null||assigned.Contains(preset.Focus.Value),"Focus target is not assigned.");
    }
}
internal static class WorkspaceGeometry
{
    public static bool Overlaps(NormalRect a,NormalRect b)=>Math.Min(a.X+a.Width,b.X+b.Width)-Math.Max(a.X,b.X)>1e-9 &&
        Math.Min(a.Y+a.Height,b.Y+b.Height)-Math.Max(a.Y,b.Y)>1e-9;
    public static void ValidateWeights(int count,IReadOnlyList<double>? weights)=>_ = Edges(count,weights);
    private static double[] Edges(int count,IReadOnlyList<double>? weights)
    {
        if(count<1||count>5||weights is not null&&(weights.Count!=count||weights.Any(w=>!double.IsFinite(w)||w<=0)||!double.IsFinite(weights.Sum())))
            throw new InvalidDataException("Invalid grid proportions.");
        var result=new double[count+1];
        double sum=weights?.Sum()??count;
        for(int i=0;i<count;i++)result[i+1]=result[i]+(weights?[i]??1)/sum;
        result[count]=1;
        for(int i=1;i<=count;i++)if(result[i]<=result[i-1])throw new InvalidDataException("Grid proportions produce an empty cell.");
        return result;
    }
    public static NormalRect Snap(NormalRect rect,MonitorLayout layout)
    {
        if(!rect.Valid)throw new InvalidDataException("Invalid zone geometry.");
        var xs=Edges(layout.Columns,layout.ColumnWeights);
        var ys=Edges(layout.Rows,layout.RowWeights);
        static double Nearest(double value,double[] edges)=>edges.MinBy(edge=>Math.Abs(edge-value));
        double x=Nearest(rect.X,xs),y=Nearest(rect.Y,ys);
        double right=Nearest(rect.X+rect.Width,xs),bottom=Nearest(rect.Y+rect.Height,ys);
        return right<=x||bottom<=y?rect:new(x,y,right-x,bottom-y);
    }
    public static List<Zone> Grid(int rows,int columns,IReadOnlyList<double>? rowWeights=null,IReadOnlyList<double>? columnWeights=null)
    {
        var ys=Edges(rows,rowWeights);var xs=Edges(columns,columnWeights);
        var zones=new List<Zone>();
        for(int y=0;y<rows;y++)for(int x=0;x<columns;x++)
            zones.Add(new(Guid.NewGuid(),new(xs[x],ys[y],xs[x+1]-xs[x],ys[y+1]-ys[y]),new()));
        return zones;
    }
    public static Zone Merge(IReadOnlyList<Zone> zones)
    {
        if(zones.Count<2||zones.Any(z=>!z.Rect.Valid))throw new InvalidDataException("Select contiguous zones.");
        double x=zones.Min(z=>z.Rect.X),y=zones.Min(z=>z.Rect.Y);
        double width=zones.Max(z=>z.Rect.X+z.Rect.Width)-x,height=zones.Max(z=>z.Rect.Y+z.Rect.Height)-y;
        for(int i=0;i<zones.Count;i++)for(int j=i+1;j<zones.Count;j++)
            if(Overlaps(zones[i].Rect,zones[j].Rect))throw new InvalidDataException("Zones overlap.");
        if(Math.Abs(zones.Sum(z=>z.Rect.Width*z.Rect.Height)-width*height)>1e-9)throw new InvalidDataException("Zones must fill a rectangle.");
        var stack=zones.SelectMany(z=>z.Stack).ToList();
        return new(Guid.NewGuid(),new(x,y,width,height),stack,zones.Select(z=>z.Active).FirstOrDefault(a=>a.HasValue));
    }
    public static (Zone First,Zone Second) Split(Zone zone,bool vertical,double fraction=.5)
    {
        if(!zone.Rect.Valid||!double.IsFinite(fraction)||fraction<=0||fraction>=1)throw new InvalidDataException("Invalid split.");
        var r=zone.Rect;
        var a=vertical?r with{Width=r.Width*fraction}:r with{Height=r.Height*fraction};
        var b=vertical?new NormalRect(r.X+a.Width,r.Y,r.Width-a.Width,r.Height):new NormalRect(r.X,r.Y+a.Height,r.Width,r.Height-a.Height);
        if(!a.Valid||!b.Valid)throw new InvalidDataException("The split creates an empty zone.");
        return (zone with{Rect=a},new(Guid.NewGuid(),b,new()));
    }
    public static WorkspacePreset Swap(WorkspacePreset preset,Guid first,Guid second)
    {
        var zones=preset.Layouts.SelectMany(m=>m.Zones).ToArray();
        var a=zones.SingleOrDefault(z=>z.Stack.Contains(first));
        var b=zones.SingleOrDefault(z=>z.Stack.Contains(second));
        if(a is null||b is null||a.Id==b.Id||first==second)throw new InvalidDataException("Swap requires two profiles in different zones.");
        Guid Replace(Guid id)=>id==first?second:id==second?first:id;
        return preset with{Layouts=preset.Layouts.Select(m=>m with{Zones=m.Zones.Select(z=>z.Id==a.Id||z.Id==b.Id?
            z with{Stack=z.Stack.Select(Replace).ToList(),Active=z.Active is { } active?Replace(active):null}:z).ToList()}).ToList()};
    }
    public static WorkspacePreset Assign(WorkspacePreset preset,Guid profile,Guid? destination)
    {
        if(destination.HasValue&&!preset.Layouts.SelectMany(m=>m.Zones).Any(z=>z.Id==destination))
            throw new InvalidDataException("Destination zone is unavailable.");
        var layouts=preset.Layouts.Select(m=>m with{Zones=m.Zones.Select(z=>{
            var stack=z.Stack.Where(p=>p!=profile).ToList();
            if(z.Id==destination)stack.Add(profile);
            Guid? active=z.Id==destination?profile:z.Active==profile?(stack.Count==0?null:stack[^1]):z.Active;
            return z with{Stack=stack,Active=active};
        }).ToList()}).ToList();
        return preset with{Layouts=layouts,Focus=preset.Focus==profile&&!destination.HasValue?null:preset.Focus};
    }
}
