using EzWin.Host.Api;
using EzWin.Host.Execution;
using EzWin.Host.Plugins;
using EzWin.Host.Resources;
using EzWin.Host.State;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PluginOptions>(builder.Configuration.GetSection(PluginOptions.SectionName));
builder.Services.Configure<StateHubOptions>(builder.Configuration.GetSection(StateHubOptions.SectionName));
builder.Services.AddSingleton<IResourceStore, ResourceStore>();
builder.Services.AddSingleton<IStateHub, StateHub>();
builder.Services.AddSingleton<PluginManager>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PluginManager>());
builder.Services.AddSingleton<ICommandDispatcher, CommandDispatcher>();

var app = builder.Build();

app.MapEzWinApi();

app.Run();

public partial class Program { }
