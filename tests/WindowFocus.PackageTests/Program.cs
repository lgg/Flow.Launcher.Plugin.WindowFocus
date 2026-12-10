using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.Loader;
using Flow.Launcher.Plugin;

public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--fixture")
        {
            var app=new Application();
            var window=new Window{Title=FixtureTitle,Width=320,Height=180,Left=80,Top=80,WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=true};
            window.Show();
            var second=new Window{Title=SecondFixtureTitle,Width=320,Height=180,ShowInTaskbar=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
            second.Show();
            Console.WriteLine($"{new WindowInteropHelper(window).Handle.ToInt64()} {new WindowInteropHelper(second).Handle.ToInt64()}");
            Console.Out.Flush();
            app.Run();
            return;
        }
        if(args.Length!=3)throw new ArgumentException("Expected plugin path, generated probe path, and test mode.");
        var pluginPath=Path.GetFullPath(args[0]);
        var probePath=Path.GetFullPath(args[1]);
        var mode=args[2];
        var context=new HostPluginContext(pluginPath);
        var plugin=context.LoadFromAssemblyName(new AssemblyName(Path.GetFileNameWithoutExtension(pluginPath)));
        var entry=plugin.ExportedTypes.Single(t=>t.IsClass && !t.IsAbstract && typeof(IAsyncPlugin).IsAssignableFrom(t));
        Assert(entry.FullName=="WindowFocus.Main","Package entry point uses the host plugin interface");
        var desktopType=plugin.GetType("WindowFocus.DesktopService",true)!;
        using var desktop=(IDisposable)Activator.CreateInstance(desktopType,nonPublic:true)!;
        if(mode is "safe" or "missing")
        {
            var list=desktopType.GetMethod("List")!.Invoke(desktop,null);
            Assert(list is System.Collections.IEnumerable,"Read-only desktop metadata works without initializing the private library");
            Assert(!context.Assemblies.Any(a=>a.GetName().Name=="VirtualDesktop"),"Desktop listing never loads VirtualDesktop");
            RunSearchSmoke(entry,context);
            return;
        }

        if(mode=="unbound")
        {
            context.LoadFromAssemblyName(new AssemblyName("VirtualDesktop, Version=6.9.2.0, Culture=neutral, PublicKeyToken=null"));
            bool failed=false;
            try
            {
                var unbound=AssemblyLoadContext.Default.LoadFromAssemblyPath(probePath);
                _=unbound.GetTypes().Single(t=>t.FullName=="GeneratedProbe.IGeneratedInterface").GetProperty("Desktop")!.PropertyType;
            }
            catch(Exception ex) when(ex is FileNotFoundException or FileLoadException or ReflectionTypeLoadException or TypeLoadException) { failed=true; }
            Assert(failed,"Unbound isolated dependency reproduces the reported assembly load failure");
            return;
        }

        desktopType.GetMethod("EnsureBinding",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(desktop,null);
        var library=context.Assemblies.Single(a=>a.GetName().Name=="VirtualDesktop");
        Assert(library.GetName().Version==new Version(6,9,2,0),"VirtualDesktop dependency loads from the installed plugin package");
        Assert(AssemblyLoadContext.GetLoadContext(library)==context,"VirtualDesktop uses the isolated plugin context");
        var generated=mode switch
        {
            "default"=>AssemblyLoadContext.Default.LoadFromAssemblyPath(probePath),
            "loadfile"=>Assembly.LoadFile(probePath),
            _=>throw new ArgumentException("Unknown test mode.")
        };
        var property=generated.GetTypes().Single(t=>t.FullName=="GeneratedProbe.IGeneratedInterface").GetProperty("Desktop")!;
        Assert(ReferenceEquals(property.PropertyType.Assembly,library),"Generated COM assembly resolves the identical plugin dependency across contexts: "+mode);
    }

    private const string FixtureTitle="WindowFocusPackageFixture_8D6F";
    private const string SecondFixtureTitle="WindowFocusSecondFixture_8D6F";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint GetProp(nint hwnd,string name);

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint hwnd,out NativeRect rect);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindowAsync(nint hwnd,int command);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint hwnd);
    private static bool Above(nint first,nint second)
    {
        for(int i=0;i<10000&&(second=GetWindow(second,3))!=0;i++)
            if(second==first)return true;
        return false;
    }
    private static (int Left,int Top,int Right,int Bottom) Position(nint hwnd)
    {
        Assert(GetWindowRect(hwnd,out var rect),"Read actual fixture rectangle");
        return (rect.Left,rect.Top,rect.Right,rect.Bottom);
    }
    private static void PumpUntil(Func<bool> done,string reason,Action? step=null)
    {
        if(done())return;
        var frame=new DispatcherFrame();
        var watch=Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
        timer.Tick+=(_,_)=>{step?.Invoke();if(done()||watch.Elapsed>TimeSpan.FromSeconds(15))frame.Continue=false;};
        timer.Start();
        try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        Assert(done(),reason);
    }

    private static void RunSearchSmoke(Type entry,AssemblyLoadContext context)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var testDir=Path.Combine(Path.GetTempPath(),"WindowFocus-package-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testDir);
        var psi=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
        psi.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        psi.ArgumentList.Add("--fixture");
        using var fixture=Process.Start(psi) ?? throw new InvalidOperationException("Could not launch fixture");
        try
        {
            var line=fixture.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
            var handles=(line??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(handles.Length!=2 || !long.TryParse(handles[0],out var handle) || !long.TryParse(handles[1],out var secondHandle) || handle==0 || secondHandle==0)throw new InvalidOperationException("Fixture windows failed to initialize");
            var hwnd=new nint(handle);
            var secondHwnd=new nint(secondHandle);
            Assert(entry.GetConstructor(Type.EmptyTypes) is not null,"Flow host can instantiate the public plugin entry point");
            var plugin=(IAsyncPlugin)Activator.CreateInstance(entry,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{Path.Combine(testDir,"settings.json")},null)!;
            try
            {
                var api=DispatchProxy.Create<IPublicAPI,HostApi>();
                var hostApi=(HostApi)(object)api;
                plugin.InitAsync(new PluginInitContext(new PluginMetadata(),api)).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                List<Result> RunQuery(string query,bool requery=false,string keyword="wf")
                {
                    var q=new Query{ActionKeyword=keyword,SearchTerms=query.Split(' ',StringSplitOptions.RemoveEmptyEntries)};
                    typeof(Query).GetProperty(nameof(Query.IsReQuery))!.SetValue(q,requery);
                    typeof(Query).GetProperty(nameof(Query.Search))!.SetValue(q,query);
                    return plugin.QueryAsync(q,CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                }
                var recent=entry.GetField("recent",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                var worker=entry.GetField("worker",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                var record=recent.GetType().GetMethod("Record",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var workerRun=worker.GetType().GetMethod("RunAsync",new[]{typeof(Action),typeof(CancellationToken)})!;
                var replay=(Task)workerRun.Invoke(worker,new object[]{(Action)(()=>record.Invoke(recent,new object[]{hwnd})),CancellationToken.None})!;
                replay.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                var all=RunQuery("");
                Assert(all.Any(r=>r.Title=="Name or rename a window"),"Bare wf exposes a direct naming command");
                var normal=RunQuery(FixtureTitle).Single(r=>r.Title==FixtureTitle);
                Assert(normal.SubTitle.Contains("Right-click / Ctrl+O: rename"),"Normal search explains the rename shortcut");
                var menu=((IContextMenu)plugin).LoadContextMenus(normal);
                Assert(menu.First().Title=="Name / rename window","Rename is the first context action even on an unmarked window");
                var renameResults=RunQuery("rename "+FixtureTitle);
                var rename=renameResults.Single(r=>r.Title=="Rename: "+FixtureTitle);
                Assert(rename.Score==Result.MaxScore && rename.SubTitle.StartsWith("Last active on this monitor"),"Recorded focused window receives the highest rename priority");
                Assert(!rename.AddSelectedCount,"Rename results do not accumulate Flow selection-count boosts");
                var excluded=RunQuery("rename "+FixtureTitle+" no_such_window_8D6F");
                Assert(!excluded.Any(r=>r.Title=="Rename: "+FixtureTitle),"Focus priority never bypasses search filters");
                Assert(rename.SubTitle.Contains("Enter to rename") && rename.AsyncAction is not null,"Direct rename results invoke the naming workflow");
                Assert(GetProp(hwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")==0,"Search and context menus leave foreign windows unmodified");
                Assert(!context.Assemblies.Any(a=>a.GetName().Name=="VirtualDesktop"),"Real plugin search does not load the private desktop library");
                var queryBox=new TextBox{Name="QueryTextBox"};
                var hostWindow=new Window{Title="Package host",Width=440,Height=140,Content=queryBox};
                NameScope.SetNameScope(hostWindow,new NameScope());
                hostWindow.RegisterName("QueryTextBox",queryBox);
                app.MainWindow=hostWindow;
                hostWindow.Show();
                hostApi.QueryBox=queryBox;
                void DrainVisibility() => hostWindow.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                List<Result>? refreshed=null;
                hostApi.OnReQuery=()=>{
                    string text=queryBox.Text.TrimStart();
                    refreshed=text.StartsWith("wf ",StringComparison.OrdinalIgnoreCase)
                        ?RunQuery(text[3..],true)
                        :text.Equals("wf",StringComparison.OrdinalIgnoreCase)?RunQuery("",true):new List<Result>();
                };
                void RecordFocus(nint target)
                {
                    ((Task)workerRun.Invoke(worker,new object[]{(Action)(()=>record.Invoke(recent,new object[]{target})),CancellationToken.None})!).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                }
                bool Execute(Result result,Action? onTick=null)
                {
                    var action=result.ExecuteAsync(new ActionContext()).AsTask();
                    var frame=new DispatcherFrame();
                    var watch=Stopwatch.StartNew();
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
                    timer.Tick+=(_,_)=>{
                        if(watch.Elapsed>TimeSpan.FromSeconds(15))
                        {
                            foreach(var w in app.Windows.OfType<Window>().Where(w=>w!=hostWindow).ToArray())w.Close();
                            frame.Continue=false;
                            return;
                        }
                        onTick?.Invoke();
                        if(action.IsCompleted)frame.Continue=false;
                    };
                    if(!action.IsCompleted)
                    {
                        timer.Start();
                        Dispatcher.PushFrame(frame);
                        timer.Stop();
                    }
                    if(!action.IsCompleted)throw new TimeoutException("Plugin action did not complete");
                    return action.GetAwaiter().GetResult();
                }
                Assert(!Execute(rename) && queryBox.Text.StartsWith("wf edit name"),"Default rename opens an inline query");
                Assert(!app.Windows.OfType<Window>().Any(w=>w.Title=="Name this window"),"Inline rename opens no additional editor");
                queryBox.Text="wf edit name Initial draft";
                var oldSave=RunQuery("edit name Initial draft").Single(r=>r.Title=="Save name: Initial draft");
                Assert(!File.Exists(Path.Combine(testDir,"settings.json")),"Typing a draft never persists a name");
                queryBox.Text="wf edit name Package Test Alias";
                queryBox.Text="";
                var resume=RunQuery("rename").First();
                Assert(resume.Title.StartsWith("Resume rename:"),"Pending draft is the first rename result");
                Assert(!Execute(oldSave),"Outdated Save result cannot commit a newer draft");
                Assert(!File.Exists(Path.Combine(testDir,"settings.json")),"Stale confirmation writes nothing");
                Assert(!Execute(resume) && queryBox.Text=="wf edit name Package Test Alias","Resume restores the last text even before its query ran");
                var editGroup=RunQuery("edit name Package Test Alias").Single(r=>r.Title=="Edit group (optional)");
                Assert(!Execute(editGroup) && queryBox.Text.StartsWith("wf edit group"),"Group can be edited in Flow without a dialog");
                queryBox.Text="wf edit group Package Test Group";
                var save=RunQuery("edit group Package Test Group").Single(r=>r.Title=="Save name: Package Test Alias");
                Assert(Execute(save),"Explicit save confirms the name and closes the launcher");
                Assert(queryBox.Text=="wf rename","Save leaves the rename command ready for the next window");
                hostApi.SetVisible(false);
                RecordFocus(secondHwnd);
                int beforeReopen=hostApi.RequeryCount;
                hostApi.SetVisible(true);
                DrainVisibility();
                Assert(hostApi.RequeryCount==beforeReopen+1 && hostApi.LastReselect,"Reopening the unchanged rename command requests exactly one refresh and first-result selection");
                Assert(refreshed?.FirstOrDefault()?.Title=="Rename: "+SecondFixtureTitle,"Reopening prioritizes the newly focused second window without editing the query");
                Assert(queryBox.Text=="wf rename","Refresh leaves the saved command unchanged");
                Assert(!Execute(rename) && queryBox.Text=="wf rename","A stale result from the preceding opening cannot rename the old window");
                hostApi.SetVisible(false);
                hostApi.SetVisible(true);
                hostApi.SetVisible(false);
                DrainVisibility();
                Assert(hostApi.RequeryCount==beforeReopen+1,"An opening canceled by an immediate hide cannot refresh hidden results");
                queryBox.Text="wf chrome";
                hostApi.SetVisible(true);
                DrainVisibility();
                Assert(hostApi.RequeryCount==beforeReopen+1,"Opening a normal window search does not trigger a rename refresh");
                Assert(RunQuery("Package Test Alias").Any(r=>r.Title=="Package Test Alias"),"Saved inline alias is searchable immediately");
                Assert(RunQuery("group:Package").Any(r=>r.Title=="Package Test Alias"),"Saved inline group is searchable");
                Assert(File.Exists(Path.Combine(testDir,"settings.json")),"Inline confirmation persists settings");
                Assert(GetProp(hwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")!=0,"Explicit naming binds the window identity");
                var repeated=RunQuery("rename Package Test Alias").Single(r=>r.Title=="Rename: Package Test Alias");
                Assert(!Execute(repeated) && queryBox.Text=="wf edit name Package Test Alias","Existing alias is prefilled inline");
                Assert(queryBox.SelectedText=="Package Test Alias","Existing inline alias is selected without removing the command prefix");
                queryBox.Text="wf edit name Discard me";
                int beforeDraft=hostApi.RequeryCount;
                hostApi.SetVisible(false);
                hostApi.SetVisible(true);
                DrainVisibility();
                Assert(hostApi.RequeryCount==beforeDraft && queryBox.Text=="wf edit name Discard me","Reopening the inline editor leaves the unsaved draft untouched");
                var cancel=RunQuery("edit name Discard me").Single(r=>r.Title=="Cancel rename");
                Assert(!Execute(cancel) && RunQuery("Package Test Alias").Any(r=>r.Title=="Package Test Alias"),"Cancel leaves saved alias unchanged");
                Assert(!RunQuery("rename").Any(r=>r.Title.StartsWith("Resume rename:")),"Cancel clears pending session");
                var profileStore=entry.GetField("profiles",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                var setDialog=profileStore.GetType().GetMethod("SetDialogEditor")!;
                ((Task)workerRun.Invoke(worker,new object[]{(Action)(()=>setDialog.Invoke(profileStore,new object[]{true})),CancellationToken.None})!).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                foreach(bool dark in new[]{false,true})
                {
                    hostApi.Dark=dark;
                    bool inspected=false;
                    var dialogResult=RunQuery("rename Package Test Alias").Single(r=>r.Title=="Rename: Package Test Alias");
                    Assert(!Execute(dialogResult,()=>{
                        var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Name this window");
                        if(dialog is null || inspected)return;
                        var fields=Descendants(dialog).OfType<TextBox>().ToArray();
                        var buttons=Descendants(dialog).OfType<Button>().ToArray();
                        if(fields.Length!=2 || buttons.Length!=2 || fields[0].ActualHeight<=0 || buttons.Any(x=>x.ActualHeight<=0))return;
                        if(fields[0].SelectionLength!=fields[0].Text.Length)return;
                        var bg=((SolidColorBrush)dialog.Background).Color;
                        var fg=((SolidColorBrush)fields[0].Foreground).Color;
                        var field=((SolidColorBrush)fields[0].Background).Color;
                        Assert(SystemParameters.HighContrast || (dark?bg.R<80 && fg.R>180 && field.R<100:bg.R>220 && fg.R<80 && field.R>200),"Dialog background, input and foreground match "+(dark?"dark":"light")+" theme");
                        Assert(fields[0].Text=="Package Test Alias","Dialog preloads existing alias");
                        inspected=true;
                        dialog.DialogResult=false;
                    }) && inspected,"Optional themed dialog is visible, editable and cancelable");
                }
                Assert(RunQuery("Package Test Alias").Any(r=>r.Title=="Package Test Alias"),"Canceling themed dialogs preserves the name");
                Assert(hostApi.Errors.IsEmpty,"Inline and dialog actions complete without logged plugin exceptions");

                // The extracted package must operate on real foreign HWNDs without an extra private desktop dependency.
                foreach(var command in new[]{"workspace","windows","inbox","unnamed","ignored","capture","undo","stack next","stack prev","layouts","layout missing"})
                    Assert(RunQuery(command).Count>0,"Discoverable Workspace command: "+command);
                Assert(RunQuery("",keyword:"custom").Any(r=>r.Title=="Open Window Workspace"&&r.SubTitle.Contains("custom workspace")),"Workspace respects remapped keyword");
                var watcher=entry.GetField("lateWatcher",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                Assert((int)watcher.GetType().GetProperty("HookCount")!.GetValue(watcher)! == 0,"Manual policy installs no additional hooks");
                var before=Position(hwnd);var secondBefore=Position(secondHwnd);
                // Reproduce a host with conflicting implicit styles instead of testing only a clean WPF application.
                var hostileTypes=new[]{typeof(ListBox),typeof(ListBoxItem),typeof(ComboBox),typeof(ComboBoxItem),typeof(ToggleButton),typeof(ScrollViewer),typeof(ScrollBar),typeof(ContextMenu),typeof(MenuItem)};
                foreach(var type in hostileTypes)
                {
                    var hostile=new Style(type);
                    hostile.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.White));
                    hostile.Setters.Add(new Setter(Control.ForegroundProperty,Brushes.White));
                    var template=new ControlTemplate(type){VisualTree=new FrameworkElementFactory(typeof(Border))};
                    hostile.Setters.Add(new Setter(Control.TemplateProperty,template));
                    app.Resources[type]=hostile;
                }
                Window Workspace()=>app.Windows.OfType<Window>().Single(w=>w.Title=="Window Focus — Workspace");
                Assert(Execute(RunQuery("workspace").Single()),"Open native Workspace");
                var editor=Workspace();
                static Button? VisibleButton(Window w,string text)=>Descendants(w).OfType<Button>().FirstOrDefault(b=>b.IsVisible&&Equals(b.Content,text));
                static bool MapVisible(Window w)=>Descendants(w).OfType<ScrollViewer>().Any(v=>v.IsVisible&&AutomationProperties.GetName(v)=="Monitor map");
                static ListBox Inventory(Window w)=>Descendants(w).OfType<ListBox>().Single(v=>v.IsVisible&&AutomationProperties.GetName(v).StartsWith("Window inventory",StringComparison.Ordinal));
                static bool RowNamed(ListBoxItem row,string name)=>Descendants(row).OfType<TextBlock>().Any(x=>x.Text==name);
                static ListBoxItem FindRow(Window w,string name)=>Inventory(w).Items.OfType<ListBoxItem>().Single(row=>RowNamed(row,name));
                static MenuItem ActionFor(ListBoxItem row,string title)=>row.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,title));
                Assert(MapVisible(editor)&&VisibleButton(editor,"Advanced settings") is null&&VisibleButton(editor,"Apply layout") is null&&VisibleButton(editor,"New") is {IsEnabled:true},"Empty workspace shows onboarding and creation actions without irrelevant controls");
                VerifyWorkspaceControls(editor,true);
                CaptureWorkspacePreview(editor,"01-start-dark");
                foreach(var view in new[]{"windows","inbox","unnamed","ignored"})
                {
                    Assert(Execute(RunQuery(view).Single()),"Open view: "+view);
                    Assert(ReferenceEquals(editor,Workspace()),"Workspace reuses one window");
                    Assert(!MapVisible(editor)&&VisibleButton(editor,"Apply layout") is null,"Management view hides unrelated layout controls: "+view);
                    VerifyWorkspaceControls(editor,true);
                    if(view=="windows")
                    {
                        VerifyInventoryScroll(Inventory(editor));
                        var row=FindRow(editor,"Package Test Alias");
                        Assert(Descendants(row).OfType<TextBlock>().Any(x=>x.Text=="Package Test Group"),"Named inventory row displays its group on a separate line");
                        var contextMenu=row.ContextMenu;
                        Assert(ActionFor(row,"Rename").IsEnabled&&ActionFor(row,"Focus window").IsEnabled&&ActionFor(row,"Ignore this window").IsEnabled,"Right-click menu exposes actions for the exact eligible row");
                        contextMenu.PlacementTarget=row;contextMenu.IsOpen=true;
                        PumpUntil(()=>contextMenu.IsOpen&&contextMenu.ActualWidth>0,"Context menu opens in conflicting host");
                        Assert(SystemParameters.HighContrast||contextMenu.Background is SolidColorBrush menuBg&&menuBg.Color.R<100,"Context popup uses a dark surface");
                        Assert(ActionFor(row,"Rename").Template is not null&&ActionFor(row,"Rename").Template.FindName("MenuChrome",ActionFor(row,"Rename")) is Border,"Context popup has its own rendered item template");
                        contextMenu.IsOpen=false;
                        CaptureWorkspacePreview(editor,"02-windows-dark");
                    }
                    if(view=="inbox"){VerifyInventoryScroll(Inventory(editor));CaptureWorkspacePreview(editor,"03-inbox-dark");}
                    if(view=="ignored"){VerifyInventoryScroll(Inventory(editor));CaptureWorkspacePreview(editor,"04-ignored-dark");}
                }
                Assert(GetProp(secondHwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")==0,"Workspace browsing does not mark unnamed foreign windows");
                Assert(Execute(RunQuery("windows").Single()),"Open Windows for quick ignore test");
                var unmarkedRow=FindRow(editor,SecondFixtureTitle);
                var rawRow=unmarkedRow.Tag;
                var rawLive=rawRow.GetType().GetProperty("Live")!.GetValue(rawRow)!;
                var restrictedLive=rawLive.GetType().GetMethod("<Clone>$")!.Invoke(rawLive,null)!;
                restrictedLive.GetType().GetProperty("Restricted")!.SetValue(restrictedLive,true);
                var restrictedRow=Activator.CreateInstance(rawRow.GetType(),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object?[]{restrictedLive,null,SecondFixtureTitle,"Read-only"},null)!;
                var restrictedMenu=(ContextMenu)editor.GetType().GetMethod("WindowMenu",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(editor,new[]{restrictedRow})!;
                Assert(restrictedMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Rename")).IsEnabled&&restrictedMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Ignore this window")).IsEnabled&&!restrictedMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Focus window")).IsEnabled,"Read-only row enables local metadata actions but not native focus");
                var localService=entry.GetField("workspace",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                void LocalName(string alias,string group)
                {
                    var method=localService.GetType().GetMethod("NameLocal")!;
                    ((Task)workerRun.Invoke(worker,new object[]{(Action)(()=>method.Invoke(localService,new object[]{rawLive,alias,group})),CancellationToken.None})!).GetAwaiter().GetResult();
                }
                LocalName("Local VPN alias","Network");
                Assert(RunQuery("Local VPN alias",true).Any(r=>r.Title=="Local VPN alias"),"Unmarked real window gets a searchable local alias without binding");
                Assert(GetProp(secondHwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")==0,"Local naming never writes a marker to the real HWND");
                Assert(Execute(RunQuery("windows").Single()),"Refresh local metadata in Workspace");
                var localRow=FindRow(editor,"Local VPN alias");
                ActionFor(localRow,"Ignore this window").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().All(row=>!RowNamed(row,"Local VPN alias")),"Ignore unmarked real window without binding");
                Assert(!RunQuery("Local VPN alias",true).Any(r=>r.Title=="Local VPN alias")&&GetProp(secondHwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")==0,"Unmarked ignore excludes Flow search without writing a marker");
                var localShow=Descendants(editor).OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Show");
                localShow.SelectedItem="Ignored";
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().Any(row=>RowNamed(row,"Local VPN alias")),"Ignored filter contains locally excluded unmarked window");
                ActionFor(FindRow(editor,"Local VPN alias"),"Restore window").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().All(row=>!RowNamed(row,"Local VPN alias")),"Restore locally excluded unmarked window");
                Assert(RunQuery("Local VPN alias",true).Any(r=>r.Title=="Local VPN alias")&&GetProp(secondHwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")==0,"Local restore retains alias without writing a marker");
                LocalName("","");
                Assert(Execute(RunQuery("windows").Single()),"Return to normal inventory after local metadata test");
                var namedRow=FindRow(editor,"Package Test Alias");
                ActionFor(namedRow,"Ignore this window").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().All(row=>!RowNamed(row,"Package Test Alias")),"Quick ignore removes the named live window without an unavailable duplicate");
                Assert(!RunQuery("Package Test Alias",true).Any(r=>r.Title=="Package Test Alias"),"Quick ignore excludes the same window from Flow search");
                var show=Descendants(editor).OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Show");
                show.SelectedItem="Ignored";
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().Any(row=>RowNamed(row,"Package Test Alias")),"Ignored filter displays the exact excluded window");
                var ignoredRow=FindRow(editor,"Package Test Alias");
                ActionFor(ignoredRow,"Restore window").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PumpUntil(()=>Inventory(editor).IsEnabled&&Inventory(editor).Items.OfType<ListBoxItem>().All(row=>!RowNamed(row,"Package Test Alias")),"Restore action removes the matching exact-window ignore rule");
                Assert(RunQuery("Package Test Alias",true).Any(r=>r.Title=="Package Test Alias"),"Restored window is searchable again");
                Assert(Position(hwnd)==before&&Position(secondHwnd)==secondBefore,"Quick ignore and restore do not move real windows");
                bool captured=false;
                Assert(Execute(RunQuery("capture").Single(),()=>{
                    var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Capture current named windows");
                    if(dialog is null||captured)return;
                    var field=Descendants(dialog).OfType<TextBox>().SingleOrDefault();
                    if(field is null||field.ActualHeight<=0)return;
                    field.Text="Package fixture layout";captured=true;dialog.DialogResult=true;
                })&&captured,"Capture creates a real editable draft");
                var settings=Path.Combine(testDir,"settings.json");
                bool HasDraft()
                {
                    using var json=JsonDocument.Parse(File.ReadAllText(settings));
                    return json.RootElement.GetProperty("Workspace").GetProperty("Draft").ValueKind==JsonValueKind.Object;
                }
                Assert(HasDraft(),"Draft persisted in settings");
                Assert(Position(hwnd)==before&&Position(secondHwnd)==secondBefore,"Capture and browsing never move real windows");
                editor.Close();
                Assert(Execute(RunQuery("workspace").Single())&& !ReferenceEquals(editor,Workspace()),"Closed editor reopens with a fresh instance");
                var restoredPicker=Descendants(Workspace()).OfType<ComboBox>().Single(x=>x.IsVisible&&AutomationProperties.GetName(x)=="Current layout");
                Assert(HasDraft()&&restoredPicker.SelectedItem is { } restored&&Equals(restored.GetType().GetProperty("Name")?.GetValue(restored),"Package fixture layout"),"Persisted draft is restored and selected in the editor");
                editor=Workspace();
                Assert(MapVisible(editor)&&VisibleButton(editor,"Save preset") is {IsEnabled:true}&&VisibleButton(editor,"Apply layout") is null,"Draft offers Save instead of unsafe Apply");
                Assert(VisibleButton(editor,"Advanced settings") is not null&&!Descendants(editor).OfType<ComboBox>().Any(c=>c.IsVisible&&AutomationProperties.GetName(c)=="Outside windows"),"Advanced layout settings are collapsed by default");
                var monitorCanvas=(Canvas)Descendants(editor).OfType<ScrollViewer>().Single(v=>v.IsVisible&&AutomationProperties.GetName(v)=="Monitor map").Content;
                var displayCards=monitorCanvas.Children.OfType<Border>().Select(b=>b.Child).OfType<Canvas>().ToArray();
                Assert(displayCards.Length>0&&displayCards.All(card=>{
                    var header=card.Children.OfType<TextBlock>().First();
                    return card.Children.OfType<Grid>().All(zone=>Canvas.GetTop(zone)>=header.Height);
                }),"Display headers occupy their own row above all editable zones");
                var zoneButton=Descendants(editor).OfType<Button>().First(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("Zone ",StringComparison.Ordinal));
                zoneButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));editor.UpdateLayout();
                Assert(VisibleButton(editor,"Assign selected window") is not null&&VisibleButton(editor,"Zone geometry") is not null&&VisibleButton(editor,"Coordinates / size (%)") is null,"Selecting a zone exposes assignment and keeps advanced geometry collapsed");
                VerifyWorkspaceControls(editor,true);
                var tileLabel=Descendants(editor).OfType<TextBlock>().FirstOrDefault(t=>t.Text=="Package Test Alias"&&t.TextAlignment==TextAlignment.Center);
                Assert(tileLabel is not null&&tileLabel.TextWrapping==TextWrapping.Wrap,"Map window title is centered and supports wrapping");
                var tileFactory=editor.GetType().GetMethod("TileContent",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var groupTile=(FrameworkElement)tileFactory.Invoke(editor,new object?[]{"Long window title","Package Test Group",null,180d,100d})!;
                Assert(Descendants(groupTile).OfType<TextBlock>().Any(x=>x.Text=="Package Test Group"&&x.TextAlignment==TextAlignment.Center),"Map tile displays its group as a separate centered caption");
                CaptureWorkspacePreview(editor,"05-editor-draft-dark");
                Assert(Position(hwnd)==before&&Position(secondHwnd)==secondBefore,"Map selection and browsing do not move real windows");
                var savePreset=Descendants(editor).OfType<Button>().Single(b=>Equals(b.Content,"Save preset"));
                savePreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(()=>!HasDraft()&&VisibleButton(editor,"Apply layout") is {IsEnabled:true},"Save finishes and makes Apply the primary action");
                Assert(VisibleButton(editor,"Save preset") is null,"Saved layout no longer shows redundant Save");
                var presetsTab=VisibleButton(editor,"Presets")??throw new InvalidOperationException("Missing preset navigation");
                presetsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(()=>!MapVisible(editor)&&VisibleButton(editor,"Open in editor") is {IsEnabled:true},"Preset library has a separate management view");
                CaptureWorkspacePreview(editor,"06-presets-dark");
                hostApi.Dark=false;
                editor.GetType().GetMethod("UpdateTheme",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(editor,null);
                editor.UpdateLayout();
                VerifyWorkspaceControls(editor,false);
                CaptureWorkspacePreview(editor,"07-presets-light");
                var openLayout=VisibleButton(editor,"Open in editor")??throw new InvalidOperationException("Missing editor action");
                openLayout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(()=>MapVisible(editor)&&VisibleButton(editor,"Apply layout") is {IsEnabled:true},"Opening a saved layout restores the editor without applying it");
                VerifyWorkspaceControls(editor,false);
                editor.Width=800;editor.Height=600;editor.UpdateLayout();
                Assert(MapVisible(editor)&&VisibleButton(editor,"Apply layout") is {IsEnabled:true},"Compact editor retains essential actions and map");
                CaptureWorkspacePreview(editor,"08-editor-light-compact");
                foreach(var section in new[]{"windows","inbox","ignored"})
                {
                    Assert(Execute(RunQuery(section).Single()),"Open light management section: "+section);
                    VerifyWorkspaceControls(editor,false);
                    VerifyInventoryScroll(Inventory(editor));
                    CaptureWorkspacePreview(editor,"09-"+section+"-light");
                }
                foreach(var type in hostileTypes)app.Resources.Remove(type);
                Assert(Position(hwnd)==before&&Position(secondHwnd)==secondBefore,"Save persists layout without moving a real window");
                var quick=RunQuery("layout \"Package fixture layout\"").Single(r=>r.Title.StartsWith("Apply: Package fixture layout",StringComparison.Ordinal));
                Assert(quick.ContextData is not null&&quick.AsyncAction is not null&& !string.IsNullOrEmpty(quick.RecordKey),"Quick Apply exposes a durable preset result");
                Assert(((IContextMenu)plugin).LoadContextMenus(quick).Any(x=>x.Title=="Open preset in Workspace"),"Preset supports explicit non-applying context action");
                Workspace().Close();
                // This gate requires a real current desktop; an unknown desktop must never
                // be treated as eligible merely to make a native integration test pass.
                using(var json=JsonDocument.Parse(File.ReadAllText(settings)))
                {
                    var ws=json.RootElement.GetProperty("Workspace");
                    var saved=ws.GetProperty("Presets").EnumerateArray().Single(p=>p.GetProperty("Name").GetString()=="Package fixture layout");
                    Assert(saved.GetProperty("Layouts").EnumerateArray().SelectMany(m=>m.GetProperty("Zones").EnumerateArray()).Any(z=>z.GetProperty("Stack").GetArrayLength()>0),"Captured named real fixture has an assigned zone");
                }
                int dx=before.Right-before.Left,dy=before.Bottom-before.Top;
                Assert(SetWindowPos(hwnd,0,before.Left+36,before.Top+24,dx,dy,0x0010|0x0004),"Move real fixture before explicit Apply");
                PumpUntil(()=>Position(hwnd)!=before,"Fixture move became visible");
                var displaced=Position(hwnd);
                bool appliedDialog=false;
                Assert(Execute(quick,()=>{
                    var report=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title is "Layout applied" or "Layout partially applied");
                    if(report is null||appliedDialog)return;
                    appliedDialog=true;report.DialogResult=true;
                })&&appliedDialog,"Quick Apply completes and reports its outcome");
                var after=Position(hwnd);
                Assert(Math.Abs(after.Left-before.Left)<=8&&Math.Abs(after.Top-before.Top)<=8,"Explicit Apply restores captured fixture location");
                Assert(Position(secondHwnd)==secondBefore,"Unassigned fixture remains untouched by default");
                bool undoDialog=false;
                Assert(Execute(RunQuery("undo").Single(),()=>{
                    var report=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Undo last layout");
                    if(report is null||undoDialog)return;
                    undoDialog=true;report.DialogResult=true;
                })&&undoDialog,"Undo restores the verified snapshot");
                after=Position(hwnd);
                Assert(Math.Abs(after.Left-displaced.Left)<=8&&Math.Abs(after.Top-displaced.Top)<=8,"Undo restores pre-Apply fixture location");
                Assert(!app.Windows.OfType<Window>().Any(w=>w.Title=="Window Focus — Workspace"),"Workspace closes and detaches its view");
                // Exercise service entry points on the same STA worker used by the installed plugin.
                var service=entry.GetField("workspace",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(plugin)!;
                object? NativeCall(Func<object?> call)
                {
                    object? value=null;
                    var task=(Task)workerRun.Invoke(worker,new object[]{(Action)(()=>value=call()),CancellationToken.None})!;
                    task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                    return value;
                }
                object? Call(string method,params object?[] values)=>NativeCall(()=>service.GetType().GetMethods().Single(m=>m.Name==method&&m.GetParameters().Length==values.Length).Invoke(service,values));
                static object Property(object target,string name)=>target.GetType().GetProperty(name)!.GetValue(target)!;
                static IEnumerable<object> Items(object target,string name)=>((System.Collections.IEnumerable)Property(target,name)).Cast<object>();
                object FindLive(nint target)
                {
                    var current=Call("Read")!;
                    return Items(current,"Windows").Single(w=>(nint)Property(Property(w,"Key"),"Handle")==target);
                }
                var state=Call("State")!;
                var durable=Items(state,"Profiles").Single(p=>(string)Property(Property(p,"Details"),"Alias")=="Package Test Alias");
                var profileId=(Guid)Property(durable,"Id");
                var preset=Items(state,"Presets").Single(p=>(string)Property(p,"Name")=="Package fixture layout");
                var presetId=(Guid)Property(preset,"Id");var revision=(long)Property(preset,"Revision");
                Call("Bind",profileId,FindLive(secondHwnd));
                Assert(GetProp(secondHwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")!=0,"Explicit rebind marks the chosen real window");
                var rebound=RunQuery("Package Test Alias",true).Single(r=>r.Title=="Package Test Alias");
                Assert(rebound.RecordKey?.StartsWith(secondHwnd.ToInt64().ToString("X")+":",StringComparison.Ordinal)==true,"Rebind moves the alias to the exact selected HWND, not the former one");
                var ignoreType=entry.Assembly.GetType("WindowFocus.IgnoreKind",true)!;
                Call("Ignore",FindLive(secondHwnd),Enum.Parse(ignoreType,"LiveWindow"),null);
                Assert(!RunQuery("Package Test Alias",true).Any(r=>r.Title=="Package Test Alias"),"Ignored bound window disappears from normal search");
                var preview=Call("Preview",presetId,revision)!;
                Assert(!Items(preview,"Placements").Any()&&Items(preview,"Skipped").Any(x=>(string)Property(x,"Reason")=="Ignored"),"Same ignore rule excludes Apply without deleting its assignment");
                var rule=Items(Call("State")!,"IgnoreRules").Single();
                Call("RemoveRule",(Guid)Property(rule,"Id"));
                Assert(RunQuery("Package Test Alias",true).Any(r=>r.Title=="Package Test Alias"),"Removing ignore rule restores eligibility");
                var portable=Path.Combine(testDir,"layout.json");
                Call("Export",presetId,revision,portable);
                using(var json=JsonDocument.Parse(File.ReadAllText(portable)))
                    Assert(json.RootElement.GetProperty("Profiles").EnumerateArray().All(p=>p.GetProperty("Binding").ValueKind==JsonValueKind.Null&&p.GetProperty("Application").ValueKind==JsonValueKind.Null),"Portable preset excludes live identifiers and executable paths");
                var geometryBefore=Position(hwnd);var geometrySecond=Position(secondHwnd);
                int profileCount=Items(Call("State")!,"Profiles").Count();
                var portableJson=JsonNode.Parse(File.ReadAllText(portable))!.AsObject();
                var extraProfile=Guid.NewGuid();
                portableJson["Profiles"]!.AsArray().Add(new JsonObject{["Id"]=extraProfile.ToString(),["Details"]=new JsonObject{["Alias"]="Unassigned import",["Group"]="",["Favorite"]=false}});
                File.WriteAllText(portable,portableJson.ToJsonString());
                var imported=Call("Import",portable)!;
                Assert(Items(Call("State")!,"Profiles").Count()==profileCount,"Portable import cannot create unrelated unassigned profiles");
                Assert(Position(hwnd)==geometryBefore&&Position(secondHwnd)==geometrySecond,"Import is draft-only and does not move windows");
                var firstProfile=(Guid)Call("Name",FindLive(hwnd),"Stack fixture","Test")!;
                var zone=Items(imported,"Layouts").SelectMany(m=>Items(m,"Zones")).Single(z=>Items(z,"Stack").Cast<Guid>().Contains(profileId));
                var zoneId=(Guid)Property(zone,"Id");
                var geometry=entry.Assembly.GetType("WindowFocus.WorkspaceGeometry",true)!;
                var edited=geometry.GetMethod("Assign")!.Invoke(null,new object?[]{imported,firstProfile,(Guid?)zoneId})!;
                Call("Draft",edited,0L,null);
                var savedStack=Call("Save",Property(Call("State")!,"Draft"))!;
                Assert(Position(hwnd)==geometryBefore&&Position(secondHwnd)==geometrySecond,"Assign and Save do not alter real geometry");
                Call("RenameProfile",profileId,"Rebound shared profile","Test");
                Assert(RunQuery("Rebound shared profile",true).Single(r=>r.Title=="Rebound shared profile").RecordKey?.StartsWith(secondHwnd.ToInt64().ToString("X")+":",StringComparison.Ordinal)==true,"Shared profile rename preserves live identity");
                var savedState=Call("State")!;
                Assert(Items(savedState,"Presets").Count(p=>Items(p,"Layouts").SelectMany(m=>Items(m,"Zones")).Any(z=>Items(z,"Stack").Cast<Guid>().Contains(profileId)))==2,"Both presets reference one durable profile");
                var stackPresetId=(Guid)Property(savedStack,"Id");var stackRevision=(long)Property(savedStack,"Revision");
                var stackReport=Call("Apply",stackPresetId,stackRevision,CancellationToken.None)!;
                Assert((bool)Property(stackReport,"Complete"),"Apply real two-member stack succeeds");
                var firstRect=Position(hwnd);var secondRect=Position(secondHwnd);
                Assert(Math.Abs(firstRect.Left-secondRect.Left)<=8&&Math.Abs(firstRect.Top-secondRect.Top)<=8,"Real stack members share one target rectangle");
                Assert(Above(hwnd,secondHwnd),"Saved active stack member is above the inactive member");
                var firstBinding=(string)Property(Property(FindLive(hwnd),"Key"),"RecordKey");
                var stackBindings=new[]{firstBinding,(string)Property(Property(FindLive(secondHwnd),"Key"),"RecordKey")};
                Assert(SetWindowPos(secondHwnd,0,secondRect.Left+36,secondRect.Top+24,0,0,0x15),"Displace only one already placed member without reordering");
                PumpUntil(()=>Position(secondHwnd)!=secondRect,"Only second member requires geometry recovery");
                var repairApply=Call("Apply",stackPresetId,stackRevision,CancellationToken.None)!;
                Assert((bool)Property(repairApply,"Complete")&&Position(hwnd)==firstRect,"Apply repairs displaced member without changing other member geometry");
                var repairEntries=Items(Property(Call("State")!,"Undo"),"Windows").ToArray();
                Assert(stackBindings.All(key=>repairEntries.Count(x=>(string)Property(x,"Binding")==key)==1),"Apply retains full original stack baseline even when one member is unchanged");
                var repeatedApply=Call("Apply",stackPresetId,stackRevision,CancellationToken.None)!;
                Assert((bool)Property(repeatedApply,"Complete"),"Reapplying already placed stack succeeds");
                var beforeSwitchUndo=Property(Call("State")!,"Undo");
                var beforeSwitchEntries=beforeSwitchUndo is null?Array.Empty<object>():Items(beforeSwitchUndo,"Windows").ToArray();
                Call("Stack",1,null,(Guid?)zoneId);
                var afterSwitchUndo=Property(Call("State")!,"Undo");
                var afterSwitchEntries=Items(afterSwitchUndo,"Windows").ToArray();
                Assert(stackBindings.All(key=>afterSwitchEntries.Count(x=>(string)Property(x,"Binding")==key)==1),"Stack navigation journals both real members even after an already placed Apply");
                Assert(beforeSwitchEntries.All(old=>afterSwitchEntries.Any(current=>Equals(current,old))),"Stack navigation preserves existing original snapshots");
                if(beforeSwitchUndo is not null)Assert(Equals(Property(beforeSwitchUndo,"Created"),Property(afterSwitchUndo,"Created")),"Stack navigation keeps original Undo expiry");
                Assert(Above(secondHwnd,hwnd),"Stack navigation raises selected member without moving either rectangle");
                Assert(Position(hwnd)==firstRect&&Position(secondHwnd)==secondRect,"Stack navigation leaves real geometry unchanged");
                Call("Stack",1,Property(FindLive(hwnd),"Key"),null);
                Assert(Above(hwnd,secondHwnd),"Repeated Flow stack navigation advances from the actual front member");
                Assert(SetWindowPos(secondHwnd,0,0,0,0,0,0x13),"Fixture changes stack z-order without moving");
                Assert(Above(secondHwnd,hwnd),"External z-order change is visible");
                Call("Stack",1,Property(FindLive(hwnd),"Key"),null);
                Assert(Above(hwnd,secondHwnd),"Stack navigation follows external z-order changes rather than stale session selection");
                Call("Ignore",FindLive(secondHwnd),Enum.Parse(ignoreType,"LiveWindow"),null);
                Call("Ignore",FindLive(hwnd),Enum.Parse(ignoreType,"LiveWindow"),null);
                var skippedApply=Call("Apply",stackPresetId,stackRevision,CancellationToken.None)!;
                Assert(!(bool)Property(skippedApply,"Complete")&&!Items(skippedApply,"Results").Any(x=>(string)Property(x,"Status")=="Applied"),"Apply with all members ignored reports skipped placements");
                Assert(Property(Call("State")!,"Undo") is null,"New skipped Apply cannot retain a previous layout's Undo");

                var latePreset=Items(Call("State")!,"Presets").Single(p=>(Guid)Property(p,"Id")==stackPresetId);
                var lateProperty=latePreset.GetType().GetProperty("Late")!;
                lateProperty.SetValue(latePreset,Enum.Parse(lateProperty.PropertyType,"Confirm"));
                Call("Draft",latePreset,stackRevision,null);
                var lateSaved=Call("Save",Property(Call("State")!,"Draft"))!;
                long lateRevision=(long)Property(lateSaved,"Revision");
                Assert(Property(Call("State")!,"ActivePreset") is null&&Items(Call("State")!,"LateHandled").Count()==0,"Saving an active preset invalidates its old applied session");
                string secondBinding=(string)Property(Property(FindLive(secondHwnd),"Key"),"RecordKey");
                Guid RuleForSecond()=> (Guid)Property(Items(Call("State")!,"IgnoreRules").Single(rule=>(string)Property(rule,"Pattern")==secondBinding),"Id");
                foreach(var otherRule in Items(Call("State")!,"IgnoreRules").Where(rule=>(string)Property(rule,"Pattern")!=secondBinding).ToArray())
                    Call("RemoveRule",(Guid)Property(otherRule,"Id"));
                Assert(SetWindowPos(secondHwnd,0,secondRect.Left+36,secondRect.Top+24,0,0,0x15),"Displace late fixture before Apply");
                PumpUntil(()=>Position(secondHwnd)!=secondRect,"Late fixture is outside its saved zone");
                Call("Apply",stackPresetId,lateRevision,CancellationToken.None);
                Call("RemoveRule",RuleForSecond());
                object PendingLate()=>((System.Collections.IEnumerable)Call("LateSuggestions")!).Cast<object>().Single();
                var staleLate=PendingLate();
                Call("Ignore",FindLive(secondHwnd),Enum.Parse(ignoreType,"LiveWindow"),null);
                Call("Apply",stackPresetId,lateRevision,CancellationToken.None);
                Call("RemoveRule",RuleForSecond());
                var freshLate=PendingLate();
                var lateBefore=Position(secondHwnd);
                bool staleRejected=false;
                try{Call("ApplyLate",staleLate,true);}
                catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){staleRejected=true;}
                Assert(staleRejected&&Position(secondHwnd)==lateBefore,"Stale approval from same preset revision cannot move a real window");
                var beforeLateUndo=Property(Call("State")!,"Undo");
                var beforeLateEntries=beforeLateUndo is null?Array.Empty<object>():Items(beforeLateUndo,"Windows").ToArray();
                var lateReport=Call("ApplyLate",freshLate,true)!;
                Assert((bool)Property(lateReport,"Complete"),"Fresh approval places real late fixture");
                var lateUndo=Property(Call("State")!,"Undo");
                var lateEntries=Items(lateUndo,"Windows").ToArray();
                Assert(stackBindings.All(key=>lateEntries.Count(x=>(string)Property(x,"Binding")==key)==1),"Late placement journals its real target and affected stack neighbor");
                Assert(beforeLateEntries.All(old=>lateEntries.Any(current=>Equals(current,old))),"Late placement preserves earlier Apply originals");
                Assert(Math.Abs(Position(secondHwnd).Left-firstRect.Left)<=8&&Math.Abs(Position(secondHwnd).Top-firstRect.Top)<=8&&Above(hwnd,secondHwnd),"Late member enters its zone beneath the already placed live member");
                Call("Unbind",profileId);
                Call("Bind",profileId,FindLive(secondHwnd));
                var reboundLate=PendingLate();
                Assert(!Equals(reboundLate,freshLate),"Rebinding the real HWND requires fresh late approval instead of inheriting old processing");
                var reboundRect=Position(secondHwnd);
                bool pendingStackRejected=false;
                try{Call("Stack",1,null,(Guid?)zoneId);}
                catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){pendingStackRejected=true;}
                Assert(pendingStackRejected&&Above(hwnd,secondHwnd)&&Position(secondHwnd)==reboundRect,"Stack navigation cannot bypass pending late confirmation on colocated real HWND");
                Assert((bool)Property(Call("ApplyLate",reboundLate,true)!,"Complete")&&Position(secondHwnd)==reboundRect,"Fresh rebind approval preserves already matching real geometry");
                Call("Stack",1,null,(Guid?)zoneId);
                Assert(Above(secondHwnd,hwnd),"Stack navigation resumes after explicit approval");
                Assert(SetWindowPos(secondHwnd,0,reboundRect.Left+36,reboundRect.Top+24,0,0,0x15),"Displace already approved stack fixture");
                PumpUntil(()=>Position(secondHwnd)!=reboundRect,"Displaced approved fixture leaves zone");
                bool displacedStackRejected=false;
                try{Call("Stack",-1,null,(Guid?)zoneId);}
                catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){displacedStackRejected=true;}
                Assert(displacedStackRejected,"Stack navigation refuses to raise an approved but displaced window");

                // Let Windows choose the natural z-order of the minimized original.
                // An iconic HWND may refuse SetWindowPos reordering despite returning success.
                ShowWindowAsync(secondHwnd,7);
                PumpUntil(()=>IsIconic(secondHwnd),"Original fixture becomes minimized");
                var minimizedBounds=Property(FindLive(secondHwnd),"Bounds");
                var minimizedApply=Call("Apply",stackPresetId,lateRevision,CancellationToken.None)!;
                Assert((bool)Property(minimizedApply,"Complete")&&!IsIconic(secondHwnd),"Explicit Apply restores minimized stack fixture");
                var beforeUndo=Property(Call("State")!,"Undo");
                var minimizedOriginal=Items(beforeUndo,"Windows").Single(x=>(string)Property(x,"Binding")==secondBinding);
                Assert((bool)Property(minimizedOriginal,"Minimized")&&Equals(Property(minimizedOriginal,"Bounds"),minimizedBounds),"Write-ahead snapshot records actual minimized state and normal bounds");
                var undoErrors=((System.Collections.IEnumerable)Call("Undo")!).Cast<string>().ToArray();
                var remainingUndo=Property(Call("State")!,"Undo");
                Assert(IsIconic(secondHwnd),"Undo restores the real minimized show state");
                var restoredBounds=Property(FindLive(secondHwnd),"Bounds");
                Assert(new[]{"Left","Top","Right","Bottom"}.All(edge=>Math.Abs((int)Property(restoredBounds,edge)-(int)Property(minimizedBounds,edge))<=8),"Undo restores original normal bounds of minimized fixture");
                bool retained=remainingUndo is not null&&Items(remainingUndo,"Windows").Any(x=>(string)Property(x,"Binding")==secondBinding);
                int actualZ=0;
                for(nint cursor=secondHwnd;actualZ<10000&&(cursor=GetWindow(cursor,3))!=0;)actualZ++;
                var previousBinding=Property(minimizedOriginal,"PreviousBinding") as string;
                bool exactOrder=previousBinding is not null?
                    previousBinding.StartsWith(GetWindow(secondHwnd,3).ToInt64().ToString("X")+":",StringComparison.Ordinal):
                    actualZ==(int)Property(minimizedOriginal,"ZOrder");
                if(retained)
                {
                    Assert(undoErrors.Length>0,"Incomplete real Undo reports failure rather than success");
                    Assert(remainingUndo is not null&&Items(beforeUndo,"Windows").SequenceEqual(Items(remainingUndo,"Windows")),"Incomplete real Undo retains the entire original recovery batch");
                }
                else
                    Assert(exactOrder&&undoErrors.Length==0,"Consumed minimized recovery entry has independently verified original order");
                var remainingKeys=remainingUndo is null?new HashSet<string>():Items(remainingUndo,"Windows").Select(x=>(string)Property(x,"Binding")).ToHashSet();
                foreach(var snapshot in Items(beforeUndo,"Windows").Where(x=>!remainingKeys.Contains((string)Property(x,"Binding"))))
                {
                    var binding=(string)Property(snapshot,"Binding");
                    var handleToCheck=binding==firstBinding?hwnd:secondHwnd;
                    var previous=Property(snapshot,"PreviousBinding") as string;
                    int z=0;
                    for(nint cursor=handleToCheck;z<10000&&(cursor=GetWindow(cursor,3))!=0;)z++;
                    Assert(previous is null?z==(int)Property(snapshot,"ZOrder"):previous.StartsWith(GetWindow(handleToCheck,3).ToInt64().ToString("X")+":",StringComparison.Ordinal),"Every consumed recovery entry has correct final order after all real restores");
                }

                Assert(hostApi.Errors.IsEmpty,"Workspace actions complete without logged plugin exceptions");
                hostWindow.Close();
                Assert(!context.Assemblies.Any(a=>a.GetName().Name=="VirtualDesktop"),"Naming never initializes the private desktop library");
            }
            finally{((IDisposable)plugin).Dispose();}
        }
        finally
        {
            if(!fixture.HasExited){fixture.Kill(true);fixture.WaitForExit(5000);}
            app.Shutdown();
            if(Directory.Exists(testDir))Directory.Delete(testDir,true);
        }
    }

    private static void VerifyWorkspaceControls(Window window,bool dark)
    {
        window.UpdateLayout();
        static bool Surface(Brush? brush,bool night)=>SystemParameters.HighContrast||brush is SolidColorBrush solid&&(night?solid.Color.R<100:solid.Color.R>210);
        foreach(var list in Descendants(window).OfType<ListBox>().Where(x=>x.IsVisible))
        {
            list.ApplyTemplate();
            Assert(list.Template.FindName("ListSurface",list) is Border surface&&Surface(surface.Background,dark),"Actual list surface uses the "+(dark?"dark":"light")+" theme");
            Assert(list.Template.FindName("InventoryScroll",list) is ScrollViewer scroll&&scroll.Template is not null&&scroll.Template.FindName("PART_ScrollContentPresenter",scroll) is ScrollContentPresenter,"Inventory scroll uses its own working template parts");
        }
        foreach(var combo in Descendants(window).OfType<ComboBox>().Where(x=>x.IsVisible&&x.IsEnabled).ToArray())
        {
            combo.ApplyTemplate();
            var toggle=combo.Template.FindName("DropToggle",combo) as ToggleButton??throw new InvalidOperationException("Missing dropdown toggle");
            toggle.ApplyTemplate();
            var chrome=toggle.Template.FindName("ToggleChrome",toggle) as Border??throw new InvalidOperationException("Missing actual dropdown chrome");
            Assert(Surface(chrome.Background,dark)&&chrome.ActualWidth>=combo.ActualWidth-2&&chrome.ActualHeight>=25,"Closed dropdown renders a full-width themed border");
            var arrow=VisualChildren(chrome).OfType<System.Windows.Shapes.Path>().Single();
            Assert(arrow.ActualWidth>0&&arrow.TranslatePoint(new Point(0,0),chrome).X>chrome.ActualWidth/2,"Dropdown arrow is rendered on the right, separate from the selection");
            toggle.SetCurrentValue(ToggleButton.IsCheckedProperty,true);
            PumpUntil(()=>combo.IsDropDownOpen,"Dropdown toggle actually opens the popup");
            var popup=combo.Template.FindName("PART_Popup",combo) as Popup??throw new InvalidOperationException("Missing dropdown popup");
            PumpUntil(()=>popup.IsOpen&&popup.Child is FrameworkElement element&&element.ActualWidth>0,"Dropdown popup is laid out");
            Assert(popup.Child is Border drop&&Surface(drop.Background,dark)&&Math.Abs(drop.ActualWidth-combo.ActualWidth)<=2,"Open popup has matching theme and width");
            combo.IsDropDownOpen=false;
            window.UpdateLayout();
        }
    }
    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject root)
    {
        yield return root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in VisualChildren(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static void VerifyInventoryScroll(ListBox list)
    {
        double oldHeight=list.Height;
        var added=Enumerable.Range(0,32).Select(i=>new ListBoxItem{Content="Scroll fixture "+i,Style=list.TryFindResource(typeof(ListBoxItem)) as Style}).ToArray();
        foreach(var row in added)list.Items.Add(row);
        try
        {
            list.Height=140;list.UpdateLayout();
            var scroll=list.Template.FindName("InventoryScroll",list) as ScrollViewer??throw new InvalidOperationException("Missing inventory scroll");
            scroll.UpdateLayout();
            Assert(scroll.ScrollableHeight>100&&scroll.ViewportHeight>0,"Long inventory has a real bounded vertical viewport");
            var bar=scroll.Template.FindName("PART_VerticalScrollBar",scroll) as ScrollBar??throw new InvalidOperationException("Missing vertical scroll bar");
            bar.ApplyTemplate();
            Assert(bar.IsVisible&&bar.Template.FindName("PART_Track",bar) is Track track&&track.Thumb is {ActualWidth:>0,ActualHeight:>0},"Vertical scrollbar has a visible draggable thumb");
            scroll.ScrollToTop();scroll.UpdateLayout();
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120){RoutedEvent=UIElement.MouseWheelEvent});
            PumpUntil(()=>scroll.VerticalOffset>0,"Wheel scroll advances the actual inventory");
            scroll.ScrollToBottom();scroll.UpdateLayout();
            PumpUntil(()=>Math.Abs(scroll.VerticalOffset-scroll.ScrollableHeight)<1,"Inventory scroll reaches the last row");
            Assert(Math.Abs(bar.Value-scroll.VerticalOffset)<1,"Scroll thumb tracks the actual content offset");
            scroll.ScrollToTop();
        }
        finally
        {
            foreach(var row in added)list.Items.Remove(row);
            list.Height=oldHeight;list.UpdateLayout();
        }
    }
    private static void CaptureWorkspacePreview(Window window,string name)
    {
        var directory=Environment.GetEnvironmentVariable("WINDOWFOCUS_UI_PREVIEW_DIR");
        if(string.IsNullOrWhiteSpace(directory)||window.Content is not FrameworkElement root)return;
        window.UpdateLayout();
        int width=(int)Math.Ceiling(root.ActualWidth),height=(int)Math.Ceiling(root.ActualHeight);
        if(width<=0||height<=0)return;
        Directory.CreateDirectory(directory);
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(Path.Combine(directory,name+".png"));encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var item in Descendants(child))yield return item;
    }

    public class HostApi : DispatchProxy
    {
        public TextBox? QueryBox {get;set;}
        public bool Dark {get;set;}
        public bool Visible {get;private set;}=true;
        public int RequeryCount {get;private set;}
        public bool LastReselect {get;private set;}
        public Action? OnReQuery {get;set;}
        private VisibilityChangedEventHandler? visibility;
        public void SetVisible(bool value)
        {
            Visible=value;
            visibility?.Invoke(this,new VisibilityChangedEventArgs{IsVisible=value});
        }
        public System.Collections.Concurrent.ConcurrentQueue<string> Errors {get;}=new();
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)
        {
            if(targetMethod?.Name=="IsApplicationDarkTheme")return Dark;
            if(targetMethod?.Name=="IsMainWindowVisible")return Visible;
            if(targetMethod?.Name=="add_VisibilityChanged"){visibility+=(VisibilityChangedEventHandler)args![0]!;return null;}
            if(targetMethod?.Name=="remove_VisibilityChanged"){visibility-=(VisibilityChangedEventHandler)args![0]!;return null;}
            if(targetMethod?.Name=="ReQuery")
            {
                RequeryCount++;
                LastReselect=args is {Length:>0} && args[0] is true;
                OnReQuery?.Invoke();
                return null;
            }
            if(targetMethod?.Name=="ChangeQuery" && QueryBox is not null && args is {Length:>0} && args[0] is string query)QueryBox.Text=query;
            if(targetMethod?.Name=="LogException")
            {
                string message=string.Join(" ",args??Array.Empty<object>());
                Errors.Enqueue(message);
                Console.Error.WriteLine(message);
            }
            var type=targetMethod?.ReturnType;
            return type is not null && type!=typeof(void) && type.IsValueType?Activator.CreateInstance(type):null;
        }
    }

    private static void Assert(bool value,string label)
    {
        if(!value)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
    }

    private sealed class HostPluginContext(string path) : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver=new(path);
        protected override Assembly? Load(AssemblyName name)
        {
            var existing=Default.Assemblies.FirstOrDefault(a=>a.FullName==name.FullName);
            var resolved=resolver.ResolveAssemblyToPath(name);
            return existing ?? (resolved is null?null:LoadFromAssemblyPath(resolved));
        }
    }
}
