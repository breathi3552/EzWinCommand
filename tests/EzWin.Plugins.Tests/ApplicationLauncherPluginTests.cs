using EzWin.Plugin.ApplicationLauncher;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class ApplicationLauncherPluginTests
{
    private const string Allowlist = """
        {"entries":[
          {"id":"tool","name":"Tool","executablePath":"C:\\Tools\\tool.exe","arguments":"--local","processName":"tool"},
          {"id":"client","name":"Client","uri":"steam://open/main"}
        ]}
        """;
    private readonly FakeProcessLauncherBackend _windows = new();
    private readonly TestPluginHostContext _host = new(Allowlist);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_card_offers_launch_only_for_startable_apps_and_names_the_registered_process(bool includeLaunchableApp)
    {
        var entries = """
            {"id":"chat","name":"Example Chat","processName":"chat-worker.exe"}
            """;
        if (includeLaunchableApp)
            entries += """,{"id":"client","name":"Client","uri":"steam://open/main"}""";
        var host = new TestPluginHostContext($$"""{"entries":[{{entries}}]}""");
        var plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(host, default);

        var card = Assert.IsType<ColumnNode>(plugin.Describe().Ui!.Root);
        var section = Assert.Single(card.Children.OfType<SectionNode>());
        var appRows = section.Children.OfType<RowNode>().ToArray();
        var close = Assert.Single(appRows[0].Children.OfType<ButtonNode>());
        Assert.Equal("terminate_process", close.Command);
        Assert.Equal("关闭同名进程：chat-worker", close.Label);
        if (includeLaunchableApp)
        {
            var shortcut = Assert.Single(card.Children.OfType<RowNode>());
            Assert.Contains(shortcut.Children.OfType<ButtonNode>(), button => button.Command == "launch_app");
            Assert.Equal("launch_app", Assert.Single(appRows[1].Children.OfType<ButtonNode>()).Command);
        }
        else
        {
            Assert.False(section.Collapsed);
            Assert.DoesNotContain(card.Children.OfType<RowNode>().SelectMany(row => row.Children.OfType<ButtonNode>()),
                button => button.Command == "launch_app");
        }
    }

    [Fact]
    public async Task Local_reconfiguration_revokes_the_old_entry_and_delivers_only_the_new_configured_payload()
    {
        IPlugin plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(_host, default);
        Assert.True((await plugin.ExecuteAsync("launch_app", """{"entryId":"tool"}""", default)).Success);

        await plugin.OnConfigChangedAsync("""
            {"entries":[{"id":"editor","name":"Editor","executablePath":"C:\\Apps\\editor.exe","arguments":"--safe"}]}
            """, default);
        Assert.Equal("editor", Assert.Single(_host.State.GetProperty("entries").EnumerateArray()).GetProperty("id").GetString());
        var revoked = await plugin.ExecuteAsync("launch_app", """{"entryId":"tool"}""", default);
        var granted = await plugin.ExecuteAsync("launch_app", """{"entryId":"editor"}""", default);

        Assert.Equal("ENTRY_NOT_FOUND", revoked.ErrorCode);
        Assert.True(granted.Success);
        Assert.Equal([new LaunchRequest(@"C:\Tools\tool.exe", "--local"), new LaunchRequest(@"C:\Apps\editor.exe", "--safe")], _windows.Requests);
    }

    [Theory]
    [InlineData("launch_app", """{"entryId":"tool","executablePath":"C:\\Downloads\\other.exe"}""", "INVALID_ARGUMENTS")]
    [InlineData("launch_app", """{"entryId":"tool","arguments":"--remote"}""", "INVALID_ARGUMENTS")]
    [InlineData("launch_app", """{"entryId":"not-listed"}""", "ENTRY_NOT_FOUND")]
    [InlineData("launch_app", """{"entryId":"tool","waitForProcessName":"unmanaged"}""", "PROCESS_NOT_ALLOWED")]
    [InlineData("open_uri", """{"uri":"steam://open/other"}""", "URI_NOT_ALLOWED")]
    [InlineData("open_uri", """{"uri":"no-scheme"}""", "INVALID_ARGUMENTS")]
    [InlineData("terminate_process", """{"processName":"unmanaged.exe"}""", "PROCESS_NOT_ALLOWED")]
    public async Task Remote_arguments_cannot_expand_the_local_allowlist(string command, string args, string error)
    {
        _windows.UriHandlers["steam"] = @"C:\Apps\steam.exe";
        _windows.RunningProcesses["unmanaged"] = 1;
        IPlugin plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(_host, default);

        var result = await plugin.ExecuteAsync(command, args, default);

        Assert.Equal(error, result.ErrorCode);
        Assert.Empty(_windows.Requests);
    }

    [Theory]
    [InlineData(@"C:\Apps\steam.exe", null)]
    [InlineData(@"C:\Other\steam.exe", "INVALID_ENTRY")]
    public async Task Allowed_URI_requires_the_expected_OS_handler(string registeredPath, string? error)
    {
        _windows.UriHandlers["steam"] = registeredPath;
        IPlugin plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(_host, default);

        var result = await plugin.ExecuteAsync("open_uri",
            """{"uri":"steam://open/main","expectedExecutablePath":"C:\\Apps\\steam.exe"}""", default);

        Assert.Equal(error, result.ErrorCode);
        if (error is null) Assert.Equal(new OpenUriRequest("steam://open/main"), Assert.Single(_windows.Requests));
        else Assert.Empty(_windows.Requests);
    }

    [Fact]
    public async Task A_configured_app_may_wait_for_and_terminate_its_registered_process()
    {
        _windows.RunningProcesses["tool"] = 1;
        IPlugin plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(_host, default);

        var launch = await plugin.ExecuteAsync("launch_app",
            """{"entryId":"tool","waitForProcessName":"tool","timeoutMs":200}""", default);
        var terminate = await plugin.ExecuteAsync("terminate_process", """{"processName":"tool.exe"}""", default);

        Assert.True(launch.Success);
        Assert.True(terminate.Success);
        Assert.Equal([
            new LaunchRequest(@"C:\Tools\tool.exe", "--local"),
            new WaitForProcessRequest("tool", TimeSpan.FromMilliseconds(200)),
            new TerminateRequest("tool")
        ], _windows.Requests);
        Assert.False(_windows.RunningProcesses.ContainsKey("tool"));
    }

    [Fact]
    public async Task Built_in_YY_room_link_cannot_target_a_different_sub_room()
    {
        _windows.UriHandlers["yy"] = @"C:\Apps\YY.exe";
        IPlugin plugin = new ApplicationLauncherPlugin(_windows);
        await plugin.InitializeAsync(new TestPluginHostContext(), default);

        var denied = await plugin.ExecuteAsync("open_uri", """{"uri":"yy://join:room_id=341&sub_room_id=987/"}""", default);
        var allowed = await plugin.ExecuteAsync("open_uri", """{"uri":"yy://join:room_id=341&sub_room_id=341/"}""", default);

        Assert.Equal("URI_NOT_ALLOWED", denied.ErrorCode);
        Assert.True(allowed.Success);
        Assert.Equal(new OpenUriRequest("yy://join:room_id=341&sub_room_id=341/"), Assert.Single(_windows.Requests));
    }
}
