using EzWin.Protocol;
using EzWin.Host.Auth;
using EzWin.Host.Plugins;

namespace EzWin.Host.Storage;

public static class HostStoragePaths
{
    public static bool IsPortableMode() => InstallationPaths.IsPortable(AppContext.BaseDirectory);

    public static string ResolveDataDirectory(PluginOptions? pluginOptions)
        => InstallationPaths.Data(pluginOptions?.DataDirectory, AppContext.BaseDirectory);

    public static string ResolvePluginsDirectory(PluginOptions? pluginOptions)
    {
        if (!string.IsNullOrWhiteSpace(pluginOptions?.Directory))
        {
            return pluginOptions.Directory;
        }

        return InstallationPaths.Plugins(pluginOptions?.DataDirectory, AppContext.BaseDirectory);
    }

    public static string ResolveBundledPluginsDirectory(PluginOptions? pluginOptions)
    {
        if (!string.IsNullOrWhiteSpace(pluginOptions?.BundledDirectory))
        {
            return pluginOptions.BundledDirectory;
        }

        var appBaseDir = Path.Combine(AppContext.BaseDirectory, "bundled-plugins");
        if (Directory.Exists(appBaseDir))
        {
            return appBaseDir;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var target = Path.Combine(current.FullName, "artifacts", "bundled-plugins");
            if (Directory.Exists(target))
            {
                return target;
            }
            current = current.Parent;
        }

        return appBaseDir;
    }

    public static string ResolveConfigDirectory(PluginOptions? pluginOptions)
    {
        return Path.Combine(ResolveDataDirectory(pluginOptions), "config");
    }

    public static string ResolveStateDirectory(AuthOptions? authOptions, PluginOptions? pluginOptions)
    {
        if (!string.IsNullOrWhiteSpace(authOptions?.StateDirectory))
        {
            return authOptions.StateDirectory;
        }

        return Path.Combine(ResolveDataDirectory(pluginOptions), "state");
    }

    public static string ResolveRuntimeDirectory(PluginOptions? pluginOptions = null)
    {
        return Path.Combine(ResolveDataDirectory(pluginOptions), "runtime");
    }

    public static string ResolveLogsDirectory(PluginOptions? pluginOptions = null)
    {
        return Path.Combine(ResolveDataDirectory(pluginOptions), "logs");
    }

    public static string ResolveHostEndpointFilePath(PluginOptions? pluginOptions = null)
    {
        return Path.Combine(ResolveRuntimeDirectory(pluginOptions), "host-endpoint.json");
    }

    public static string ResolveHostConfigFilePath(PluginOptions? pluginOptions = null)
    {
        return Path.Combine(ResolveConfigDirectory(pluginOptions), "host.json");
    }

    public static string ResolveHostLogFilePath(PluginOptions? pluginOptions = null)
    {
        return Path.Combine(ResolveLogsDirectory(pluginOptions), "host.log");
    }
}
