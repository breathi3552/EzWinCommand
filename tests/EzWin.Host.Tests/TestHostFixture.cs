using System.Net;
using System.Net.Http.Headers;
using EzWin.Host.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EzWin.Host.Tests;

public class TestRemoteIpStartupFilter : IStartupFilter
{
    public const string HeaderName = "X-Test-Simulated-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(HeaderName, out var ipValues) &&
                    IPAddress.TryParse(ipValues.ToString(), out var ip))
                {
                    context.Connection.RemoteIpAddress = ip;
                    context.Request.Headers.Remove(HeaderName);
                }
                else if (context.Connection.RemoteIpAddress == null)
                {
                    context.Connection.RemoteIpAddress = IPAddress.Loopback;
                }

                await nextMiddleware();
            });

            next(app);
        };
    }
}

public class TestHostFixture : IDisposable
{
    public string TempDataRoot { get; }
    public string TempPluginsDir { get; }
    public WebApplicationFactory<Program> Factory { get; }

    public TestHostFixture(string? customDataRoot = null)
    {
        TempDataRoot = customDataRoot ?? Path.Combine(Path.GetTempPath(), "EzWinHostTest_" + Guid.NewGuid().ToString("N"));
        TempPluginsDir = Path.Combine(TempDataRoot, "plugins");
        Directory.CreateDirectory(TempDataRoot);
        Directory.CreateDirectory(TempPluginsDir);

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Plugins:DataDirectory"] = TempDataRoot,
                    ["Plugins:Directory"] = TempPluginsDir,
                    ["Hosting:EnableNativeTray"] = "false",
                    ["Hosting:SingleInstance"] = "false",
                    ["Mdns:Enabled"] = "false"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter, TestRemoteIpStartupFilter>();
            });
        });
    }

    public HttpClient CreateLoopbackClient()
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestRemoteIpStartupFilter.HeaderName, "127.0.0.1");
        return client;
    }

    public HttpClient CreateRemoteClient(IPAddress? remoteIp = null, string? bearerToken = null)
    {
        var ip = remoteIp ?? IPAddress.Parse("192.168.1.50");
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestRemoteIpStartupFilter.HeaderName, ip.ToString());

        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        return client;
    }

    public void DeployPlugin(string pluginId)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? devPluginsRoot = null;
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "artifacts", "dev-plugins");
            if (Directory.Exists(candidate))
            {
                devPluginsRoot = candidate;
                break;
            }
            dir = dir.Parent;
        }

        if (devPluginsRoot == null)
        {
            throw new DirectoryNotFoundException("Could not locate artifacts/dev-plugins directory.");
        }

        var srcPluginDir = Path.Combine(devPluginsRoot, pluginId);
        if (!Directory.Exists(srcPluginDir))
        {
            throw new DirectoryNotFoundException($"Plugin directory '{srcPluginDir}' not found.");
        }

        var destPluginDir = Path.Combine(TempPluginsDir, pluginId);
        Directory.CreateDirectory(destPluginDir);
        foreach (var file in Directory.GetFiles(srcPluginDir, "*.*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(srcPluginDir, file);
            var destFile = Path.Combine(destPluginDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
            File.Copy(file, destFile, true);
        }
    }

    public void Dispose()
    {
        Factory.Dispose();
        try
        {
            if (Directory.Exists(TempDataRoot))
            {
                Directory.Delete(TempDataRoot, true);
            }
        }
        catch { }
    }
}
