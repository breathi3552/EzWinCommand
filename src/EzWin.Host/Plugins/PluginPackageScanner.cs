using System.Text.Json;
using EzWin.PluginAbstractions;

namespace EzWin.Host.Plugins;

public static class PluginPackageScanner
{
    public static List<(string PluginDir, PluginManifest Manifest)> Scan(string rootDir)
    {
        var results = new List<(string, PluginManifest)>();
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
                    results.Add((subDir, manifest));
                }
            }
            catch
            {
                // Silently skip corrupted plugin.json during scan
            }
        }

        return results;
    }
}
