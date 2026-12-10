using Flow.Launcher.Plugin;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.IO;
using Microsoft.Win32;

namespace WindowFocus;

public sealed class Main : IAsyncPlugin, IContextMenu, ISettingProvider, IDisposable
{
    private readonly string? settingsPath;
    public Main() { }
    internal Main(string settingsPath) => this.settingsPath=settingsPath;

    private sealed record WindowContext(OpenWindow Window,string Keyword);
    private sealed record PresetContext(Guid Id,long Revision);
    private const string Icon="Images/icon.png";
    private readonly DesktopService desktops=new();
    private readonly RenameSession renameSession=new();
    private sealed record CapturedInput(long SessionId,bool Group,string Value);
    private CapturedInput? capturedInput;
    private Window? inputHost;
    private TextBox? inputBox;
    private bool inputAttached;
    private string inputKeyword="wf";
    private string lastActionKeyword="wf";
    private long visibilityEpoch;
    private long renameRefreshEpoch;
    private bool visibilitySubscribed;

    private void CaptureRenameInput(object sender,TextChangedEventArgs e)
    {
        if(e.OriginalSource is not TextBox box || box.Name!="QueryTextBox")return;
        inputBox=box;
        var draft=renameSession.Current;
        if(draft is null)return;
        string text=box.Text.TrimStart();
        int separator=text.IndexOf(' ');
        if(separator<0 || !text[..separator].Equals(inputKeyword,StringComparison.OrdinalIgnoreCase))return;
        if(RenameSession.TryRead(text[(separator+1)..].TrimStart(),out bool group,out string value) && group==draft.EditingGroup)
            Volatile.Write(ref capturedInput,new(draft.SessionId,group,value));
    }

