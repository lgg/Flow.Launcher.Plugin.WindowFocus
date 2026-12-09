using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Flow.Launcher.Plugin;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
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
        if(mode=="missing")
        {
            var list=desktopType.GetMethod("List")!.Invoke(desktop,null);
            Assert(list is System.Collections.IEnumerable,"Missing optional desktop dependency does not break window discovery");
            Assert(desktopType.GetProperty("LastListingError")!.GetValue(desktop) is Exception,"Desktop dependency failure is retained for diagnostics");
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
