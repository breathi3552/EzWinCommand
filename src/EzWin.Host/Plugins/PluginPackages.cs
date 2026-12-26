using System.Text.Json;
using EzWin.Host.Storage;
using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

internal enum PendingPackageChange { None, Update, Uninstall }

public static class PluginPackages
{
    private const string StagingSuffix = ".staging";
    private const string BackupSuffix = ".previous";
    private const string DeleteSuffix = ".deleting";
    private const string PendingDeleteMarker = ".pending-delete";
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly Version HostVersion = typeof(PluginPackages).Assembly.GetName().Version!;

    private static string DeleteMarker(string dir) => Path.Combine(dir, PendingDeleteMarker);

    internal static bool IsPendingDelete(string dir) => File.Exists(DeleteMarker(dir));

    internal static bool HasStagingUpdate(string dir) => Directory.Exists(dir + StagingSuffix);

    private static PendingPackageChange GetPendingChange(string dir)
    {
        if (IsPendingDelete(dir)) return PendingPackageChange.Uninstall;
        return HasStagingUpdate(dir) ? PendingPackageChange.Update : PendingPackageChange.None;
    }

    internal static void MarkForUninstall(string dir) =>
        AtomicFileWriter.WriteAllText(DeleteMarker(dir), DateTime.UtcNow.ToString("O"));

    internal static void RemovePackage(string dir)
    {
        // Never leave a staged update behind to be installed on the next startup.
        DeleteDirectoryRobust(dir + StagingSuffix);
        DeleteDirectoryRobust(dir);
    }

    internal static string CreateImportDirectory(string rootDir) =>
        Directory.CreateDirectory(Path.Combine(rootDir, ".import-" + Guid.NewGuid().ToString("N"))).FullName;

    internal static PendingPackageChange InstallOrStage(
        string sourceDir, string targetDir, string tempDir, bool alreadyKnown)
    {
        if (IsPendingDelete(targetDir))
        {
            throw new InvalidDataException("插件正在等待卸载，请在后台服务重启后重新导入。");
        }

        if (!alreadyKnown && !Directory.Exists(targetDir))
        {
            Directory.Move(sourceDir, targetDir);
            return PendingPackageChange.None;
        }

        // The import's temporary directory owns any superseded stage.
        ReplaceDirectory(sourceDir, targetDir + StagingSuffix, Path.Combine(tempDir, "previous"));
        return PendingPackageChange.Update;
    }

    private static void ReplaceDirectory(string source, string target, string backup)
    {
        var hadTarget = Directory.Exists(target);
        if (hadTarget) Directory.Move(target, backup);
        try
        {
            Directory.Move(source, target);
        }
        catch when (hadTarget)
        {
            Directory.Move(backup, target);
            throw;
        }
    }

    private static bool IsMaintenanceSuffix(ReadOnlySpan<char> suffix) =>
        suffix.Equals(StagingSuffix, StringComparison.OrdinalIgnoreCase) ||
        suffix.Equals(BackupSuffix, StringComparison.OrdinalIgnoreCase) ||
        suffix.Equals(DeleteSuffix, StringComparison.OrdinalIgnoreCase);

    public static void ApplyPreStartupMaintenance(string rootDir)
    {
        if (!Directory.Exists(rootDir)) return;

        // Snapshot before renaming: a package may exist only as a backup or a staged override.
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(rootDir))
        {
            var suffix = Path.GetExtension(dir.AsSpan());
            var mainDir = IsMaintenanceSuffix(suffix) ? dir[..^suffix.Length] : dir;
            if (IsValidPluginId(Path.GetFileName(mainDir))) packages.Add(mainDir);
        }

