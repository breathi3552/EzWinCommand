using EzWin.Host.Api;
using EzWin.Host.Execution;
using EzWin.Host.Plugins;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PluginOptions>(builder.Configuration.GetSection(PluginOptions.SectionName));
builder.Services.AddSingleton<PluginManager>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PluginManager>());
builder.Services.AddSingleton<ICommandDispatcher, CommandDispatcher>();

var app = builder.Build();

app.MapEzWinApi();

app.Run();

public partial class Program { }
