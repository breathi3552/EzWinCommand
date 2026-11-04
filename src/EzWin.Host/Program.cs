using EzWin.Host.Api;
using EzWin.Host.Auth;
using EzWin.Host.Devices;
using EzWin.Host.Discovery;
using EzWin.Host.Execution;
using EzWin.Host.Identity;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PluginOptions>(builder.Configuration.GetSection(PluginOptions.SectionName));
builder.Services.Configure<StateHubOptions>(builder.Configuration.GetSection(StateHubOptions.SectionName));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
builder.Services.Configure<MdnsOptions>(builder.Configuration.GetSection(MdnsOptions.SectionName));

builder.Services.AddSingleton<IResourceStore, ResourceStore>();
builder.Services.AddSingleton<IStateHub, StateHub>();
builder.Services.AddSingleton<IServerIdentityStore, ServerIdentityStore>();
builder.Services.AddSingleton<IDeviceStore, DeviceStore>();
builder.Services.AddSingleton<IPairingManager, PairingManager>();
builder.Services.AddSingleton<IMdnsAdvertiser, MdnsAdvertiser>();
builder.Services.AddHostedService(sp => (MdnsAdvertiser)sp.GetRequiredService<IMdnsAdvertiser>());

builder.Services.AddSingleton<PluginManager>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PluginManager>());
builder.Services.AddSingleton<ICommandDispatcher, CommandDispatcher>();

var app = builder.Build();

app.UseMiddleware<EzWinAuthMiddleware>();

app.MapEzWinApi();

app.Run();

public partial class Program { }
