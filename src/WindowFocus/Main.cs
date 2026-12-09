using Flow.Launcher.Plugin;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;
using Microsoft.Win32;

namespace WindowFocus;

public sealed class Main : IAsyncPlugin, IContextMenu, ISettingProvider, IDisposable
{
    private const string Icon="Images/icon.png";
    private readonly DesktopService desktops=new();
    private Profiles profiles=null!;
    private StaWorker worker=null!;
    private IReadOnlyList<Monitor> monitors=Array.Empty<Monitor>();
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

    public async Task InitAsync(PluginInitContext ctx)
    {
        context=ctx;
        dispatcher=Application.Current.Dispatcher;
        worker=new StaWorker();
        try
        {
            await worker.RunAsync(()=>{
                profiles=new Profiles();
                registry=new WindowRegistry(desktops);
                actions=new WindowActions(desktops);
                recent=new RecentWindows(Invalidate);
            }).ConfigureAwait(false);
            if(profiles.LoadError is not null)
                Notify("Settings could not be loaded. The original file will be backed up before saving.");
        }
        catch
        {
            worker.Stop(()=>recent?.Dispose());
            throw;
        }
    }

    private (IReadOnlyList<OpenWindow> Windows,IReadOnlyList<DesktopInfo> Desktops) Snapshot(bool force=false,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        long targetGeneration=Volatile.Read(ref generation);
        if(force || targetGeneration!=scannedGeneration || Environment.TickCount64-scannedAt>=300)
        {
            var displays=WindowRegistry.Monitors();
            var windows=registry.Scan(displays,token);
            var ds=desktops.List();
            token.ThrowIfCancellationRequested();
            snapshot=windows;
            Volatile.Write(ref desktopList,ds);
            Volatile.Write(ref monitors,displays);
            scannedAt=Environment.TickCount64;
            scannedGeneration=targetGeneration;
        }
        return (snapshot,desktopList);
    }

    private void Invalidate()
    {
        Interlocked.Increment(ref generation);
    }

    private T OnUi<T>(Func<T> action) => dispatcher.CheckAccess()?action():dispatcher.Invoke(action);
    private void OnUi(Action action)
    {
        if(dispatcher.CheckAccess())action();else dispatcher.Invoke(action);
    }
    private void PostUi(Action action)
    {
        if(disposed || dispatcher.HasShutdownStarted)return;
        _=dispatcher.InvokeAsync(()=>{
            if(disposed)return;
            try { action(); }
            catch(Exception ex) { context.API.LogException(nameof(Main),"UI notification failed",ex); }
        });
    }
    private void Notify(string message) => PostUi(()=>context.API.ShowMsg("Window Focus",message));

    private async ValueTask<bool> PerformAsync(Action action,bool hide=true)
    {
        if(disposed)return false;
        try
        {
            await worker.RunAsync(action).ConfigureAwait(false);
            Invalidate();
            return hide && !disposed;
        }
        catch(ObjectDisposedException) when(disposed) { return false; }
        catch(OperationCanceledException) when(disposed) { return false; }
        catch(Exception ex)
        {
            Invalidate();
            if(!disposed)
            {
                context.API.LogException(nameof(Main),"Window operation failed",ex);
                Notify(ex.Message);
            }
            return false;
        }
    }
    private Result Command(string title,string subtitle,Action action,bool hide=true,int score=1000)
        =>new(){Title=title,SubTitle=subtitle,IcoPath=Icon,Score=score,AsyncAction=_=>PerformAsync(action,hide)};

    public async Task<List<Result>> QueryAsync(Query query,CancellationToken token)
    {
        if(disposed)return new();
        token.ThrowIfCancellationRequested();
        Volatile.Write(ref lastQuery,query.TrimmedQuery);
        try { return await worker.RunAsync(()=>QueryCore(query,token),token).ConfigureAwait(false); }
        catch(ObjectDisposedException) when(disposed) { return new(); }
        catch(OperationCanceledException) when(disposed) { return new(); }
    }

    private List<Result> QueryCore(Query query,CancellationToken token)
    {
        try
        {
            var (windows,ds)=Snapshot(token:token);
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
                token.ThrowIfCancellationRequested();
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
        catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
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
            Score=score,RecordKey=w.Key.RecordKey,TitleToolTip=w.Title,SubTitleToolTip=subtitle,ContextData=w,AsyncAction=_=>PerformAsync(()=>actions.Focus(w))};
    }

