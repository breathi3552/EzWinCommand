using System.Text.Json;
using EzWin.Host.Storage;

namespace EzWin.Host.Hosting;

public record ResolvedHostEndpoint(string Host, int Port, string Source);

public static class HostConfigurationResolver
{
    public const string DefaultHost = "0.0.0.0";
    public const int DefaultPort = 8080;

    internal static bool IsSupportedHost(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
           (System.Net.IPAddress.TryParse(host, out var ip) &&
            ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && ip.ToString() == host);

    public static ResolvedHostEndpoint Resolve(
        string[]? args,
        IConfiguration? configuration = null,
        string? configFilePath = null)
    {
        string? cliHost = null;
        int? cliPort = null;

        // 1. Command-line arguments: --host / --port
        if (args != null)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg.StartsWith("--host=", StringComparison.OrdinalIgnoreCase))
                {
                    cliHost = arg.Substring("--host=".Length).Trim();
                }
                else if (string.Equals(arg, "--host", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    cliHost = args[++i].Trim();
                }
                else if (arg.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
                {
                    var portStr = arg.Substring("--port=".Length).Trim();
                    if (int.TryParse(portStr, out var p) && p is >= 1 and <= 65535)
                    {
                        cliPort = p;
                    }
                }
                else if (string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var portStr = args[++i].Trim();
                    if (int.TryParse(portStr, out var p) && p is >= 1 and <= 65535)
                    {
                        cliPort = p;
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(cliHost) && cliPort.HasValue)
        {
            return new ResolvedHostEndpoint(cliHost, cliPort.Value, "CommandLine");
        }

        // 2. Environment variables: EZWIN_HOST, EZWIN_PORT, ASPNETCORE_URLS
        string? envHost = null;
        int? envPort = null;

        var ezHostEnv = Environment.GetEnvironmentVariable("EZWIN_HOST");
        if (!string.IsNullOrWhiteSpace(ezHostEnv))
        {
            envHost = ezHostEnv.Trim();
        }

        var ezPortEnv = Environment.GetEnvironmentVariable("EZWIN_PORT");
        if (!string.IsNullOrWhiteSpace(ezPortEnv) && int.TryParse(ezPortEnv, out var pEnv) && pEnv is >= 1 and <= 65535)
        {
            envPort = pEnv;
        }

        var aspnetUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? configuration?["ASPNETCORE_URLS"] ?? configuration?["urls"];
        if ((string.IsNullOrWhiteSpace(envHost) || !envPort.HasValue) && !string.IsNullOrWhiteSpace(aspnetUrls))
        {
            if (TryParseUrlEndpoint(aspnetUrls, out var urlHost, out var urlPort))
            {
                envHost ??= urlHost;
                envPort ??= urlPort;
            }
        }

        var candidateHost = cliHost ?? envHost;
        var candidatePort = cliPort ?? envPort;

        if (!string.IsNullOrWhiteSpace(candidateHost) && candidatePort.HasValue)
        {
            return new ResolvedHostEndpoint(candidateHost, candidatePort.Value, cliHost != null ? "CommandLine/EnvMixed" : "Environment");
        }

        // 3. <DataRoot>/config/host.json
        string? jsonHost = null;
        int? jsonPort = null;

        var resolvedConfigFile = configFilePath ?? HostStoragePaths.ResolveHostConfigFilePath();
        if (File.Exists(resolvedConfigFile))
        {
            try
            {
                var jsonContent = File.ReadAllText(resolvedConfigFile);
                using var doc = JsonDocument.Parse(jsonContent);
                var root = doc.RootElement;
                if (root.TryGetProperty("host", out var hProp) && hProp.ValueKind == JsonValueKind.String)
                {
                    var h = hProp.GetString();
                    if (!string.IsNullOrWhiteSpace(h)) jsonHost = h.Trim();
                }
                if (root.TryGetProperty("port", out var pProp) && pProp.TryGetInt32(out var p) && p is >= 1 and <= 65535)
                {
                    jsonPort = p;
                }
            }
            catch
            {
                // Ignore malformed host.json and fallback
            }
        }

        candidateHost ??= jsonHost;
        candidatePort ??= jsonPort;

        if (!string.IsNullOrWhiteSpace(candidateHost) && candidatePort.HasValue)
        {
            return new ResolvedHostEndpoint(candidateHost, candidatePort.Value, jsonHost != null ? "HostJson" : "CommandLine/JsonMixed");
        }

        // 4. appsettings.json / defaults
        int? cfgPort = configuration?.GetValue<int?>("Mdns:Port");
        var finalPort = candidatePort ?? (cfgPort is >= 1 and <= 65535 ? cfgPort.Value : DefaultPort);
        var finalHost = candidateHost ?? DefaultHost;

        return new ResolvedHostEndpoint(finalHost, finalPort, "Default");
    }

    private static bool TryParseUrlEndpoint(string urlString, out string? host, out int? port)
    {
        host = null;
        port = null;

        var firstUrl = urlString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstUrl)) return false;

        var normalized = firstUrl.Replace("://+", "://0.0.0.0").Replace("://*", "://0.0.0.0");
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            host = uri.Host;
            if (uri.Port > 0)
            {
                port = uri.Port;
            }
            return true;
        }

        return false;
    }
}