        foreach (var dir in packages)
        {
            var backup = dir + BackupSuffix;
            try
            {
                if (Directory.Exists(backup))
                {
                    if (Directory.Exists(dir)) DeleteDirectoryRobust(backup);
                    else Directory.Move(backup, dir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 未清理的备份留待下次启动，不阻止卸载。
            }

            var quarantine = dir + DeleteSuffix;
            try
            {
                DeleteDirectoryRobust(quarantine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 隔离目录不参与加载，清理失败不影响新版本。
            }

            try
            {
                switch (GetPendingChange(dir))
                {
                    case PendingPackageChange.Uninstall:
                        DeleteDirectoryRobust(dir + StagingSuffix);
                        Directory.Move(dir, quarantine);
                        DeleteDirectoryRobust(quarantine);
                        break;
                    case PendingPackageChange.Update:
                        ReplaceDirectory(dir + StagingSuffix, dir, backup);
                        DeleteDirectoryRobust(backup);
                        break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep interrupted changes recoverable without blocking other plugins.
            }
        }
    }

    public static void DeleteDirectoryRobust(string dir)
    {
        if (!Directory.Exists(dir)) return;
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(dir, "*", options))
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }
        Directory.Delete(dir, true);
    }

    internal static bool IsValidPluginId(string id)
    {
        if (string.IsNullOrEmpty(id) || !char.IsAsciiLetterOrDigit(id[0]) || id.EndsWith('.') ||
            IsMaintenanceSuffix(Path.GetExtension(id.AsSpan())) ||
            id.Equals("host", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var stem = id.Split('.', 2)[0].ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL") &&
               !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                                      stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(stem[3])) &&
               id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    internal static PluginManifest ReadManifest(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<PluginManifest>(stream, ManifestJsonOptions) ??
               throw new InvalidDataException("plugin.json is empty.");
    }

    internal static string ValidatePackage(string pluginDir, PluginManifest manifest)
    {
        if (!IsValidPluginId(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Name) ||
            string.IsNullOrWhiteSpace(manifest.Version))
        {
            throw new InvalidDataException("plugin.json must contain a valid plugin id, name and version.");
        }

        if (!Version.TryParse(manifest.MinHostVersion, out var minVersion) || minVersion > HostVersion)
        {
            throw new InvalidDataException($"Plugin '{manifest.Id}' requires unsupported host version '{manifest.MinHostVersion}'.");
        }

        var entry = manifest.EntryAssembly;
        if (string.IsNullOrEmpty(entry) || !entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            entry.Any(c => c < ' ' || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*'))
        {
            throw new InvalidDataException("The plugin entry assembly must be a DLL in the package root.");
        }

        var entryPath = Path.GetFullPath(Path.Combine(pluginDir, entry));
        if (!File.Exists(entryPath))
        {
            throw new FileNotFoundException("Plugin entry assembly not found.", entryPath);
        }
        if ((File.GetAttributes(entryPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("The plugin entry assembly cannot be a reparse point.");
        }

        return entryPath;
    }

    public static List<(string PluginDir, PluginManifest Manifest, bool IsBundled)> Scan(string rootDir, bool isBundled) =>
        Scan(rootDir, isBundled, null);

    internal static List<(string PluginDir, PluginManifest Manifest, bool IsBundled)> Scan(
        string rootDir, bool isBundled, Action<string, Exception>? onInvalidManifest)
    {
        var results = new List<(string, PluginManifest, bool)>();
        if (!Directory.Exists(rootDir))
        {
            return results;
        }

        foreach (var subDir in Directory.EnumerateDirectories(rootDir))
        {
            var id = Path.GetFileName(subDir);
            if (!IsValidPluginId(id) || IsPendingDelete(subDir)) continue;
            var manifestFile = Path.Combine(subDir, "plugin.json");
            if (!File.Exists(manifestFile)) continue;

            try
            {
                if ((File.GetAttributes(subDir) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
                var manifest = ReadManifest(manifestFile);
                if (!string.Equals(id, manifest.Id, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The package directory name must match the manifest id.");
                }
                results.Add((subDir, manifest, isBundled));
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                if (onInvalidManifest != null)
                {
                    onInvalidManifest(manifestFile, ex);
                    results.Add((subDir, new PluginManifest { Id = id, Name = id }, isBundled));
                }
            }
        }

        return results;
    }

    public static List<(string PluginDir, PluginManifest Manifest)> Scan(string rootDir)
    {
        return Scan(rootDir, false).Select(p => (p.PluginDir, p.Manifest)).ToList();
    }
}