    public List<Result> LoadContextMenus(Result selectedResult)
    {
        if(disposed || selectedResult.ContextData is not OpenWindow w) return new();
        if(!WindowIdentity.MatchesHandle(w.Key)) return new(){Information("Window no longer available","Refresh the search and select a live window.")};
        if(w.Key.Marker==0) return new(){Information("Window cannot be safely identified","Elevated or protected application; matching by title is not safe.")};
        var p=profiles.Get(w.Key);
        var list=new List<Result>
        {
            Command("Focus window","Switch to its desktop without rearranging windows",()=>actions.Focus(w)),
            Command(p.Alias.Length>0?"Rename window":"Name window","Private alias, independent of the application's title",()=>EditProfile(w),false),
            Command(p.Favorite?"Remove from favorites":"Add to favorites","Prioritize this window in search",()=>{profiles.Set(w.Key,profiles.Get(w.Key) with{Favorite=!profiles.Get(w.Key).Favorite});RefreshResults();},false),
            Command("Recover to cursor monitor","Restore and center within the visible work area",()=>actions.Recover(w,WindowRegistry.CurrentMonitor())),
            Command("Center on its monitor","Keep its desktop and center within the work area",()=>actions.CenterOnOwnMonitor(w)),
            Command("Bring here","Move to the current desktop and cursor monitor, then focus",()=>actions.Bring(w,WindowRegistry.CurrentMonitor())),
            Command("Preview window","Display a live DWM thumbnail when available",()=>{WindowActions.Check(w);OnUi(()=>PreviewWindow.ShowPreview(w));},false),
            Command("Restore","Return to normal or previous maximized state",()=>actions.Show(w,9)),
            Command("Minimize","Minimize this window",()=>actions.Show(w,6)),
            Command("Maximize","Maximize this window",()=>actions.Show(w,3)),
            Command(w.Topmost?"Disable always on top":"Always on top","Toggle topmost state",()=>actions.Topmost(w)),
            Command("Copy original title","Copy the current application title",()=>{var title=Native.Title(WindowActions.Check(w));OnUi(()=>Clipboard.SetText(title));},false)
        };
        if(p.Alias.Length>0)list.Insert(2,Command("Reset name","Remove the alias without modifying the window",()=>{profiles.Set(w.Key,profiles.Get(w.Key) with{Alias=""});RefreshResults();},false));
        if(WindowActions.IsLaunchSupported(w))list.Add(Command("New application window","Launch a new window for this application",()=>actions.NewWindow(w)));
        foreach(var monitor in Volatile.Read(ref monitors))
        {
            var target=monitor;
            list.Add(Command($"Move to {profiles.MonitorName(target)}","Preserve relative placement where possible",()=>actions.Position(w,target,false)));
        }
        foreach(var desktop in Volatile.Read(ref desktopList).Where(d=>d.Id!=w.DesktopId))
        {
            var target=desktop;
            list.Add(Command($"Move to D{target.Number} · {target.Name}","Move without switching your active desktop",()=>actions.MoveDesktop(w,target.Id)));
        }
        list.Add(Command("Close window","Ask the application to close normally",()=>{
            var title=Native.Title(WindowActions.Check(w));
            if(OnUi(()=>MessageBox.Show($"Close {title}?","Window Focus",MessageBoxButton.YesNo,MessageBoxImage.Question))==MessageBoxResult.Yes)
                actions.Close(w);
        },false));
        return list;
    }

    private void RefreshResults()
    {
        Invalidate();
        PostUi(()=>context.API.ChangeQuery(Volatile.Read(ref lastQuery),true));
    }

    private void EditProfile(OpenWindow w)
    {
        WindowActions.Check(w);
        var p=profiles.Get(w.Key);
        if(OnUi(()=>Editor.Edit("Name this window",w.Title,new[]{("Window name",p.Alias),("Group (optional)",p.Group)})) is { } values)
            {profiles.Set(w.Key,p with{Alias=values[0].Trim(),Group=values[1].Trim()});RefreshResults();}
    }
    private void RecoverAll()
    {
        var windows=Snapshot(true).Windows.Where(w=>w.Lost && !w.Minimized && w.CurrentDesktop==true && w.Key.Marker!=0).ToList();
        var monitor=WindowRegistry.CurrentMonitor();
        if(windows.Count==0){Notify("No lost visible windows on the current desktop.");return;}
        if(OnUi(()=>MessageBox.Show($"Recover {windows.Count} lost window(s) to {profiles.MonitorName(monitor)}?","Window Focus",MessageBoxButton.YesNo,MessageBoxImage.Question))!=MessageBoxResult.Yes)return;
        var approved=windows.Select(w=>w.Key).ToHashSet();
        windows=Snapshot(true).Windows.Where(w=>approved.Contains(w.Key) && w.Lost && !w.Minimized && w.CurrentDesktop==true).ToList();
        int success=0;
        var errors=new List<string>();
        foreach(var w in windows)
        {
            try { if(actions.RecoverIfLost(w,monitor)) success++; }
            catch(Exception ex){errors.Add(w.Title+": "+ex.Message);}
        }
        Notify($"Recovered {success} of {approved.Count} originally selected windows.");
        if(errors.Count>0) OnUi(()=>{MessageBox.Show(string.Join("\n",errors),"Windows not recovered",MessageBoxButton.OK,MessageBoxImage.Warning);});
    }
    private void Diagnostics()
    {
        var (windows,ds)=Snapshot(true);
        var monitors=Volatile.Read(ref this.monitors);
        string text=$"Windows: {windows.Count}\nNamed: {windows.Count(w=>profiles.Get(w.Key).Alias.Length>0)}\nLost: {windows.Count(w=>w.Lost)}\nVirtual desktops: {(ds.Count==0?"not reported":ds.Count.ToString())}\nDesktop discovery: {desktops.ListingStatus}\n\n"+
            string.Join("\n",monitors.Select(m=>$"{profiles.MonitorName(m)}: {m.Bounds.Width}×{m.Bounds.Height} at {m.Bounds.Left},{m.Bounds.Top}"));
        OnUi(()=>{MessageBox.Show(text,"Window Focus diagnostics",MessageBoxButton.OK,MessageBoxImage.Information);});
    }

