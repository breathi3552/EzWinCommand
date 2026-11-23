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

var isTestProcess = System.Diagnostics.Process.GetCurrentProcess().ProcessName.Contains("testhost", StringComparison.OrdinalIgnoreCase);
var configuredDataDir = builder.Configuration["Plugins:DataDirectory"];
var hostConfigPath = !string.IsNullOrWhiteSpace(configuredDataDir) ? Path.Combine(configuredDataDir, "config", "host.json") : null;
var resolvedEndpoint = HostConfigurationResolver.Resolve(args, builder.Configuration, hostConfigPath);

if (!isTestProcess)
{
    builder.WebHost.UseUrls($"http://{resolvedEndpoint.Host}:{resolvedEndpoint.Port}");
}

var initialPluginOptions = new PluginOptions { DataDirectory = configuredDataDir ?? string.Empty };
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
    var isTest = isTestProcess;
    var enableTray = config.GetValue<bool>("Hosting:EnableNativeTray", !isTest);
    return new SystemTrayHost(lifetime, launcher, restartCoord, stateHub, logger, enableTray);
});
builder.Services.AddHostedService(sp => (SystemTrayHost)sp.GetRequiredService<ISystemTrayHost>());

var app = builder.Build();

var singleInstanceEnabled = app.Configuration.GetValue<bool>("Hosting:SingleInstance", !isTestProcess);
if (singleInstanceEnabled)
{
    var guard = app.Services.GetRequiredService<ISingleInstanceGuard>();
    if (!guard.TryAcquire())
    {
        var logger = app.Services.GetRequiredService<ILogger<Program>>();
        logger.LogWarning("EzWin.Host is already running in this user session. Exiting.");
        return;
    }
}

app.UseMiddleware<EzWinAuthMiddleware>();

app.MapEzWinApi();

var endpointFile = HostStoragePaths.ResolveHostEndpointFilePath(initialPluginOptions);
try
{
    var endpointRecord = new HostEndpointRecord
    {
        Host = resolvedEndpoint.Host,
        Port = resolvedEndpoint.Port,
        Pid = Environment.ProcessId,
        StartedAt = DateTimeOffset.UtcNow
    };
    AtomicFileWriter.WriteAllText(endpointFile, JsonSerializer.Serialize(endpointRecord, new JsonSerializerOptions { WriteIndented = true }));
}
catch { }

app.Lifetime.ApplicationStopping.Register(() =>
{
    try
    {
        var hub = app.Services.GetService<IStateHub>();
        hub?.BroadcastEvent("host.shutting_down", new { reason = "Host process terminating." }, loopbackOnly: true);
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
});

app.Run();

public partial class Program { }
