using Microsoft.Extensions.Options;
using System.Text.Json;
using EzWin.Host.Api;
using EzWin.Host.Auth;
using EzWin.Host.Devices;
using EzWin.Host.Discovery;
using EzWin.Host.Execution;
using EzWin.Host.Hosting;
using EzWin.Host.Identity;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;
using EzWin.Host.Storage;
using EzWin.Protocol;
var builder = WebApplication.CreateBuilder(args);

var configuredDataDir = builder.Configuration["Plugins:DataDirectory"];
var hostConfigPath = !string.IsNullOrWhiteSpace(configuredDataDir) ? Path.Combine(configuredDataDir, "config", "host.json") : null;
var resolvedEndpoint = HostConfigurationResolver.Resolve(args, builder.Configuration, hostConfigPath);
if (!HostConfigurationResolver.IsSupportedHost(resolvedEndpoint.Host))
    throw new InvalidOperationException("监听地址必须是 IPv4 地址或 localhost。");
builder.Services.AddSingleton(resolvedEndpoint);

var port = resolvedEndpoint.Port;
var local = $"http://127.0.0.1:{port}";
var host = resolvedEndpoint.Host;
if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || System.Net.IPAddress.IsLoopback(System.Net.IPAddress.Parse(host)))
    builder.WebHost.UseUrls(local);
else if (host == HostConfigurationResolver.DefaultHost)
    builder.WebHost.UseUrls($"http://{host}:{port}");
else
    builder.WebHost.UseUrls(local, $"http://{host}:{port}");

builder.Services.AddSingleton<ILoggerProvider>(sp =>
{
    var opts = sp.GetService<IOptions<PluginOptions>>()?.Value;
    var path = HostStoragePaths.ResolveHostLogFilePath(opts);
    return new FileLoggerProvider(path);
});
builder.Services.Configure<PluginOptions>(builder.Configuration.GetSection(PluginOptions.SectionName));
builder.Services.Configure<StateHubOptions>(builder.Configuration.GetSection(StateHubOptions.SectionName));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
builder.Services.Configure<MdnsOptions>(builder.Configuration.GetSection(MdnsOptions.SectionName));
builder.Services.PostConfigure<MdnsOptions>(opt =>
{
    opt.Port = resolvedEndpoint.Port;
    opt.ListenHost = resolvedEndpoint.Host;
});

builder.Services.AddSingleton<IResourceStore, ResourceStore>();
builder.Services.AddSingleton<IStateHub, StateHub>();
builder.Services.AddSingleton<IServerIdentityStore, ServerIdentityStore>();
builder.Services.AddSingleton<IDeviceStore, DeviceStore>();
builder.Services.AddSingleton<IPairingManager, PairingManager>();
builder.Services.AddSingleton<IMdnsAdvertiser, MdnsAdvertiser>();
builder.Services.AddHostedService(sp => (MdnsAdvertiser)sp.GetRequiredService<IMdnsAdvertiser>());

builder.Services.AddSingleton<IHostRestartCoordinator, HostRestartCoordinator>();
builder.Services.AddSingleton<PluginManager>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PluginManager>());
builder.Services.AddSingleton<ICommandDispatcher, CommandDispatcher>();

builder.Services.AddSingleton<ISingleInstanceGuard, SingleInstanceGuard>();
builder.Services.AddSingleton<IRegistryAccessor, WindowsRegistryAccessor>();
builder.Services.AddSingleton<IStartupRegistrationService, StartupRegistrationService>();
builder.Services.AddSingleton<IProcessRunner, DefaultProcessRunner>();
builder.Services.AddSingleton<IFirewallRuleService, FirewallRuleService>();
builder.Services.AddSingleton<IDesktopProcessLauncher, DefaultDesktopProcessLauncher>();
builder.Services.AddSingleton<ISystemTrayHost>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var lifetime = sp.GetRequiredService<IHostApplicationLifetime>();
    var launcher = sp.GetService<IDesktopProcessLauncher>();
    var restartCoord = sp.GetService<IHostRestartCoordinator>();
    var stateHub = sp.GetService<IStateHub>();
    var logger = sp.GetService<ILogger<SystemTrayHost>>();
    var enableTray = config.GetValue<bool>("Hosting:EnableNativeTray", true);
    return new SystemTrayHost(lifetime, launcher, restartCoord, stateHub, logger, enableTray);
});
builder.Services.AddHostedService(sp => (SystemTrayHost)sp.GetRequiredService<ISystemTrayHost>());

var app = builder.Build();

var isRestartWait = args.Any(a => string.Equals(a, "--wait-restart", StringComparison.OrdinalIgnoreCase));
var singleInstanceEnabled = app.Configuration.GetValue<bool>("Hosting:SingleInstance", true);
ISingleInstanceGuard? acquiredGuard = null;
if (singleInstanceEnabled)
{
    var guard = app.Services.GetRequiredService<ISingleInstanceGuard>();
    var acquireTimeout = isRestartWait ? TimeSpan.FromSeconds(10) : TimeSpan.Zero;
    if (!guard.TryAcquire(acquireTimeout))
    {
        var logger = app.Services.GetRequiredService<ILogger<Program>>();
        logger.LogWarning("EzWin.Host is already running in this user session. Exiting.");
        return;
    }
    acquiredGuard = guard;
}

app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (DevicePersistenceException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new { message = ex.Message });
    }
});
app.UseMiddleware<EzWinAuthMiddleware>();

app.MapEzWinApi();

var storageOptions = app.Services.GetRequiredService<IOptions<PluginOptions>>().Value;
var configFile = HostStoragePaths.ResolveHostConfigFilePath(storageOptions);
if (!File.Exists(configFile))
{
    // 首次运行只保存默认值，命令行与环境变量覆盖不写回本机配置。
    HostConfigFile.Update(configFile, config =>
    {
        config.Host = HostConfigurationResolver.DefaultHost;
        config.Port = HostConfigurationResolver.DefaultPort;
    });
}
var endpointFile = HostStoragePaths.ResolveHostEndpointFilePath(storageOptions);
app.Lifetime.ApplicationStarted.Register(() =>
{
    var endpointRecord = new HostEndpointRecord
    {
        Host = resolvedEndpoint.Host,
        Port = resolvedEndpoint.Port,
        Pid = Environment.ProcessId,
        StartedAt = DateTimeOffset.UtcNow
    };
    AtomicFileWriter.WriteAllText(endpointFile, JsonSerializer.Serialize(endpointRecord));
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    try
    {
        var restartCoordinator = app.Services.GetService<IHostRestartCoordinator>();
        if (restartCoordinator?.IsRestartScheduled != true)
        {
            var hub = app.Services.GetService<IStateHub>();
            hub?.BroadcastEvent("host.shutting_down", new { reason = "Host process terminating." }, loopbackOnly: true);
        }
    }
    catch { }
});

app.Lifetime.ApplicationStopped.Register(() =>
{
    try
    {
        if (File.Exists(endpointFile))
        {
            File.Delete(endpointFile);
        }
    }
    catch { }
    finally
    {
        acquiredGuard?.Release();
    }
});

app.Run();

public partial class Program { }