    public Control CreateSettingPanel()
    {
        var panel=new StackPanel{Margin=new Thickness(16)};
        panel.Children.Add(new TextBlock{Text="Window Focus",FontSize=22,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="Name windows privately and navigate your workspace without changing application titles.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,16)});
        var named=new CheckBox{Content="Prioritize named windows",IsChecked=profiles.PreferNamed,Margin=new Thickness(0,4,0,4)};
        var current=new CheckBox{Content="Search current desktop only",IsChecked=profiles.CurrentOnly,Margin=new Thickness(0,4,0,4)};
        async Task SaveOptions()
        {
            bool prefer=named.IsChecked==true,only=current.IsChecked==true;
            named.IsEnabled=current.IsEnabled=false;
            try { await PerformAsync(()=>profiles.Options(prefer,only),false); }
            finally
            {
                named.IsChecked=profiles.PreferNamed;
                current.IsChecked=profiles.CurrentOnly;
                named.IsEnabled=current.IsEnabled=true;
            }
        }
        named.Click+=async (_,_)=>await SaveOptions();current.Click+=async (_,_)=>await SaveOptions();
        panel.Children.Add(named);panel.Children.Add(current);
        panel.Children.Add(new TextBlock{Text="Monitor names",FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,20,0,8)});
        var monitorPanel=new StackPanel();
        panel.Children.Add(monitorPanel);
        void PopulateMonitors()
        {
            monitorPanel.Children.Clear();
            foreach(var m in Volatile.Read(ref monitors))
            {
                var b=new Button{Content=profiles.MonitorName(m),HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,2,0,2)};
                b.Click+=async (_,_)=>{
                    var old=profiles.MonitorName(m);
                    if(Editor.Edit("Monitor name",m.Device,new[]{("Name (empty to reset)",old.Contains(" · ")?old.Split(" · ",2)[1]:"")}) is {} v)
                    {
                        b.IsEnabled=false;
                        try { await PerformAsync(()=>profiles.RenameMonitor(m,v[0]),false); }
                        finally { b.Content=profiles.MonitorName(m);b.IsEnabled=true; }
                    }
                };
                monitorPanel.Children.Add(b);
            }
        }
        PopulateMonitors();
        panel.Loaded+=async (_,_)=>{
            await PerformAsync(()=>Volatile.Write(ref monitors,WindowRegistry.Monitors()),false);
            if(!disposed && panel.IsLoaded)PopulateMonitors();
        };
        void Add(string title,Action click)
        {
            var b=new Button{Content=title,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Left};
            b.Click+=async (_,_)=>{b.IsEnabled=false;try{await PerformAsync(click,false);}finally{b.IsEnabled=true;}};panel.Children.Add(b);
        }
        Add("Export portable settings",()=>{var path=OnUi(()=>{var d=new SaveFileDialog{Filter="JSON settings (*.json)|*.json",FileName="window-focus-settings.json"};return d.ShowDialog()==true?d.FileName:null;});if(path is not null)profiles.Export(path);});
        Add("Import portable settings",()=>{var path=OnUi(()=>{var d=new OpenFileDialog{Filter="JSON settings (*.json)|*.json"};return d.ShowDialog()==true?d.FileName:null;});if(path is not null){profiles.Import(path);OnUi(()=>{named.IsChecked=profiles.PreferNamed;current.IsChecked=profiles.CurrentOnly;});}});
        Add("Diagnostics",Diagnostics);
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(worker is not null)
        {
            worker.Stop(()=>recent?.Dispose());
            _=worker.Completion.ContinueWith(t=>context.API.LogException(nameof(Main),"Native worker shutdown failed",t.Exception!.GetBaseException()),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        }
    }
}
