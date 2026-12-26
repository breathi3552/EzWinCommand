using System.Reflection;
using System.Runtime.Loader;

namespace EzWin.Host.Plugins;

public class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _pluginDirectory;

    public PluginLoadContext(string pluginPath) : base(isCollectible: true)
    {
        var entryPath = Path.GetFullPath(pluginPath);
        _resolver = new AssemblyDependencyResolver(entryPath);
        _pluginDirectory = Path.GetDirectoryName(entryPath)!;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == "EzWin.PluginAbstractions" ||
            assemblyName.Name == "Microsoft.Extensions.Logging.Abstractions")
        {
            return null;
        }

        var assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        if (assemblyPath != null)
        {
            return LoadFromAssemblyPath(assemblyPath);
        }

        // Simple drop-in packages can carry private dependencies alongside the entry
        // assembly even when the dependency manifest has no matching entry.
        if (assemblyName.Name is { } name && IsFileName(name))
        {
            var adjacent = Path.Combine(_pluginDirectory, name + ".dll");
            if (File.Exists(adjacent))
            {
                return LoadFromAssemblyPath(adjacent);
            }
        }
        return null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (libraryPath != null)
        {
            return LoadUnmanagedDllFromPath(libraryPath);
        }

        if (OperatingSystem.IsWindows() && IsFileName(unmanagedDllName))
        {
            var fileName = unmanagedDllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? unmanagedDllName
                : unmanagedDllName + ".dll";
            var adjacent = Path.Combine(_pluginDirectory, fileName);
            if (File.Exists(adjacent))
            {
                return LoadUnmanagedDllFromPath(adjacent);
            }
        }

        return IntPtr.Zero;
    }

    private static bool IsFileName(string name) => name.Length > 0 && name.IndexOfAny(['/', '\\', ':']) < 0;
}
