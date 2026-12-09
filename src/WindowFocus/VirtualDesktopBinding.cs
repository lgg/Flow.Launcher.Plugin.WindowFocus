using System.Reflection;
using System.Runtime.Loader;

namespace WindowFocus;

internal sealed class VirtualDesktopBinding : IDisposable
{
    private readonly Assembly library;
    private readonly string identity;
    private bool disposed;

    public VirtualDesktopBinding(Assembly library)
    {
        this.library=library;
        identity=library.FullName ?? throw new InvalidOperationException("Virtual desktop assembly identity is unavailable.");
        AppDomain.CurrentDomain.AssemblyResolve+=ResolveGeneratedDependency;
    }

    private Assembly? ResolveGeneratedDependency(object? sender,ResolveEventArgs args)
    {
        if(!string.Equals(args.Name,identity,StringComparison.OrdinalIgnoreCase))return null;
        var requester=args.RequestingAssembly?.GetName().Name;
        if(requester is null || !requester.StartsWith("VirtualDesktop.",StringComparison.Ordinal) ||
            !(requester.EndsWith(".generated.dll",StringComparison.OrdinalIgnoreCase) || requester.EndsWith(".generated",StringComparison.OrdinalIgnoreCase)))return null;
        return library;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        AppDomain.CurrentDomain.AssemblyResolve-=ResolveGeneratedDependency;
    }
}
