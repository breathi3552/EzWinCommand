using System.Text.Json;
using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public static class PluginPackageScanner
{
    public static void ApplyPreStartupMaintenance(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        // 1. Process and replace .staging directories
        foreach (var stagingDir in Directory.GetDirectories(rootDir, "*.staging"))
        {
            var dirName = Path.GetFileName(stagingDir);
            var mainDirName = dirName.Substring(0, dirName.Length - ".staging".Length);
            var mainDir = Path.Combine(rootDir, mainDirName);

            try
            {
                if (Directory.Exists(mainDir))
                {
                    DeleteDirectoryRobust(mainDir);
                }
                Directory.Move(stagingDir, mainDir);
            }
            catch
            {
                // Best effort staging promotion
            }
        }

        // 2. Process .pending-delete directories
        foreach (var subDir in Directory.GetDirectories(rootDir))
        {
            var pendingDeleteFile = Path.Combine(subDir, ".pending-delete");
            if (File.Exists(pendingDeleteFile))
            {
                try
                {
                    DeleteDirectoryRobust(subDir);
                }
                catch
                {
                    // Best effort cleanup
                }
            }
        }
    }

    public static void DeleteDirectoryRobust(string dir)
    {
        if (!Directory.Exists(dir)) return;

        for (int retry = 0; retry < 5; retry++)
        {
            try
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(dir, true);
                return;
            }
            catch (Exception) when (retry < 4)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Thread.Sleep(50);
            }
        }

        Directory.Delete(dir, true);
    }

    public static List<(string PluginDir, PluginManifest Manifest, bool IsBundled)> Scan(string rootDir, bool isBundled)
    {
        ApplyPreStartupMaintenance(rootDir);

        var results = new List<(string, PluginManifest, bool)>();
        if (!Directory.Exists(rootDir))
        {
            return results;
        }

        foreach (var subDir in Directory.GetDirectories(rootDir))
        {
            var manifestFile = Path.Combine(subDir, "plugin.json");
            if (!File.Exists(manifestFile)) continue;

            try
            {
                var json = File.ReadAllText(manifestFile);
                var manifest = JsonSerializer.Deserialize<PluginManifest>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (manifest != null && !string.IsNullOrWhiteSpace(manifest.Id) && !string.IsNullOrWhiteSpace(manifest.EntryAssembly))
                {
                    results.Add((subDir, manifest, isBundled));
                }
            }
            catch
            {
                // Silently skip corrupted plugin.json during scan
            }
        }

        return results;
    }

    public static List<(string PluginDir, PluginManifest Manifest)> Scan(string rootDir)
    {
        return Scan(rootDir, false).Select(p => (p.PluginDir, p.Manifest)).ToList();
    }
}