    private void AttachRenameInput()
    {
        if(inputAttached)return;
        inputHost=Application.Current?.MainWindow;
        if(inputHost is null)return;
        inputHost.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(CaptureRenameInput),true);
        inputAttached=true;
    }

    private void DetachRenameInput()
    {
        if(inputAttached)inputHost?.RemoveHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(CaptureRenameInput));
        inputHost=null;
        inputBox=null;
        inputAttached=false;
        Volatile.Write(ref capturedInput,null);
    }

    private RenameDraft? SyncDraft()
    {
        var draft=renameSession.Current;
        var input=Volatile.Read(ref capturedInput);
        if(draft is not null && input is not null && input.SessionId==draft.SessionId && input.Group==draft.EditingGroup)
            return renameSession.Update(input.Group,input.Value);
        return draft;
    }
    private Profiles profiles=null!;
    private StaWorker worker=null!;
    private IReadOnlyList<Monitor> monitors=Array.Empty<Monitor>();
    private WindowRegistry registry=null!;
    private WindowActions actions=null!;
    private WorkspaceService workspace=null!;
    private WorkspaceWindow? workspaceWindow;
    private LateWatcher lateWatcher=null!;
    private PluginInitContext context=null!;
    private Dispatcher dispatcher=null!;
    private RecentWindows recent=null!;
    private IReadOnlyList<OpenWindow> snapshot=Array.Empty<OpenWindow>();
    private IReadOnlyList<OpenWindow> inventory=Array.Empty<OpenWindow>();
    private IReadOnlyList<DesktopInfo> desktopList=Array.Empty<DesktopInfo>();
    private long scannedAt=-1000;
    private long generation;
    private long scannedGeneration=-1;
    private long scanCount;
    private long lastScanMs;
    private volatile bool disposed;

    public async Task InitAsync(PluginInitContext ctx)
    {
        context=ctx;
        dispatcher=Application.Current.Dispatcher;
        worker=new StaWorker();
        try
        {
            await worker.RunAsync(()=>{
                profiles=new Profiles(settingsPath);
                registry=new WindowRegistry(desktops);
                actions=new WindowActions(desktops,profiles);
                workspace=new WorkspaceService(profiles,desktops,()=>{Snapshot(true);return (inventory,monitors);},registry.Observations);
                desktops.AdvancedEnabled=profiles.AdvancedDesktopActions;
                recent=new RecentWindows();
                lateWatcher=new LateWatcher(profiles,workspace,worker,Notify);
                lateWatcher.Sync();
            }).ConfigureAwait(false);
            context.API.VisibilityChanged+=OnLauncherVisibilityChanged;
            visibilitySubscribed=true;
            if(profiles.LoadError is not null)
                Notify("Settings could not be loaded. The original file will be backed up before saving.");
        }
        catch
        {
            worker.Stop(()=>{try{lateWatcher?.Dispose();recent?.Dispose();}finally{desktops.Dispose();}});
            throw;
        }
    }

    private void OnLauncherVisibilityChanged(object sender,VisibilityChangedEventArgs args)
    {
        long epoch=Interlocked.Increment(ref visibilityEpoch);
        if(!args.IsVisible || disposed || dispatcher.HasShutdownStarted)return;
        _=dispatcher.InvokeAsync(()=>{
            if(disposed || epoch!=Volatile.Read(ref visibilityEpoch) || !context.API.IsMainWindowVisible())return;
            try
            {
                if(Application.Current?.MainWindow?.FindName("QueryTextBox") is not TextBox box)return;
                string text=box.Text.TrimStart();
                int separator=text.IndexOf(' ');
                if(separator<0 || !text[..separator].Equals(Volatile.Read(ref lastActionKeyword),StringComparison.OrdinalIgnoreCase))return;
                if(!Search.TryRenameQuery(text[(separator+1)..],out _))return;
                Interlocked.Exchange(ref renameRefreshEpoch,epoch);
                context.API.ReQuery(true);
            }
            catch(Exception ex)
            {
                context.API.LogException(nameof(Main),"Could not refresh rename results on launcher open",ex);
            }
        },DispatcherPriority.Background);
    }

    private (IReadOnlyList<OpenWindow> Windows,IReadOnlyList<DesktopInfo> Desktops) Snapshot(bool force=false,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        long targetGeneration=Volatile.Read(ref generation);
        if(ScanPolicy.NeedsRefresh(force,targetGeneration,scannedGeneration,Environment.TickCount64,scannedAt))
        {
            long started=Environment.TickCount64;
            var displays=WindowRegistry.Monitors();
            var windows=registry.Scan(displays,token);
            var ds=desktops.List();
            snapshot=windows;
            Volatile.Write(ref desktopList,ds);
            Volatile.Write(ref monitors,displays);
            scannedAt=Environment.TickCount64;
            scannedGeneration=targetGeneration;
            scanCount++;
            lastScanMs=scannedAt-started;
        }
        token.ThrowIfCancellationRequested();
        var rules=profiles.IgnoreRules;
        inventory=snapshot.Select(registry.Decorate).ToArray();
        return (inventory.Where(w=>w.Local?.Ignored!=true&&!WorkspaceMatching.IsIgnored(rules,w.Key,w.Path??w.App,w.WindowClass,w.Title)).ToArray(),desktopList);
    }

    private void Invalidate()
    {
        Interlocked.Increment(ref generation);
    }

    private async Task<T> OnUiAsync<T>(Func<T> action)
    {
        ObjectDisposedException.ThrowIf(disposed || dispatcher.HasShutdownStarted,this);
        return await dispatcher.InvokeAsync(()=>{
            ObjectDisposedException.ThrowIf(disposed,this);
            return action();
        }).Task.ConfigureAwait(false);
    }
    private Task OnUiAsync(Action action) => OnUiAsync(()=>{action();return true;});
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

    private ValueTask<bool> PerformAsync(Action action,bool hide=true) =>
        PerformWorkflowAsync(async ()=>{
            await worker.RunAsync(action).ConfigureAwait(false);
            return hide;
        });

    private async ValueTask<bool> PerformWorkflowAsync(Func<Task<bool>> operation)
    {
        if(disposed)return false;
        try
        {
            bool hide=await operation().ConfigureAwait(false);
            Invalidate();
            if(!disposed)await SyncLateAsync().ConfigureAwait(false);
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

    private Result WorkflowCommand(string title,string subtitle,Func<Task<bool>> operation,int score=1000)
        =>new(){Title=title,SubTitle=subtitle,IcoPath=Icon,Score=score,AsyncAction=_=>PerformWorkflowAsync(operation)};

    public async Task<List<Result>> QueryAsync(Query query,CancellationToken token)
    {
        if(disposed)return new();
        token.ThrowIfCancellationRequested();
        if(!string.IsNullOrWhiteSpace(query.ActionKeyword))Volatile.Write(ref lastActionKeyword,query.ActionKeyword);
        var command=SpecialCommand((query.Search??"").Trim());
        if(command is not null)return new(){command};
        try
        {
            var pending=worker.RunAsync(()=>QueryCore(query,token),token);
            try { return await pending.WaitAsync(token).ConfigureAwait(false); }
            catch(OperationCanceledException) when(token.IsCancellationRequested)
            {
                _=pending.ContinueWith(t=>context.API.LogException(nameof(Main),"Canceled query failed",t.Exception!.GetBaseException()),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
                throw;
            }
        }
        catch(ObjectDisposedException) when(disposed) { return new(); }
        catch(OperationCanceledException) when(disposed) { return new(); }
    }

    private Result? SpecialCommand(string query)
    {
        var section=query.ToLowerInvariant() switch
        {
            "workspace"=>"Workspace","windows"=>"Windows","inbox"=>"Inbox","unnamed"=>"Unnamed","ignored"=>"Ignored",_=>null
        };
        if(section is not null)return WorkflowCommand("Window Focus · "+section,"Open the native Workspace editor without moving windows",()=>OpenWorkspaceAsync(section));
        if(query.Equals("capture",StringComparison.OrdinalIgnoreCase))
            return WorkflowCommand("Capture current layout","Capture named windows to an editable draft, without moving them",()=>OpenWorkspaceAsync("Workspace",capture:true));
        if(query.Equals("undo",StringComparison.OrdinalIgnoreCase))
            return WorkflowCommand("Undo last layout Apply","Restore verified original placements",UndoWorkspaceAsync);
        if(query.Equals("stack next",StringComparison.OrdinalIgnoreCase)||query.Equals("stack prev",StringComparison.OrdinalIgnoreCase))
            return WorkflowCommand("Switch stack member","Raise the next or previous member without moving other windows",()=>SwitchStackAsync(query.EndsWith("next",StringComparison.OrdinalIgnoreCase)?1:-1));
        if(query.Equals("recover all",StringComparison.OrdinalIgnoreCase))
            return WorkflowCommand("Recover lost windows","Center only windows outside all connected displays",RecoverAllAsync);
        if(query.Equals("diagnostics",StringComparison.OrdinalIgnoreCase))
            return WorkflowCommand("Window Focus diagnostics","Display monitors, desktop support and window counts",DiagnosticsAsync);
        return null;
    }

    private List<Result> QueryCore(Query query,CancellationToken token)
    {
        try
        {
            string raw=query.Search??"";
            string keyword=string.IsNullOrWhiteSpace(query.ActionKeyword)?"wf":query.ActionKeyword;
            token.ThrowIfCancellationRequested();
            if(RenameSession.TryRead(raw.TrimStart(),out bool editingGroup,out string value))
            {
                var current=renameSession.Current;
                var input=Volatile.Read(ref capturedInput);
                if(current is not null && input is not null && input.SessionId==current.SessionId && input.Group==editingGroup)
                    value=input.Value;
                return RenameResults(renameSession.Update(editingGroup,value),keyword);
            }
            SyncDraft();
            string q=raw.Trim();
            bool rename=Search.TryRenameQuery(q,out var renameFilter);
            if(rename)q=renameFilter;
            var pending=renameSession.Current;
            if(pending is not null && !WindowIdentity.MatchesHandle(pending.Target))
            {
                renameSession.Cancel(pending.Revision);
                pending=null;
                PostUi(()=>{if(renameSession.Current is null)DetachRenameInput();});
            }
            if(rename && pending is not null)return PendingRenameResults(pending,keyword);
            long resultEpoch=Volatile.Read(ref renameRefreshEpoch);
            nint renameMonitor=rename?recent.RenameMonitor():0;
            var (windows,ds)=Snapshot(query.IsReQuery,token);
            if(!rename&&(q.Equals("layouts",StringComparison.OrdinalIgnoreCase)||q.Equals("layout",StringComparison.OrdinalIgnoreCase)||q.StartsWith("layout ",StringComparison.OrdinalIgnoreCase)))return PresetResults(q,windows);
            if(!rename && q.Equals("last",StringComparison.OrdinalIgnoreCase))
            {
                var previous=recent.Previous(windows);
                return previous is null?new(){Information("No previous window","Activate at least two application windows first")}:
                    new(){WindowResult(previous,ds.FirstOrDefault(d=>d.Id==previous.DesktopId),1000,keyword:keyword)};
            }
            if(!rename && (q.StartsWith("new ",StringComparison.OrdinalIgnoreCase) || q.Equals("new",StringComparison.OrdinalIgnoreCase)))
            {
                string app=q.Length>3?q[4..].Trim():"";
                var candidates=windows.Where(WindowActions.IsLaunchSupported).Where(w=>w.App.Contains(app,StringComparison.OrdinalIgnoreCase)||WindowDetails(w).Alias.Contains(app,StringComparison.OrdinalIgnoreCase))
                    .GroupBy(w=>w.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).Where(WindowActions.CanLaunch).ToList();
                var launches=candidates.Select(w=>Command($"New {w.App} window",w.Path??w.App,()=>actions.NewWindow(w))).ToList();
                foreach(string name in WindowActions.SupportedApps.Where(a=>a.Contains(app,StringComparison.OrdinalIgnoreCase) && !candidates.Any(w=>w.App.Equals(a,StringComparison.OrdinalIgnoreCase))))
                {
                    if(WindowActions.InstalledPath(name) is { } path)
                        launches.Add(Command($"New {name} window",path,()=>WindowActions.Launch(name,path)));
                }
                return launches.Count==0?new(){Information("No supported application","Try chrome, msedge, firefox, explorer, brave, vivaldi, notepad or code")}:launches;
            }
            var list=new List<Result>();
            var terms=Search.Parse(q).ToArray();
            bool includeLost=terms.Any(t=>!t.Literal && t.Value.Equals("lost",StringComparison.OrdinalIgnoreCase));
            var desktopById=ds.GroupBy(d=>d.Id).ToDictionary(g=>g.Key,g=>g.First());
            foreach(var w in windows)
            {
                token.ThrowIfCancellationRequested();
                if(profiles.CurrentOnly && w.CurrentDesktop!=true && !includeLost) continue;
                var profile=WindowDetails(w);
                desktopById.TryGetValue(w.DesktopId,out var d);
                var item=new SearchItem(profile.Alias,w.Title,w.App,profile.Group,profiles.MonitorName(w.Monitor),d?.Name??"",
                    w.Monitor?.Number??0,d?.Number??0,profile.Alias.Length>0,profile.Favorite,w.Lost,w.Minimized,w.CurrentDesktop==true,recent.IsRecent(w.Key));
                int? score=Search.Score(item,terms,profiles.PreferNamed);
                if(score.HasValue) list.Add(WindowResult(w,d,score.Value,rename,keyword,resultEpoch));
            }
            if(rename)
            {
                token.ThrowIfCancellationRequested();
                var preferred=recent.PreferredRename(list.Select(r=>r.ContextData).OfType<WindowContext>().Select(c=>c.Window),renameMonitor);
                foreach(var result in list)
                {
                    result.AddSelectedCount=false;
                    if(preferred is not null && result.ContextData is WindowContext row && ReferenceEquals(row.Window,preferred))
                    {
                        result.Score=Result.MaxScore;
                        result.SubTitle="Last active on this monitor · "+result.SubTitle;
                        result.SubTitleToolTip=result.SubTitle;
                    }
                }
            }
            if(!rename && q.Length==0)
            {
                list.Add(new Result{Title="Name or rename a window",SubTitle="Last active window on this monitor first · "+keyword+" rename",IcoPath=Icon,Score=1000,Action=_=>{context.API.ChangeQuery(keyword+" rename ",true);return false;}});
                list.Add(WorkflowCommand("Open Window Workspace","Arrange named windows and manage presets · "+keyword+" workspace",()=>OpenWorkspaceAsync("Workspace"),900));
            }
            if(q.Length==0 && pending is not null)list.AddRange(PendingRenameResults(pending,keyword));
            foreach(var duplicate in list.GroupBy(r=>(r.Title,r.SubTitle)).Where(g=>g.Count()>1))
                foreach(var result in duplicate)
                    if(result.ContextData is WindowContext row){result.SubTitle+=$" · HWND {row.Window.Key.Handle.ToInt64():X}";result.SubTitleToolTip=result.SubTitle;}
            return list.OrderByDescending(r=>r.Score).ThenBy(r=>r.Title,StringComparer.CurrentCultureIgnoreCase).ThenBy(r=>r.RecordKey,StringComparer.Ordinal).ToList();
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
        catch(Exception ex)
        {
            context.API.LogException(nameof(Main),"Window search failed",ex);
            return new(){Information("Window search unavailable",ex.Message)};
        }
    }
    private List<Result> PresetResults(string query,IReadOnlyList<OpenWindow> windows)
    {
        var state=workspace.State();
        string filter=query.StartsWith("layout ",StringComparison.OrdinalIgnoreCase)?query[7..].Trim():"";
        var terms=Search.Parse(filter).ToArray();
        var candidates=state.Presets.Where(p=>terms.Length==1&&terms[0].Literal?p.Name.Equals(terms[0].Value,StringComparison.OrdinalIgnoreCase):terms.All(t=>p.Name.Contains(t.Value,StringComparison.OrdinalIgnoreCase))).ToArray();
        var results=new List<Result>();
        foreach(var preset in candidates.OrderByDescending(p=>p.Name.Equals(string.Join(" ",terms.Select(t=>t.Value)),StringComparison.OrdinalIgnoreCase)).ThenBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(p=>p.Id))
        {
            var ids=preset.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToHashSet();
            int available=state.Profiles.Count(p=>ids.Contains(p.Id)&&p.Binding is not null&&windows.Any(w=>w.Key.RecordKey==p.Binding&&w.CurrentDesktop==true&&!w.Restricted));
            string suffix=candidates.Count(p=>p.Name.Equals(preset.Name,StringComparison.OrdinalIgnoreCase))>1?" · "+preset.Id.ToString("N")[..8]:"";
            var result=WorkflowCommand("Apply: "+preset.Name+suffix,$"{available}/{ids.Count} available · "+(state.ActivePreset==preset.Id?(state.ActiveRevision!=preset.Revision?"Older revision applied":state.Partial?"Partially applied":"Active"):"Saved layout"),()=>ApplyWorkspaceAsync(preset.Id,preset.Revision));
            result.RecordKey="preset:"+preset.Id.ToString("N");
            result.ContextData=new PresetContext(preset.Id,preset.Revision);
            result.AddSelectedCount=false;
            results.Add(result);
        }
        if(results.Count==0)results.Add(Information("No matching presets","Create a layout in "+Volatile.Read(ref lastActionKeyword)+" workspace"));
        results.Add(WorkflowCommand("Manage presets","Open the editor without applying a layout",()=>OpenWorkspaceAsync("Presets"),500));
        return results;
    }
    private async Task<bool> OpenWorkspaceAsync(string section,Guid? presetId=null,Identity? window=null,bool capture=false)
    {
        nint launcher=await OnUiAsync(()=>Application.Current?.MainWindow is { } host?new System.Windows.Interop.WindowInteropHelper(host).Handle:0).ConfigureAwait(false);
        var data=await worker.RunAsync(()=>{
            var inventory=workspace.Read();
            var handle=launcher==0?0:Native.MonitorFromWindow(launcher,2);
            var display=monitors.FirstOrDefault(m=>m.Handle==handle)??WindowRegistry.CurrentMonitor();
            return (Inventory:inventory,Start:display.Work);
        }).ConfigureAwait(false);
        var editor=await OnUiAsync(()=>{
            if(workspaceWindow is null)
            {
                var created=new WorkspaceWindow(workspace,worker,data.Inventory,()=>context.API.IsApplicationDarkTheme(),WorkspaceChanged,data.Start,section);
                workspaceWindow=created;
                created.Closed+=(_,_)=>{if(ReferenceEquals(workspaceWindow,created))workspaceWindow=null;};
                created.Show();
            }
            var current=workspaceWindow;
            if(current is null)throw new InvalidOperationException("Workspace closed.");
            if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;
            current.Activate();
            return current;
        }).ConfigureAwait(false);
        await (await OnUiAsync<Task>(()=>editor.Reopen(section,presetId,window,data.Inventory)).ConfigureAwait(false)).ConfigureAwait(false);
        if(capture)await (await OnUiAsync<Task>(editor.CaptureFromFlow).ConfigureAwait(false)).ConfigureAwait(false);
        return true;
    }
    private void WorkspaceChanged()
    {
        RefreshResults();
        _=SyncLateAsync();
    }
    private async Task SyncLateAsync()
    {
        try{if(!disposed)await worker.RunAsync(()=>lateWatcher.Sync()).ConfigureAwait(false);}
        catch(ObjectDisposedException) when(disposed){}
        catch(OperationCanceledException) when(disposed){}
        catch(Exception ex){Notify("Could not update late-window policy ("+ex.GetType().Name+").");}
    }
    private async Task<bool> ApplyWorkspaceAsync(Guid id,long revision)
    {
        var report=await worker.RunAsync(()=>workspace.Apply(id,revision,CancellationToken.None)).ConfigureAwait(false);
        var state=await worker.RunAsync(workspace.State).ConfigureAwait(false);
        var lines=report.Results.Select(r=>{
            var alias=state.Profiles.FirstOrDefault(p=>p.Id==r.ProfileId)?.Details.Alias;
            return (string.IsNullOrEmpty(alias)?r.ProfileId.ToString("N")[..8]:alias)+": "+r.Status+(r.Reason is null?"":" — "+r.Reason);
        });
        string message=string.Join("\n",lines);
        await OnUiAsync(()=>{DialogTheme.Message(report.Complete?"Layout applied":"Layout partially applied",message.Length==0?"No assigned windows were available.":message,context.API.IsApplicationDarkTheme());}).ConfigureAwait(false);
        return true;
    }
    private async Task<bool> UndoWorkspaceAsync()
    {
        var errors=await worker.RunAsync(()=>workspace.Undo()).ConfigureAwait(false);
        await OnUiAsync(()=>{DialogTheme.Message("Undo last layout",errors.Count==0?"Original verified windows restored.":string.Join("\n",errors),context.API.IsApplicationDarkTheme());}).ConfigureAwait(false);
        return true;
    }
    private async Task<bool> SwitchStackAsync(int direction)
    {
        await worker.RunAsync(()=>{var previous=recent.LastActive(Snapshot(true).Windows);workspace.Stack(direction,previous?.Key);}).ConfigureAwait(false);
        return true;
    }
    private static Result Information(string title,string subtitle)=>new(){Title=title,SubTitle=subtitle,IcoPath=Icon,Score=1000,Action=_=>false};

    private Profile WindowDetails(OpenWindow w)=>w.Local?.Details??profiles.Get(w.Key);
    private Result WindowResult(OpenWindow w,DesktopInfo? d,int score,bool rename=false,string keyword="wf",long resultEpoch=0)
    {
        var p=WindowDetails(w);
        string location=d is null?(w.CurrentDesktop==true?"Current desktop":"Desktop ?"):$"D{d.Number} · {d.Name}";
        string status=string.Join(" · ",new[]{(w.Restricted||w.Key.Started<=0)?"Read-only":null,w.Lost?"Off-screen":null,w.Minimized?"Minimized":null,w.Maximized?"Maximized":null,p.Favorite?"Favorite":null,p.Group.Length>0?p.Group:null}.OfType<string>());
        string subtitle=string.Join(" · ",new[]{rename?"Enter to rename":"Right-click / Ctrl+O: rename",p.Alias.Length>0?w.Title:null,w.App,profiles.MonitorName(w.Monitor),location,status.Length>0?status:null,w.CurrentDesktop==false && !profiles.AdvancedDesktopActions && !rename?"Switch desktop manually":null}.OfType<string>());
        string display=p.Alias.Length>0?p.Alias:w.Title;
        return new(){Title=rename?"Rename: "+display:display,SubTitle=subtitle,IcoPath=Icon,
            Score=score,RecordKey=(rename?"rename:":"")+w.Key.RecordKey,TitleToolTip=w.Title,SubTitleToolTip=subtitle,ContextData=new WindowContext(w,keyword),
            AsyncAction=_=>rename||w.Restricted||w.Key.Started<=0?PerformWorkflowAsync(()=>BeginRenameAsync(w,keyword,resultEpoch)):PerformAsync(()=>actions.Focus(w))};
    }

    public List<Result> LoadContextMenus(Result selectedResult)
    {
        if(disposed)return new();
        if(selectedResult.ContextData is PresetContext preset)return new(){WorkflowCommand("Open preset in Workspace","Preview or edit without moving windows",()=>OpenWorkspaceAsync("Presets",preset.Id)),WorkflowCommand("Apply preset","Explicitly apply the saved revision",()=>ApplyWorkspaceAsync(preset.Id,preset.Revision))};
        if(selectedResult.ContextData is not WindowContext selection)return new();
        var w=selection.Window;
        if(!WindowIdentity.MatchesHandle(w.Key)) return new(){Information("Window no longer available","Refresh the search and select a live window.")};
        if(w.Restricted||w.Key.Started<=0) return new(){
            WorkflowCommand("Name / rename window","Local alias only; does not modify the application",()=>BeginRenameAsync(w,selection.Keyword)),
            Command("Ignore this window","Exclude this observation without modifying the application",()=>{workspace.Ignore(w,IgnoreKind.LiveWindow);RefreshResults();},false),
            WorkflowCommand("Open in Workspace","Manage local metadata for this window",()=>OpenWorkspaceAsync("Windows",window:w.Key))};
        var p=WindowDetails(w);
        var list=new List<Result>
        {
            WorkflowCommand("Name / rename window","Private alias, independent of the application's title",()=>BeginRenameAsync(w,selection.Keyword)),
            Command("Focus window","Focus without rearranging windows",()=>actions.Focus(w)),
            WorkflowCommand("Assign / bind / ignore in Workspace","Open inventory and select this window",()=>OpenWorkspaceAsync("Windows",window:w.Key)),
            Command(p.Favorite?"Remove from favorites":"Add to favorites","Prioritize this window in search",()=>{var key=actions.BindAllowed(w).Key;profiles.Set(key,profiles.Get(key) with{Favorite=!p.Favorite},w.Path??w.App,w.WindowClass);RefreshResults();},false),
            Command("Recover to cursor monitor","Restore and center within the visible work area",()=>actions.Recover(w,WindowRegistry.CurrentMonitor())),
            Command("Center on its monitor","Keep its desktop and center within the work area",()=>actions.CenterOnOwnMonitor(w)),
            Command("Bring here",profiles.AdvancedDesktopActions?"Move to the current desktop and cursor monitor, then focus":"Center a window on the current desktop and cursor monitor",()=>actions.Bring(w,WindowRegistry.CurrentMonitor())),
            WorkflowCommand("Preview window","Display a live DWM thumbnail when available",async ()=>{
                var bound=await worker.RunAsync(()=>actions.BindAllowed(w)).ConfigureAwait(false);
                await OnUiAsync(()=>PreviewWindow.ShowPreview(bound,context.API.IsApplicationDarkTheme())).ConfigureAwait(false);
                return false;
            }),
            Command("Restore","Return to normal or previous maximized state",()=>actions.Show(w,9)),
            Command("Minimize","Minimize this window",()=>actions.Show(w,6)),
            Command("Maximize","Maximize this window",()=>actions.Show(w,3)),
            Command(w.Topmost?"Disable always on top":"Always on top","Toggle topmost state",()=>actions.Topmost(w,!w.Topmost)),
            WorkflowCommand("Copy original title","Copy the current application title",async ()=>{
                var title=await worker.RunAsync(()=>Native.Title(WindowActions.Check(actions.BindAllowed(w)))).ConfigureAwait(false);
                await OnUiAsync(()=>Clipboard.SetText(title)).ConfigureAwait(false);
                return false;
            })
        };
        if(p.Alias.Length>0)list.Insert(2,Command("Reset name","Remove the alias without modifying the window",()=>{var key=actions.BindAllowed(w).Key;profiles.Set(key,profiles.Get(key) with{Alias=""});RefreshResults();},false));
        if(WindowActions.IsLaunchSupported(w))list.Add(Command("New application window","Launch a new window for this application",()=>actions.NewWindow(w)));
        foreach(var monitor in Volatile.Read(ref monitors))
        {
            var target=monitor;
            list.Add(Command($"Move to {profiles.MonitorName(target)}","Preserve relative placement where possible",()=>actions.Position(w,target,false)));
        }
        foreach(var desktop in (profiles.AdvancedDesktopActions?Volatile.Read(ref desktopList):Array.Empty<DesktopInfo>()).Where(d=>d.Id!=w.DesktopId))
        {
            var target=desktop;
            list.Add(Command($"Move to D{target.Number} · {target.Name}","Move without switching your active desktop",()=>actions.MoveDesktop(w,target.Id)));
        }
        list.Add(WorkflowCommand("Close window","Ask the application to close normally",async ()=>{
            var bound=await worker.RunAsync(()=>actions.BindAllowed(w)).ConfigureAwait(false);
            var title=await worker.RunAsync(()=>Native.Title(WindowActions.Check(bound))).ConfigureAwait(false);
            if(await OnUiAsync(()=>DialogTheme.Message("Close window",$"Close {title}?",context.API.IsApplicationDarkTheme(),true)).ConfigureAwait(false))
                await worker.RunAsync(()=>actions.Close(bound)).ConfigureAwait(false);
            return false;
        }));
        return list;
    }

    private void RefreshResults()
    {
        Invalidate();
        PostUi(()=>{if(context.API.IsMainWindowVisible())context.API.ReQuery(false);});
    }

    private List<Result> PendingRenameResults(RenameDraft draft,string keyword)
    {
        var resume=WorkflowCommand("Resume rename: "+draft.Title,"Unsaved draft · "+draft.Alias,()=>ResumeRenameAsync(keyword),1000000);
        var discard=WorkflowCommand("Discard rename draft","Cancel before choosing another window",()=>CancelRenameAsync(draft.Revision,keyword),900000);
        resume.AddSelectedCount=discard.AddSelectedCount=false;
        return new(){resume,discard};
    }

    private async Task ShowRenameQueryAsync(RenameDraft draft,string keyword,bool selectValue=false)
    {
        await OnUiAsync(()=>{
            inputKeyword=keyword;
            AttachRenameInput();
            Volatile.Write(ref capturedInput,null);
            context.API.BackToQueryResults();
            string prefix=keyword+" edit "+draft.Prompt+" ";
            context.API.ChangeQuery(prefix+draft.Value,true);
            context.API.FocusQueryTextBox();
            if(selectValue && inputBox is { } box && box.Text==prefix+draft.Value)
                box.Select(prefix.Length,draft.Value.Length);
        }).ConfigureAwait(false);
    }

    private async Task<bool> BeginRenameAsync(OpenWindow w,string keyword,long? resultEpoch=null)
    {
        if(resultEpoch.HasValue && resultEpoch.Value!=Volatile.Read(ref renameRefreshEpoch))
            return false;
        if(w.Restricted||w.Key.Started<=0)
        {
            var details=await worker.RunAsync(()=>workspace.LocalNameDetails(w)).ConfigureAwait(false);
            var input=await OnUiAsync(()=>Editor.Edit("Name window",w.Title+" · Local name only",new[]{("Alias",details.Alias),("Group",details.Group)},context.API.IsApplicationDarkTheme())).ConfigureAwait(false);
            if(input is not null)await worker.RunAsync(()=>workspace.NameLocal(w,input[0],input[1])).ConfigureAwait(false);
            RefreshResults();return false;
        }
        if(profiles.UseDialogEditor && renameSession.Current is null)return await EditProfileAsync(w).ConfigureAwait(false);
        var selected=await worker.RunAsync(()=>{
            if(SyncDraft() is { } existing && WindowIdentity.MatchesHandle(existing.Target))
                return (Draft:existing,New:false,SameWindow:existing.Target.SameWindow(w.Key));
            var bound=actions.BindAllowed(w);
            var p=profiles.Get(bound.Key);
            return (Draft:renameSession.Start(bound.Key,Native.Title(bound.Key.Handle),p.Alias,p.Group),New:true,SameWindow:true);
        }).ConfigureAwait(false);
        if(!selected.SameWindow)return await ReturnToRenameAsync(keyword).ConfigureAwait(false);
        await ShowRenameQueryAsync(selected.Draft,keyword,selected.New).ConfigureAwait(false);
        return false;
    }

    private async Task<bool> ResumeRenameAsync(string keyword)
    {
        var draft=await worker.RunAsync(SyncDraft).ConfigureAwait(false);
        if(draft is not null)await ShowRenameQueryAsync(draft,keyword).ConfigureAwait(false);
        else return await ReturnToRenameAsync(keyword).ConfigureAwait(false);
        return false;
    }

    private List<Result> RenameResults(RenameDraft? draft,string keyword)
    {
        if(draft is null)return new(){WorkflowCommand("No active rename draft","Choose a window first",()=>ReturnToRenameAsync(keyword))};
        if(!WindowIdentity.MatchesHandle(draft.Target))
        {
            renameSession.Cancel(draft.Revision);
            PostUi(()=>{if(renameSession.Current is null)DetachRenameInput();});
            return new(){WorkflowCommand("Window has closed","Draft discarded; choose another window",()=>ReturnToRenameAsync(keyword))};
        }
        var valid=renameSession.Confirm(draft.Revision) is not null;
        var list=new List<Result>();
        if(valid)
            list.Add(WorkflowCommand("Save name: "+(string.IsNullOrWhiteSpace(draft.Alias)?"(reset name)":draft.Alias.Trim()),
                draft.Title+" · Group: "+(string.IsNullOrWhiteSpace(draft.Group)?"(none)":draft.Group.Trim())+" · Enter to apply",
                ()=>SaveRenameAsync(draft.Revision,keyword),Result.MaxScore));
        else list.Add(Information("Name and group must be at most 120 characters","Shorten the text before saving"));
        list.Add(WorkflowCommand(draft.EditingGroup?"Edit name":"Edit group (optional)",
            draft.EditingGroup?draft.Alias:draft.Group,()=>SwitchRenameFieldAsync(draft.Revision,!draft.EditingGroup,keyword),900));
        list.Add(WorkflowCommand("Cancel rename","Discard the unsaved draft",()=>CancelRenameAsync(draft.Revision,keyword),800));
        foreach(var result in list){result.AddSelectedCount=false;result.AutoCompleteText=keyword+" edit "+draft.Prompt+" "+draft.Value;}
        return list;
    }

    private async Task<bool> ReturnToRenameAsync(string keyword)
    {
        await OnUiAsync(()=>{context.API.BackToQueryResults();context.API.ChangeQuery(keyword+" rename",true);context.API.FocusQueryTextBox();}).ConfigureAwait(false);
        return false;
    }

    private async Task<bool> SwitchRenameFieldAsync(long revision,bool group,string keyword)
    {
        var draft=await worker.RunAsync(()=>{SyncDraft();return renameSession.SwitchField(revision,group);}).ConfigureAwait(false);
        if(draft is not null)await ShowRenameQueryAsync(draft,keyword,true).ConfigureAwait(false);
        else RefreshResults();
        return false;
    }

    private async Task<bool> SaveRenameAsync(long revision,string keyword)
    {
        bool saved=await worker.RunAsync(()=>{
            SyncDraft();
            var draft=renameSession.Confirm(revision);
            if(draft is null)return false;
            var evidence=Snapshot(true).Windows.FirstOrDefault(w=>w.Key.SameWindow(draft.Target));
            if(evidence is null)throw new InvalidOperationException("The target window is unavailable or ignored.");
            profiles.Set(draft.Target,profiles.Get(draft.Target) with{Alias=draft.Alias.Trim(),Group=draft.Group.Trim()},evidence?.Path??evidence?.App,evidence?.WindowClass);
            renameSession.Cancel(revision);
            Invalidate();
            return true;
        }).ConfigureAwait(false);
        if(saved)
        {
            await OnUiAsync(()=>{DetachRenameInput();context.API.ChangeQuery(keyword+" rename",true);}).ConfigureAwait(false);
            return true;
        }
        RefreshResults();
        return false;
    }

    private async Task<bool> CancelRenameAsync(long revision,string keyword)
    {
        if(await worker.RunAsync(()=>renameSession.Cancel(revision)).ConfigureAwait(false))
        {
            await OnUiAsync(DetachRenameInput).ConfigureAwait(false);
            return await ReturnToRenameAsync(keyword).ConfigureAwait(false);
        }
        RefreshResults();
        return false;
    }

    private async Task<bool> EditProfileAsync(OpenWindow w)
    {
        var current=await worker.RunAsync(()=>{
            var bound=actions.BindAllowed(w);
            var p=profiles.Get(bound.Key);
            return (Title:Native.Title(bound.Key.Handle),Profile:p,Key:bound.Key,Path:bound.Path,App:bound.App,WindowClass:bound.WindowClass);
        }).ConfigureAwait(false);
        var values=await OnUiAsync(()=>Editor.Edit("Name this window",current.Title,new[]{("Window name",current.Profile.Alias),("Group (optional)",current.Profile.Group)},context.API.IsApplicationDarkTheme())).ConfigureAwait(false);
        if(values is null)return false;
        await worker.RunAsync(()=>{
            var live=Snapshot(true).Windows.FirstOrDefault(window=>window.Key==current.Key);
            if(live is null)throw new InvalidOperationException("The target window is unavailable or ignored.");
            profiles.Set(current.Key,profiles.Get(current.Key) with{Alias=values[0].Trim(),Group=values[1].Trim()},current.Path??current.App,current.WindowClass);
            RefreshResults();
        }).ConfigureAwait(false);
        return false;
    }

    private async Task<bool> RecoverAllAsync()
    {
        var initial=await worker.RunAsync(()=>{
            var windows=Snapshot(true).Windows.Where(w=>w.Lost && !w.Minimized && w.CurrentDesktop==true && !w.Restricted && w.Key.Started>0).ToArray();
            return (Windows:windows,Monitor:WindowRegistry.CurrentMonitor());
        }).ConfigureAwait(false);
        if(initial.Windows.Length==0){Notify("No lost visible windows on the current desktop.");return false;}
        if(!await OnUiAsync(()=>DialogTheme.Message("Recover lost windows",$"Recover {initial.Windows.Length} lost window(s) to {profiles.MonitorName(initial.Monitor)}?",context.API.IsApplicationDarkTheme(),true)).ConfigureAwait(false))return false;
        var approved=initial.Windows.Select(w=>w.Key).ToHashSet();
        var result=await worker.RunAsync(()=>{
            var windows=Snapshot(true).Windows.Where(w=>approved.Contains(w.Key) && w.Lost && !w.Minimized && w.CurrentDesktop==true).ToArray();
            int success=0;
            var errors=new List<string>();
            foreach(var w in windows)
            {
                if(disposed)break;
                try { if(actions.RecoverIfLost(w,initial.Monitor)) success++; }
                catch(Exception ex){errors.Add(w.Title+": "+ex.Message);}
            }
            return (Success:success,Errors:errors);
        }).ConfigureAwait(false);
        Notify($"Recovered {result.Success} of {approved.Count} originally selected windows.");
        if(result.Errors.Count>0)await OnUiAsync(()=>{DialogTheme.Message("Windows not recovered",string.Join("\n",result.Errors),context.API.IsApplicationDarkTheme());}).ConfigureAwait(false);
        return result.Success>0;
    }

    private async Task<bool> DiagnosticsAsync()
    {
        var text=await worker.RunAsync(()=>{
            var (windows,ds)=Snapshot(true);
            var displays=Volatile.Read(ref monitors);
            var ws=profiles.ReadWorkspace();
            var matching=WorkspaceMatching.Resolve(ws.Profiles,windows.Where(w=>!w.Restricted).Select(w=>new WindowEvidence(w.Key,w.Path??w.App,w.WindowClass)).ToArray());
            string exclusions=string.Join(", ",registry.LastExclusions.OrderBy(x=>x.Key).Select(x=>$"{x.Key}: {x.Value}"));
            return $"Preset active: {ws.ActivePreset.HasValue} · partial: {ws.Partial}\nProfiles: {ws.Profiles.Count} · exact: {matching.Count(m=>m.Exact is not null)} · candidates: {matching.Count(m=>m.Exact is null&&m.Candidates.Count>0)}\nExcluded: {exclusions}\nRestricted: {windows.Count(w=>w.Restricted)}\nWindows: {windows.Count} ({inventory.Count-windows.Count} ignored)\nNamed: {windows.Count(w=>WindowDetails(w).Alias.Length>0)}\nLost: {windows.Count(w=>w.Lost)}\nVirtual desktops: {(ds.Count==0?"not reported":ds.Count.ToString())}\nDesktop discovery: {desktops.ListingStatus}\nWindow event hooks: {recent.HookCount}/2 · late: {lateWatcher.HookCount}\nNative scans: {scanCount} (last {lastScanMs} ms)\nAdvanced desktop actions: {(profiles.AdvancedDesktopActions?"enabled":"disabled")}\n\n"+
                string.Join("\n",displays.Select(m=>$"{profiles.MonitorName(m)}: {m.Bounds.Width}×{m.Bounds.Height} at {m.Bounds.Left},{m.Bounds.Top}"));
        }).ConfigureAwait(false);
        await OnUiAsync(()=>{DialogTheme.Message("Window Focus diagnostics",text,context.API.IsApplicationDarkTheme());}).ConfigureAwait(false);
        return false;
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
        var dialogEditor=new CheckBox{Content="Use separate rename dialog instead of inline Flow search",IsChecked=profiles.UseDialogEditor,Margin=new Thickness(0,12,0,4)};
        panel.Children.Add(dialogEditor);
        dialogEditor.Click+=async (_,_)=>{
            bool useDialog=dialogEditor.IsChecked==true;
            dialogEditor.IsEnabled=false;
            try{await PerformAsync(()=>profiles.SetDialogEditor(useDialog),false);}
            finally{dialogEditor.IsChecked=profiles.UseDialogEditor;dialogEditor.IsEnabled=true;}
        };
        panel.Children.Add(new TextBlock{Text="Default: type the name directly in Flow Launcher, then select Save. Reopen the rename command to resume an unsaved draft.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
        var advanced=new CheckBox{Content="Advanced cross-desktop actions (experimental)",IsChecked=profiles.AdvancedDesktopActions,Margin=new Thickness(0,12,0,4)};
        panel.Children.Add(advanced);
        panel.Children.Add(new TextBlock{Text="Off by default. Search never initializes the private Windows desktop API. Enable only if you accept the risk of shell instability when explicitly switching or moving across desktops.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
        advanced.Click+=async (_,_)=>{
            bool enable=advanced.IsChecked==true;
            if(enable && !DialogTheme.Message("Advanced desktop actions","Advanced desktop actions use an undocumented Windows shell interface. They may be incompatible with your Windows build. Enable anyway?",context.API.IsApplicationDarkTheme(),true))
            {advanced.IsChecked=false;return;}
            advanced.IsEnabled=false;
            try{await PerformAsync(()=>{profiles.SetAdvancedDesktopActions(enable);desktops.AdvancedEnabled=profiles.AdvancedDesktopActions;if(!desktops.AdvancedEnabled)desktops.Dispose();},false);}
            finally{advanced.IsChecked=profiles.AdvancedDesktopActions;advanced.IsEnabled=true;}
        };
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
                    if(Editor.Edit("Monitor name",m.Device,new[]{("Name (empty to reset)",old.Contains(" · ")?old.Split(" · ",2)[1]:"")},context.API.IsApplicationDarkTheme()) is {} v)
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
        void Add(string title,Func<Task<bool>> click)
        {
            var b=new Button{Content=title,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Left};
            b.Click+=async (_,_)=>{b.IsEnabled=false;try{await PerformWorkflowAsync(click);}finally{b.IsEnabled=true;}};panel.Children.Add(b);
        }
        Add("Export portable settings",async ()=>{
            var path=await OnUiAsync(()=>{var d=new SaveFileDialog{Filter="JSON settings (*.json)|*.json",FileName="window-focus-settings.json"};return d.ShowDialog()==true?d.FileName:null;}).ConfigureAwait(false);
            if(path is not null)await worker.RunAsync(()=>profiles.Export(path)).ConfigureAwait(false);
            return false;
        });
        Add("Import portable settings",async ()=>{
            var path=await OnUiAsync(()=>{var d=new OpenFileDialog{Filter="JSON settings (*.json)|*.json"};return d.ShowDialog()==true?d.FileName:null;}).ConfigureAwait(false);
            if(path is not null)
            {
                await worker.RunAsync(()=>profiles.Import(path)).ConfigureAwait(false);
                await OnUiAsync(()=>{named.IsChecked=profiles.PreferNamed;current.IsChecked=profiles.CurrentOnly;dialogEditor.IsChecked=profiles.UseDialogEditor;PopulateMonitors();}).ConfigureAwait(false);
            }
            return false;
        });
        Add("Open Workspace",()=>OpenWorkspaceAsync("Workspace"));
        Add("Manage ignored windows",()=>OpenWorkspaceAsync("Ignored"));
        Add("Diagnostics",DiagnosticsAsync);
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Interlocked.Increment(ref visibilityEpoch);
        if(visibilitySubscribed)
        {
            context.API.VisibilityChanged-=OnLauncherVisibilityChanged;
            visibilitySubscribed=false;
        }
        if(dispatcher is not null && !dispatcher.HasShutdownStarted)
        {
            void CleanupUi(){DetachRenameInput();workspaceWindow?.Close();workspaceWindow=null;}
            if(dispatcher.CheckAccess())CleanupUi();else _=dispatcher.InvokeAsync(CleanupUi);
        }
        if(worker is not null)
        {
            worker.Stop(()=>{try{lateWatcher?.Dispose();recent?.Dispose();}finally{desktops.Dispose();}});
            _=worker.Completion.ContinueWith(t=>context.API.LogException(nameof(Main),"Native worker shutdown failed",t.Exception!.GetBaseException()),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        }
    }
}
