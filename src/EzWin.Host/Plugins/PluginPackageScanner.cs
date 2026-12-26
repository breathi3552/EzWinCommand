using System.Text.Json;
using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public static class PluginPackageScanner
{
    internal const string StagingSuffix = ".staging";
    private const string BackupSuffix = ".previous";
    private const string DeleteSuffix = ".deleting";
    internal const string PendingDeleteMarker = ".pending-delete";
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly Version HostVersion = typeof(PluginPackageScanner).Assembly.GetName().Version!;

    public static void ApplyPreStartupMaintenance(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        // Resolve an interrupted swap before discovering a single package. A rename
        // keeps the previous package intact until its replacement is in place.
        foreach (var backupDir in Directory.GetDirectories(rootDir, "*" + BackupSuffix))
        {
            var mainDir = backupDir[..^BackupSuffix.Length];
            if (!IsValidPluginId(Path.GetFileName(mainDir))) continue;
            try
            {
                if (!Directory.Exists(mainDir))
                {
                    Directory.Move(backupDir, mainDir);
                }
                else
                {
                    DeleteDirectoryRobust(backupDir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leave the backup for the next startup.
            }
        }

        foreach (var deleteDir in Directory.GetDirectories(rootDir, "*" + DeleteSuffix))
        {
            if (!IsValidPluginId(Path.GetFileName(deleteDir[..^DeleteSuffix.Length]))) continue;
            try
            {
                DeleteDirectoryRobust(deleteDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A quarantined directory stays out of discovery even if cleanup fails.
            }
        }

        foreach (var mainDir in Directory.GetDirectories(rootDir))
        {
            if (!IsValidPluginId(Path.GetFileName(mainDir)) || !File.Exists(Path.Combine(mainDir, PendingDeleteMarker))) continue;
            try
            {
                // A later uninstall supersedes a previously staged update.
                DeleteDirectoryRobust(mainDir + StagingSuffix);
                var deleteDir = mainDir + DeleteSuffix;
                Directory.Move(mainDir, deleteDir);
                DeleteDirectoryRobust(deleteDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep the marker or the quarantine name so the package stays unavailable.
            }
        }

        foreach (var stagingDir in Directory.GetDirectories(rootDir, "*" + StagingSuffix))
        {
            var mainDir = stagingDir[..^StagingSuffix.Length];
            if (!IsValidPluginId(Path.GetFileName(mainDir)) || File.Exists(Path.Combine(mainDir, PendingDeleteMarker))) continue;
            var backupDir = mainDir + BackupSuffix;
            var movedOldPackage = false;
            try
            {
                if (Directory.Exists(mainDir))
                {
                    Directory.Move(mainDir, backupDir);
                    movedOldPackage = true;
                }

                try
                {
                    Directory.Move(stagingDir, mainDir);
                }
                catch when (movedOldPackage)
                {
                    Directory.Move(backupDir, mainDir);
                    throw;
                }

                if (movedOldPackage)
                {
                    DeleteDirectoryRobust(backupDir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A failed swap leaves the old package or its recoverable backup.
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
            id.EndsWith(StagingSuffix, StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith(DeleteSuffix, StringComparison.OrdinalIgnoreCase) ||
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
            if (!IsValidPluginId(id) || File.Exists(Path.Combine(subDir, PendingDeleteMarker))) continue;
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
