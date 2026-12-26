namespace EzWin.Protocol;

/// <summary>Windows 各进程共用的发行目录约定。独立部署时仍以程序所在目录为根。</summary>
public static class InstallationPaths
{
    private static readonly string LocalRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EzWinCommand");

    private static string Root(string? baseDir)
    {
        var dir = new DirectoryInfo(baseDir ?? AppContext.BaseDirectory);
        if ((dir.Name.Equals("host", StringComparison.OrdinalIgnoreCase) || dir.Name.Equals("desktop", StringComparison.OrdinalIgnoreCase))
            && dir.Parent is { } parent && File.Exists(Path.Combine(parent.FullName, "EzWinCommand.exe")))
        {
            return parent.FullName;
        }
        return dir.FullName;
    }

    public static bool IsPortable(string? baseDir)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EZWIN_DATA_DIR"))) return false;
        var root = Root(baseDir);
        if (File.Exists(Path.Combine(root, "portable.marker"))) return true;
        return !root.Replace('\\', '/').Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(Path.Combine(root, "data"));
    }

    public static string Data(string? dataDir, string? baseDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir)) dataDir = Environment.GetEnvironmentVariable("EZWIN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(dataDir)) return Path.GetFullPath(dataDir, Root(baseDir));
        return Path.Combine(IsPortable(baseDir) ? Root(baseDir) : LocalRoot, "data");
    }

    public static string Plugins(string? dataDir, string? baseDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EZWIN_DATA_DIR")) && !IsPortable(baseDir))
            return Path.Combine(LocalRoot, "plugins");
        return Path.Combine(Data(dataDir, baseDir), "plugins");
    }
}
