using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Reflection;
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
            var window=new Window{Title=FixtureTitle,Width=320,Height=180,ShowInTaskbar=true};
            window.Show();
            Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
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
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint GetProp(nint hwnd,string name);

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
            if(!long.TryParse(line,out var handle)||handle==0)throw new InvalidOperationException("Fixture window failed to initialize");
            var hwnd=new nint(handle);
            Assert(entry.GetConstructor(Type.EmptyTypes) is not null,"Flow host can instantiate the public plugin entry point");
            var plugin=(IAsyncPlugin)Activator.CreateInstance(entry,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{Path.Combine(testDir,"settings.json")},null)!;
            try
            {
                var api=DispatchProxy.Create<IPublicAPI,HostApi>();
                plugin.InitAsync(new PluginInitContext(new PluginMetadata(),api)).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                List<Result> RunQuery(string query)
                {
                    var q=new Query{ActionKeyword="wf",SearchTerms=query.Split(' ',StringSplitOptions.RemoveEmptyEntries)};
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
                var renameAction=rename.AsyncAction!(new ActionContext()).AsTask();
                var frame=new DispatcherFrame();
                var watch=Stopwatch.StartNew();
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
                bool edited=false;
                timer.Tick+=(_,_)=>{
                    if(watch.Elapsed>TimeSpan.FromSeconds(15))
                    {
                        foreach(var w in app.Windows.OfType<Window>().ToArray())w.Close();
                        frame.Continue=false;
                        return;
                    }
                    var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Name this window");
                    if(dialog is not null && !edited)
                    {
                        var fields=Descendants(dialog).OfType<TextBox>().ToArray();
                        if(fields.Length>=2)
                        {
                            fields[0].Text="Package Test Alias";
                            fields[1].Text="Package Test Group";
                            edited=true;
                            dialog.DialogResult=true;
                        }
                    }
                    if(renameAction.IsCompleted)frame.Continue=false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
                Assert(edited && renameAction.IsCompleted,"Direct rename opens and accepts the actual WPF editor");
                Assert(!renameAction.GetAwaiter().GetResult(),"Rename keeps the launcher open");
                Assert(RunQuery("Package Test Alias").Any(r=>r.Title=="Package Test Alias"),"Saved alias is searchable immediately");
                Assert(GetProp(hwnd,"lgg.WindowFocus.A1F70BC16D534EACB73128390F864DF2")!=0,"Only explicit naming writes a durable marker");
                Assert(File.Exists(Path.Combine(testDir,"settings.json")),"Actual naming persists isolated settings");
                var repeated=RunQuery("rename Package Test Alias").Single(r=>r.Title=="Rename: Package Test Alias");
                var cancelAction=repeated.AsyncAction!(new ActionContext()).AsTask();
                var secondFrame=new DispatcherFrame();
                var secondWatch=Stopwatch.StartNew();
                var secondTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
                bool selected=false;
                secondTimer.Tick+=(_,_)=>{
                    if(secondWatch.Elapsed>TimeSpan.FromSeconds(15))
                    {
                        foreach(var w in app.Windows.OfType<Window>().ToArray())w.Close();
                        secondFrame.Continue=false;
                        return;
                    }
                    var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Name this window");
                    var input=dialog is null?null:Descendants(dialog).OfType<TextBox>().FirstOrDefault();
                    if(input is not null && input.Text=="Package Test Alias" && input.SelectionLength==input.Text.Length)
                    {
                        selected=true;
                        dialog!.DialogResult=false;
                    }
                    if(cancelAction.IsCompleted)secondFrame.Continue=false;
                };
                secondTimer.Start();
                Dispatcher.PushFrame(secondFrame);
                secondTimer.Stop();
                Assert(selected && cancelAction.IsCompleted,"Existing alias is prefilled and selected for quick replacement");
                Assert(!cancelAction.GetAwaiter().GetResult() && RunQuery("Package Test Alias").Any(r=>r.Title=="Package Test Alias"),"Canceling rename leaves the saved name unchanged");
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

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var item in Descendants(child))yield return item;
    }

    public class HostApi : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)
        {
            if(targetMethod?.Name=="LogException")Console.Error.WriteLine(string.Join(" ",args??Array.Empty<object>()));
            var type=targetMethod?.ReturnType;
            return type is not null && type.IsValueType?Activator.CreateInstance(type):null;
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
