using EzWin.Host.Auth;
using EzWin.Host.Plugins;

namespace EzWin.Host.Storage;

public static class HostStoragePaths
{
    private static readonly string DefaultLocalAppRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand");

    public static bool IsPortableMode(string? overrideBaseDir = null)
    {
        var envDataDir = Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return false;
        }

        var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
        var markerPath = Path.Combine(baseDir, "portable.marker");
        if (File.Exists(markerPath))
        {
            return true;
        }

        var localDataDir = Path.Combine(baseDir, "data");
        var normalized = baseDir.Replace('\\', '/');
        var isBinDir = normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                       normalized.EndsWith("/bin", StringComparison.OrdinalIgnoreCase);

        return Directory.Exists(localDataDir) && !isBinDir;
    }

    public static string ResolveDataDirectory(PluginOptions? pluginOptions = null, string? overrideBaseDir = null)
    {
        if (!string.IsNullOrWhiteSpace(pluginOptions?.DataDirectory))
        {
            return pluginOptions.DataDirectory;
        }

        var envDataDir = Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return envDataDir;
        }

        if (IsPortableMode(overrideBaseDir))
        {
            var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
            return Path.Combine(baseDir, "data");
        }

        return Path.Combine(DefaultLocalAppRoot, "data");
    }

    public static string ResolvePluginsDirectory(PluginOptions? pluginOptions = null, string? overrideBaseDir = null)
    {
        if (!string.IsNullOrWhiteSpace(pluginOptions?.Directory))
        {
            return pluginOptions.Directory;
        }

        var envDataDir = Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return Path.Combine(envDataDir, "plugins");
        }

        if (IsPortableMode(overrideBaseDir))
        {
            var baseDir = overrideBaseDir ?? AppContext.BaseDirectory;
            return Path.Combine(baseDir, "data", "plugins");
        }

        return Path.Combine(DefaultLocalAppRoot, "plugins");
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
