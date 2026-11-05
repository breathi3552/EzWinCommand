using EzWin.Host.Auth;
using EzWin.Host.Plugins;

namespace EzWin.Host.Storage;

public static class HostStoragePaths
{
    private static readonly string DefaultRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand");

    public static string ResolveDataDirectory(PluginOptions? pluginOptions)
    {
        return !string.IsNullOrWhiteSpace(pluginOptions?.DataDirectory)
            ? pluginOptions.DataDirectory
            : Path.Combine(DefaultRoot, "data");
    }

    public static string ResolvePluginsDirectory(PluginOptions? pluginOptions)
    {
        return !string.IsNullOrWhiteSpace(pluginOptions?.Directory)
            ? pluginOptions.Directory
            : Path.Combine(DefaultRoot, "plugins");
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
}
