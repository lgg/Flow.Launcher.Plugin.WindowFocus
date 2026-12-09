using Flow.Launcher.Plugin;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;
using Microsoft.Win32;

namespace WindowFocus;

public sealed class Main : IPlugin, IContextMenu, ISettingProvider, IDisposable
{
    private const string Icon="Images/icon.png";
    private readonly DesktopService desktops=new();
    private readonly Profiles profiles=new();
    private readonly object gate=new();
    private WindowRegistry registry=null!;
    private WindowActions actions=null!;
    private PluginInitContext context=null!;
    private Dispatcher dispatcher=null!;
    private RecentWindows recent=null!;
    private IReadOnlyList<OpenWindow> snapshot=Array.Empty<OpenWindow>();
    private IReadOnlyList<DesktopInfo> desktopList=Array.Empty<DesktopInfo>();
    private long scannedAt=-1000;
    private long generation;
    private long scannedGeneration=-1;
    private volatile bool disposed;
    private string lastQuery = "wf";

    public void Init(PluginInitContext ctx)
    {
        context=ctx;
        dispatcher=Application.Current.Dispatcher;
        registry=new WindowRegistry(desktops);
        actions=new WindowActions(desktops);
        recent=dispatcher.Invoke(()=>new RecentWindows(Invalidate));
        if(profiles.LoadError is not null)
            context.API.ShowMsg("Window Focus","Settings could not be loaded. The original file will be backed up before saving.");
    }

    private (IReadOnlyList<OpenWindow> Windows,IReadOnlyList<DesktopInfo> Desktops) Snapshot(bool force=false)
    {
        lock(gate)
        {
            long targetGeneration=Volatile.Read(ref generation);
            if(force || targetGeneration!=scannedGeneration || Environment.TickCount64-scannedAt>=300)
            {
                long scanStart=Environment.TickCount64;
                snapshot=registry.Scan();
                desktopList=desktops.List();
                scannedAt=scanStart;
                scannedGeneration=targetGeneration;
            }
            return (snapshot,desktopList);
        }
    }

    private void Invalidate()
    {
        Interlocked.Increment(ref generation);
    }

    private bool Perform(Action action,bool hide=true)
    {
        try
        {
            dispatcher.Invoke(action);
            Invalidate();
            return hide;
        }
        catch(Exception ex)
        {
            Invalidate();
            context.API.LogException(nameof(Main),"Window operation failed",ex);
            context.API.ShowMsg("Window Focus",ex.Message);
            return false;
        }
    }
    private Result Command(string title,string subtitle,Action action,bool hide=true,int score=1000)
        =>new(){Title=title,SubTitle=subtitle,IcoPath=Icon,Score=score,Action=_=>Perform(action,hide)};

