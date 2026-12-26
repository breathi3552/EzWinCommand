using EzWin.Protocol;
using System.IO;

namespace EzWin.Desktop.Hosting;

/// <summary>
/// 宿主端点与端口动态解析器（遵循优先级：EZWIN_HOST_URL -> EZWIN_PORT -> host-endpoint.json -> host.json -> 默认 8080）。
/// </summary>
public static class HostEndpointResolver
{
    public const int DefaultPort = 8080;
    public const string DefaultBaseAddress = "http://127.0.0.1:8080";

    public static string ResolveBaseAddress()
    {
        // 1. 环境变量 EZWIN_HOST_URL
        var envUrl = Environment.GetEnvironmentVariable("EZWIN_HOST_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            var trimmed = envUrl.Trim().TrimEnd('/');
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return trimmed;
            }
        }

        // 2. 环境变量 EZWIN_PORT
        var envPort = Environment.GetEnvironmentVariable("EZWIN_PORT");
        if (!string.IsNullOrWhiteSpace(envPort) && int.TryParse(envPort, out var p) && p is >= 1 and <= 65535)
        {
            return $"http://127.0.0.1:{p}";
        }

        // 3. <DataRoot>/runtime/host-endpoint.json
        var endpointFile = Path.Combine(ResolveDataDirectory(), "runtime", "host-endpoint.json");
        if (File.Exists(endpointFile))
        {
            try
            {
                var json = File.ReadAllText(endpointFile);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("Port", out var portProp) ||
                    doc.RootElement.TryGetProperty("port", out portProp))
                {
                    if (portProp.TryGetInt32(out var filePort) && filePort is >= 1 and <= 65535)
                    {
                        return $"http://127.0.0.1:{filePort}";
                    }
                }
            }
            catch
            {
                // 文件可能在写入中或格式损坏，继续尝试配置
            }
        }

        // 4. <DataRoot>/config/host.json
        var hostConfigFile = Path.Combine(ResolveDataDirectory(), "config", "host.json");
        if (File.Exists(hostConfigFile))
        {
            try
            {
                var json = File.ReadAllText(hostConfigFile);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("port", out var portProp) ||
                    doc.RootElement.TryGetProperty("Port", out portProp))
                {
                    if (portProp.TryGetInt32(out var cfgPort) && cfgPort is >= 1 and <= 65535)
                    {
                        return $"http://127.0.0.1:{cfgPort}";
                    }
                }
            }
            catch
            {
                // 忽略解析错误
            }
        }

        // 5. 默认地址
        return DefaultBaseAddress;
    }

    public static string ResolveDataDirectory() => InstallationPaths.Data(null, null);

    public static string ResolvePluginsDirectory(string? overrideDataDir = null, string? overrideBaseDir = null)
        => InstallationPaths.Plugins(overrideDataDir, overrideBaseDir);
}
