using System.Text.Json;
using EzWin.Plugin.ApplicationLauncher;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class ApplicationLauncherPluginCommandTests
{
    private readonly FakeProcessLauncherBackend _backend = new();
    private readonly TestPluginHostContext _hostContext = new();

    private async Task<ApplicationLauncherPlugin> CreateInitializedPluginAsync(string? configJson = null)
    {
        var plugin = new ApplicationLauncherPlugin(_backend);
        await plugin.InitializeAsync(_hostContext, CancellationToken.None);
        if (!string.IsNullOrEmpty(configJson))
        {
            await plugin.OnConfigChangedAsync(configJson, CancellationToken.None);
        }
        return plugin;
    }

    [Fact]
    public async Task LaunchApp_ByEntryId_LaunchesConfiguredExecutable()
    {
        var config = """
        {
            "entries": [
                {
                    "id": "steam",
                    "name": "Steam",
                    "executablePath": "C:\\Program Files (x86)\\Steam\\steam.exe",
                    "arguments": "-silent",
                    "processName": "steam"
                }
            ]
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("launch_app", """{"entryId":"steam"}""", CancellationToken.None);

        Assert.True(result.Success);
        var launch = Assert.Single(_backend.ExecutableLaunches);
        Assert.Equal(@"C:\Program Files (x86)\Steam\steam.exe", launch.ExecutablePath);
        Assert.Equal("-silent", launch.Arguments);
    }

    [Fact]
    public async Task LaunchApp_UnknownEntryId_Fails()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("launch_app", """{"entryId":"nonexistent"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("ENTRY_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task LaunchApp_DefaultConfig_ContainsSteamEntry_AndLaunchesSuccessfully()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("launch_app", """{"entryId":"steam"}""", CancellationToken.None);

        Assert.True(result.Success);
        var launch = Assert.Single(_backend.ExecutableLaunches);
        Assert.Equal(@"C:\Program Files (x86)\Steam\steam.exe", launch.ExecutablePath);
    }

    [Fact]
    public async Task LaunchApp_MissingEntryId_FailsWithInvalidArguments()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("launch_app", "{}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task LaunchApp_NullArguments_FailsWithInvalidArguments()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("launch_app", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task LaunchApp_ByExecutablePath_IsRejected_ReturnsInvalidArguments()
    {
        var plugin = await CreateInitializedPluginAsync();
        var args = """
        {
            "executablePath": "C:\\Windows\\notepad.exe",
            "arguments": "sample.txt"
        }
        """;
        var result = await plugin.ExecuteAsync("launch_app", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
        Assert.Empty(_backend.ExecutableLaunches);
    }

    [Fact]
    public async Task LaunchApp_EntryWithNonexistentExecutable_Fails()
    {
        var config = """
        {
            "entries": [
                {
                    "id": "missing_app",
                    "name": "Missing",
                    "executablePath": "C:\\does_not_exist.exe"
                }
            ]
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);
        var args = """{"entryId": "missing_app"}""";
        var result = await plugin.ExecuteAsync("launch_app", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("LAUNCH_FAILED", result.ErrorCode);
    }

    [Fact]
    public async Task LaunchApp_WithWaitForProcess_Timeout_Fails()
    {
        _backend.ShouldFailWaitForProcess = true;
        var plugin = await CreateInitializedPluginAsync();
        var args = """
        {
            "entryId": "steam",
            "waitForProcessName": "steam",
            "timeoutMs": 100
        }
        """;
        var result = await plugin.ExecuteAsync("launch_app", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("PROCESS_TIMEOUT", result.ErrorCode);
    }

    [Fact]
    public async Task OpenUri_ValidHandler_OpensUriSuccessfully()
    {
        var plugin = await CreateInitializedPluginAsync();
        var args = """
        {
            "uri": "yy://pd-[sid=123456&subid=0]",
            "waitForProcessName": "YY"
        }
        """;
        var result = await plugin.ExecuteAsync("open_uri", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("yy://pd-[sid=123456&subid=0]", _backend.OpenedUris);
        Assert.True(_backend.IsProcessRunning("YY"));
    }

    [Fact]
    public async Task OpenUri_InvalidHandler_Fails()
    {
        var plugin = await CreateInitializedPluginAsync();
        var args = """{"uri": "unknownproto://test"}""";
        var result = await plugin.ExecuteAsync("open_uri", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("URI_HANDLER_NOT_AVAILABLE", result.ErrorCode);
    }

    [Fact]
    public async Task OpenUri_WaitForProcessTimeout_Fails()
    {
        _backend.ShouldFailWaitForProcess = true;
        var plugin = await CreateInitializedPluginAsync();
        var args = """
        {
            "uri": "yy://pd-[sid=123456&subid=0]",
            "waitForProcessName": "YY",
            "timeoutMs": 100
        }
        """;
        var result = await plugin.ExecuteAsync("open_uri", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("PROCESS_TIMEOUT", result.ErrorCode);
    }

    [Fact]
    public async Task TerminateProcess_TerminatesMatchingProcess_ReturnsCount()
    {
        _backend.TerminateCountToReturn = 2;
        var plugin = await CreateInitializedPluginAsync();
        var args = """{"processName": "cs2"}""";
        var result = await plugin.ExecuteAsync("terminate_process", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("cs2", _backend.TerminatedProcesses);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("terminatedCount").GetInt32());
    }

    [Fact]
    public async Task TerminateProcess_MissingProcessName_Fails()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("terminate_process", """{}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task Initialize_WithEmptyConfigJson_PopulatesDefaultSafeWhitelist_NotepadCalcSteam()
    {
        var plugin = await CreateInitializedPluginAsync("{}");

        var lastState = _hostContext.PublishedStates.LastOrDefault();
        Assert.NotNull(lastState);
        var json = JsonSerializer.Serialize(lastState);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("notepad", root.GetProperty("selectedEntryId").GetString());

        var entries = root.GetProperty("entries");
        Assert.Equal(3, entries.GetArrayLength());

        var notepad = entries[0];
        Assert.Equal("notepad", notepad.GetProperty("id").GetString());
        Assert.Equal("Windows 记事本", notepad.GetProperty("name").GetString());
        Assert.Equal("notepad", notepad.GetProperty("value").GetString());
        Assert.Equal("Windows 记事本", notepad.GetProperty("label").GetString());
        Assert.Equal("notepad", notepad.GetProperty("processName").GetString());

        var calc = entries[1];
        Assert.Equal("calc", calc.GetProperty("id").GetString());
        Assert.Equal("Windows 计算器", calc.GetProperty("name").GetString());
        Assert.Equal("calc", calc.GetProperty("value").GetString());
        Assert.Equal("Windows 计算器", calc.GetProperty("label").GetString());
        Assert.Equal("CalculatorApp", calc.GetProperty("processName").GetString());

        var steam = entries[2];
        Assert.Equal("steam", steam.GetProperty("id").GetString());
        Assert.Equal("Steam 客户端", steam.GetProperty("name").GetString());
        Assert.Equal("steam", steam.GetProperty("value").GetString());
        Assert.Equal("Steam 客户端", steam.GetProperty("label").GetString());
        Assert.Equal("steam", steam.GetProperty("processName").GetString());

        // Test launching all 3 defaults
        var notepadRes = await plugin.ExecuteAsync("launch_app", """{"entryId":"notepad"}""", CancellationToken.None);
        Assert.True(notepadRes.Success);

        var calcRes = await plugin.ExecuteAsync("launch_app", """{"entryId":"calc"}""", CancellationToken.None);
        Assert.True(calcRes.Success);

        var steamRes = await plugin.ExecuteAsync("launch_app", """{"entryId":"steam"}""", CancellationToken.None);
        Assert.True(steamRes.Success);
    }

    [Fact]
    public async Task Initialize_WithExplicitEmptyEntries_RespectsUserConfig_AndRejectsLaunches()
    {
        var plugin = await CreateInitializedPluginAsync("""{"entries": []}""");

        var lastState = _hostContext.PublishedStates.LastOrDefault();
        Assert.NotNull(lastState);
        var json = JsonSerializer.Serialize(lastState);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("selectedEntryId").ValueKind == JsonValueKind.Null ||
                    string.IsNullOrEmpty(root.GetProperty("selectedEntryId").GetString()));
        Assert.Equal(0, root.GetProperty("entries").GetArrayLength());

        var result = await plugin.ExecuteAsync("launch_app", """{"entryId":"notepad"}""", CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal("ENTRY_NOT_FOUND", result.ErrorCode);
    }
}