    public List<Result> Query(Query query)
    {
        if(disposed) return new();
        Volatile.Write(ref lastQuery, query.TrimmedQuery);
        try
        {
            var (windows,ds)=Snapshot();
            string q=query.Search.Trim();
            if(q.Equals("recover all",StringComparison.OrdinalIgnoreCase))
                return new(){Command("Recover lost windows","Center only windows outside all connected displays",RecoverAll)};
            if(q.Equals("last",StringComparison.OrdinalIgnoreCase))
            {
                var previous=recent.Previous(windows);
                return previous is null?new(){Information("No previous window","Activate at least two application windows first")}:
                    new(){WindowResult(previous,ds,1000)};
            }
            if(q.Equals("diagnostics",StringComparison.OrdinalIgnoreCase))
                return new(){Command("Window Focus diagnostics","Display monitors, desktop support and window counts",Diagnostics,false)};
            if(q.StartsWith("new ",StringComparison.OrdinalIgnoreCase) || q.Equals("new",StringComparison.OrdinalIgnoreCase))
            {
                string app=q.Length>3?q[4..].Trim():"";
                var candidates=windows.Where(WindowActions.CanLaunch).Where(w=>w.App.Contains(app,StringComparison.OrdinalIgnoreCase)||profiles.Get(w.Key).Alias.Contains(app,StringComparison.OrdinalIgnoreCase))
                    .GroupBy(w=>w.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
                var launches=candidates.Select(w=>Command($"New {w.App} window",w.Path??w.App,()=>actions.NewWindow(w))).ToList();
                foreach(string name in WindowActions.SupportedApps.Where(a=>a.Contains(app,StringComparison.OrdinalIgnoreCase) && !candidates.Any(w=>w.App.Equals(a,StringComparison.OrdinalIgnoreCase))))
                {
                    if(WindowActions.InstalledPath(name) is { } path)
                        launches.Add(Command($"New {name} window",path,()=>WindowActions.Launch(name,path)));
                }
                return launches.Count==0?new(){Information("No supported application","Try chrome, msedge, firefox, explorer, brave, vivaldi, notepad or code")}:launches;
            }
            var list=new List<Result>();
            bool includeLost=Search.HasLostFilter(q);
            foreach(var w in windows)
            {
                if(profiles.CurrentOnly && w.CurrentDesktop==false && !includeLost) continue;
                var profile=profiles.Get(w.Key);
                var d=ds.FirstOrDefault(x=>x.Id==w.DesktopId);
                var item=new SearchItem(profile.Alias,w.Title,w.App,profile.Group,profiles.MonitorName(w.Monitor),d?.Name??"",
                    w.Monitor?.Number??0,d?.Number??0,profile.Alias.Length>0,profile.Favorite,w.Lost,w.Minimized,w.CurrentDesktop==true,recent.IsRecent(w.Key));
                int? score=Search.Score(item,q,profiles.PreferNamed);
                if(score.HasValue) list.Add(WindowResult(w,ds,score.Value));
            }
            foreach(var duplicate in list.GroupBy(r=>(r.Title,r.SubTitle)).Where(g=>g.Count()>1))
                foreach(var result in duplicate)
                    if(result.ContextData is OpenWindow window) result.SubTitle+=$" · HWND {window.Key.Handle.ToInt64():X}";
            return list.OrderByDescending(r=>r.Score).ThenBy(r=>r.Title,StringComparer.CurrentCultureIgnoreCase).ThenBy(r=>r.RecordKey,StringComparer.Ordinal).ToList();
        }
        catch(Exception ex)
        {
            context.API.LogException(nameof(Main),"Window search failed",ex);
            return new(){Information("Window search unavailable",ex.Message)};
        }
    }
    private static Result Information(string title,string subtitle)=>new(){Title=title,SubTitle=subtitle,IcoPath=Icon,Score=1000,Action=_=>false};

    private Result WindowResult(OpenWindow w,IReadOnlyList<DesktopInfo> ds,int score)
    {
        var p=profiles.Get(w.Key);
        var d=ds.FirstOrDefault(x=>x.Id==w.DesktopId);
        string location=d is null?(w.CurrentDesktop==true?"Current desktop":"Desktop ?"):$"D{d.Number} · {d.Name}";
        string status=string.Join(" · ",new[]{w.Key.Marker==0?"Restricted":null,w.Lost?"Off-screen":null,w.Minimized?"Minimized":null,w.Maximized?"Maximized":null,p.Favorite?"Favorite":null,p.Group.Length>0?p.Group:null}.OfType<string>());
        string subtitle=string.Join(" · ",new[]{p.Alias.Length>0?w.Title:null,w.App,profiles.MonitorName(w.Monitor),location,status.Length>0?status:null}.OfType<string>());
        return new(){Title=p.Alias.Length>0?p.Alias:w.Title,SubTitle=subtitle,IcoPath=w.Path is not null && File.Exists(w.Path)?w.Path:Icon,
            Score=score,RecordKey=w.Key.RecordKey,TitleToolTip=w.Title,SubTitleToolTip=subtitle,ContextData=w,Action=_=>Perform(()=>actions.Focus(w))};
    }

    public List<Result> LoadContextMenus(Result selectedResult)
    {
        if(selectedResult.ContextData is not OpenWindow w) return new();
        if(!WindowIdentity.IsAlive(w.Key)) return new(){Information("Window no longer available","Refresh the search and select a live window.")};
        if(w.Key.Marker==0) return new(){Information("Window cannot be safely identified","Elevated or protected application; matching by title is not safe.")};
        var p=profiles.Get(w.Key);
        var list=new List<Result>
        {
            Command("Focus window","Switch to its desktop without rearranging windows",()=>actions.Focus(w)),
            Command(p.Alias.Length>0?"Rename window":"Name window","Private alias, independent of the application's title",()=>EditProfile(w),false),
            Command(p.Favorite?"Remove from favorites":"Add to favorites","Prioritize this window in search",()=>{profiles.Set(w.Key,profiles.Get(w.Key) with{Favorite=!profiles.Get(w.Key).Favorite});RefreshResults();},false),
            Command("Recover to cursor monitor","Restore and center within the visible work area",()=>actions.Recover(w,WindowRegistry.CurrentMonitor())),
            Command("Center on its monitor","Keep its desktop and center within the work area",()=>actions.Recover(w,w.Monitor??WindowRegistry.CurrentMonitor())),
            Command("Bring here","Move to the current desktop and cursor monitor, then focus",()=>actions.Bring(w,WindowRegistry.CurrentMonitor())),
            Command("Preview window","Display a live DWM thumbnail when available",()=>{WindowActions.Check(w);PreviewWindow.ShowPreview(w);},false),
            Command("Restore","Return to normal or previous maximized state",()=>actions.Show(w,9)),
            Command("Minimize","Minimize this window",()=>actions.Show(w,6)),
            Command("Maximize","Maximize this window",()=>actions.Show(w,3)),
            Command(w.Topmost?"Disable always on top":"Always on top","Toggle topmost state",()=>actions.Topmost(w)),
            Command("Copy original title","Copy the current application title",()=>Clipboard.SetText(Native.Title(WindowActions.Check(w))),false)
        };
        if(p.Alias.Length>0)list.Insert(2,Command("Reset name","Remove the alias without modifying the window",()=>{profiles.Set(w.Key,profiles.Get(w.Key) with{Alias=""});RefreshResults();},false));
        if(WindowActions.CanLaunch(w))list.Add(Command("New application window","Launch a new window for this application",()=>actions.NewWindow(w)));
        foreach(var monitor in WindowRegistry.Monitors())
        {
            var target=monitor;
            list.Add(Command($"Move to {profiles.MonitorName(target)}","Preserve relative placement where possible",()=>actions.Position(w,target,false)));
        }
        foreach(var desktop in desktops.List().Where(d=>d.Id!=w.DesktopId))
        {
            var target=desktop;
            list.Add(Command($"Move to D{target.Number} · {target.Name}","Move without switching your active desktop",()=>actions.MoveDesktop(w,target.Id)));
        }
        list.Add(Command("Close window","Ask the application to close normally",()=>{
            if(MessageBox.Show($"Close {Native.Title(WindowActions.Check(w))}?","Window Focus",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                actions.Close(w);
        },false));
        return list;
    }

    private void RefreshResults()
    {
        Invalidate();
        if(!disposed)context.API.ChangeQuery(Volatile.Read(ref lastQuery),true);
    }

    private void EditProfile(OpenWindow w)
    {
        WindowActions.Check(w);
        var p=profiles.Get(w.Key);
        if(Editor.Edit("Name this window",w.Title,new[]{("Window name",p.Alias),("Group (optional)",p.Group)}) is { } values)
            {profiles.Set(w.Key,p with{Alias=values[0].Trim(),Group=values[1].Trim()});RefreshResults();}
    }
    private void RecoverAll()
    {
        var windows=Snapshot(true).Windows.Where(w=>w.Lost && !w.Minimized && w.CurrentDesktop==true && w.Key.Marker!=0).ToList();
        var monitor=WindowRegistry.CurrentMonitor();
        if(windows.Count==0){context.API.ShowMsg("Window Focus","No lost visible windows on the current desktop.");return;}
        if(MessageBox.Show($"Recover {windows.Count} lost window(s) to {profiles.MonitorName(monitor)}?","Window Focus",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var approved=windows.Select(w=>w.Key).ToHashSet();
        windows=Snapshot(true).Windows.Where(w=>approved.Contains(w.Key) && w.Lost && !w.Minimized && w.CurrentDesktop==true).ToList();
        int success=0;
        var errors=new List<string>();
        foreach(var w in windows)
        {
            try { if(actions.RecoverIfLost(w,monitor)) success++; }
            catch(Exception ex){errors.Add(w.Title+": "+ex.Message);}
        }
        context.API.ShowMsg("Window Focus",$"Recovered {success} of {approved.Count} originally selected windows.");
        if(errors.Count>0) MessageBox.Show(string.Join("\n",errors),"Windows not recovered",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    private void Diagnostics()
    {
        var (windows,ds)=Snapshot(true);
        var monitors=WindowRegistry.Monitors();
        string text=$"Windows: {windows.Count}\nNamed: {windows.Count(w=>profiles.Get(w.Key).Alias.Length>0)}\nLost: {windows.Count(w=>w.Lost)}\nVirtual desktops: {(ds.Count==0?"not reported":ds.Count.ToString())}\n\n"+
            string.Join("\n",monitors.Select(m=>$"{profiles.MonitorName(m)}: {m.Bounds.Width}×{m.Bounds.Height} at {m.Bounds.Left},{m.Bounds.Top}"));
        MessageBox.Show(text,"Window Focus diagnostics",MessageBoxButton.OK,MessageBoxImage.Information);
    }

    public Control CreateSettingPanel()
    {
        var panel=new StackPanel{Margin=new Thickness(16)};
        panel.Children.Add(new TextBlock{Text="Window Focus",FontSize=22,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="Name windows privately and navigate your workspace without changing application titles.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,16)});
        var named=new CheckBox{Content="Prioritize named windows",IsChecked=profiles.PreferNamed,Margin=new Thickness(0,4,0,4)};
        var current=new CheckBox{Content="Search current desktop only",IsChecked=profiles.CurrentOnly,Margin=new Thickness(0,4,0,4)};
        void SaveOptions()
        {
            Perform(()=>profiles.Options(named.IsChecked==true,current.IsChecked==true),false);
            named.IsChecked=profiles.PreferNamed;
            current.IsChecked=profiles.CurrentOnly;
        }
        named.Click+=(_,_)=>SaveOptions();current.Click+=(_,_)=>SaveOptions();
        panel.Children.Add(named);panel.Children.Add(current);
        panel.Children.Add(new TextBlock{Text="Monitor names",FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,20,0,8)});
        foreach(var m in WindowRegistry.Monitors())
        {
            var b=new Button{Content=profiles.MonitorName(m),HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,2,0,2)};
            b.Click+=(_,_)=>Perform(()=>{
                if(Editor.Edit("Monitor name",m.Device,new[]{("Name (empty to reset)",profiles.MonitorName(m).Contains(" · ")?profiles.MonitorName(m).Split(" · ",2)[1]:"")}) is {} v)
                {profiles.RenameMonitor(m,v[0]);b.Content=profiles.MonitorName(m);}
            },false);
            panel.Children.Add(b);
        }
        void Add(string title,Action click)
        {
            var b=new Button{Content=title,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Left};
            b.Click+=(_,_)=>Perform(click,false);panel.Children.Add(b);
        }
        Add("Export portable settings",()=>{var d=new SaveFileDialog{Filter="JSON settings (*.json)|*.json",FileName="window-focus-settings.json"};if(d.ShowDialog()==true)profiles.Export(d.FileName);});
        Add("Import portable settings",()=>{var d=new OpenFileDialog{Filter="JSON settings (*.json)|*.json"};if(d.ShowDialog()==true){profiles.Import(d.FileName);named.IsChecked=profiles.PreferNamed;current.IsChecked=profiles.CurrentOnly;}});
        Add("Diagnostics",Diagnostics);
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(dispatcher is not null && !dispatcher.HasShutdownStarted)dispatcher.Invoke(()=>recent?.Dispose());
    }
}
