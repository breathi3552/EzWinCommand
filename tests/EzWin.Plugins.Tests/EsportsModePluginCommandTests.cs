using System.Text.Json;
using EzWin.Plugin.EsportsMode;
using EzWin.PluginAbstractions;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class EsportsModePluginCommandTests
{
    private readonly TestPluginHostContext _hostContext = new();

    private async Task<EsportsModePlugin> CreateInitializedPluginAsync(string? configJson = null)
    {
        var plugin = new EsportsModePlugin();
        await plugin.InitializeAsync(_hostContext, CancellationToken.None);
        if (!string.IsNullOrEmpty(configJson))
        {
            await plugin.OnConfigChangedAsync(configJson, CancellationToken.None);
        }
        return plugin;
    }

    [Fact]
    public async Task EnterEsports_YyRoomIdInvalidOrMissing_FailsAtValidationStage()
    {
        var config = """
        {
            "yyRoomId": "invalid-alpha",
            "steamPath": "C:\\Steam\\steam.exe"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("VALIDATION_ERROR", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("validate_yy_room_id", doc.RootElement.GetProperty("failedStage").GetString());
        Assert.Empty(_hostContext.InvocationHistory);
    }

    [Fact]
    public async Task EnterEsports_SteamPathMissing_FailsAtValidationStage()
    {
        var config = """
        {
            "yyRoomId": "987654321",
            "steamPath": ""
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("VALIDATION_ERROR", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("validate_steam_path", doc.RootElement.GetProperty("failedStage").GetString());
        Assert.Empty(_hostContext.InvocationHistory);
    }

    [Fact]
    public async Task EnterEsports_AudioSwitchFails_StopsAndReportsFailedStage()
    {
        _hostContext.InvokeHandler = (pluginId, commandId, args) =>
        {
            if (pluginId == "ezwin.audio-device")
            {
                return Task.FromResult(CommandResult.Fail("Device disconnected", "DEVICE_NOT_FOUND"));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        var config = """
        {
            "yyRoomId": "123456",
            "steamPath": "C:\\Steam\\steam.exe",
            "enterAudioDevice": "Gaming Headset"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("AUDIO_SWITCH_FAILED", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("switch_audio", doc.RootElement.GetProperty("failedStage").GetString());

        // Only audio-device should have been invoked, not app-launcher
        Assert.Single(_hostContext.InvocationHistory);
        Assert.Equal("ezwin.audio-device", _hostContext.InvocationHistory[0].PluginId);
    }

    [Fact]
    public async Task EnterEsports_YyLaunchFails_StopsBeforeSteam()
    {
        _hostContext.InvokeHandler = (pluginId, commandId, args) =>
        {
            if (pluginId == "ezwin.application-launcher" && commandId == "open_uri")
            {
                return Task.FromResult(CommandResult.Fail("YY timeout", "PROCESS_TIMEOUT"));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        var config = """
        {
            "yyRoomId": "123456",
            "steamPath": "C:\\Steam\\steam.exe",
            "enterAudioDevice": "Gaming Headset"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("YY_LAUNCH_FAILED", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("launch_yy", doc.RootElement.GetProperty("failedStage").GetString());

        // Should have called audio-device, then open_uri, but NEVER launch_app for steam
        Assert.Equal(2, _hostContext.InvocationHistory.Count);
        Assert.Equal("ezwin.audio-device", _hostContext.InvocationHistory[0].PluginId);
        Assert.Equal("open_uri", _hostContext.InvocationHistory[1].CommandId);
    }

    [Fact]
    public async Task EnterEsports_EmptySteamEntryId_FailsAtValidationStage()
    {
        var config = """
        {
            "yyRoomId": "987654321",
            "steamEntryId": ""
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("VALIDATION_ERROR", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("validate_steam_path", doc.RootElement.GetProperty("failedStage").GetString());
        Assert.Empty(_hostContext.InvocationHistory);
    }

    [Fact]
    public async Task EnterEsports_CustomSteamEntryId_PassesConfiguredEntryIdToLauncher()
    {
        var config = """
        {
            "yyRoomId": "888888",
            "steamEntryId": "custom_steam",
            "enterAudioDevice": "Gaming Headset"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, _hostContext.InvocationHistory.Count);
        Assert.Equal("ezwin.application-launcher", _hostContext.InvocationHistory[2].PluginId);
        Assert.Equal("launch_app", _hostContext.InvocationHistory[2].CommandId);
        Assert.Contains("\"entryId\":\"custom_steam\"", _hostContext.InvocationHistory[2].ArgsJson);
        Assert.DoesNotContain("executablePath", _hostContext.InvocationHistory[2].ArgsJson);
    }

    [Fact]
    public async Task UpdateSettings_UpdatesSteamEntryId()
    {
        var plugin = await CreateInitializedPluginAsync();
        var result = await plugin.ExecuteAsync("update_settings", """{"steamEntryId":"steam-beta"}""", CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task EnterEsports_AllStepsSucceed_ExecutesFullSequence()
    {
        var config = """
        {
            "yyRoomId": "888888",
            "steamPath": "C:\\Steam\\steam.exe",
            "enterAudioDevice": "Gaming Headset"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("enter_esports", null, CancellationToken.None);

        Assert.True(result.Success);

        // Sequence check:
        // 1. Audio device switch with roleScope = "all"
        Assert.Equal(3, _hostContext.InvocationHistory.Count);
        Assert.Equal("ezwin.audio-device", _hostContext.InvocationHistory[0].PluginId);
        Assert.Equal("set_default_output", _hostContext.InvocationHistory[0].CommandId);
        Assert.Contains("all", _hostContext.InvocationHistory[0].ArgsJson);
        Assert.Contains("Gaming Headset", _hostContext.InvocationHistory[0].ArgsJson);

        // 2. Open YY URI and wait for YY
        Assert.Equal("ezwin.application-launcher", _hostContext.InvocationHistory[1].PluginId);
        Assert.Equal("open_uri", _hostContext.InvocationHistory[1].CommandId);
        Assert.Contains("yy://pd-[sid=888888&subid=0]", _hostContext.InvocationHistory[1].ArgsJson);
        Assert.Contains("YY", _hostContext.InvocationHistory[1].ArgsJson);

        // 3. Launch Steam with CS2 arguments
        Assert.Equal("ezwin.application-launcher", _hostContext.InvocationHistory[2].PluginId);
        Assert.Equal("launch_app", _hostContext.InvocationHistory[2].CommandId);
        Assert.Contains("-applaunch 730 -perfectworld", _hostContext.InvocationHistory[2].ArgsJson);
        Assert.Contains("\"entryId\":\"steam\"", _hostContext.InvocationHistory[2].ArgsJson);
        Assert.DoesNotContain("executablePath", _hostContext.InvocationHistory[2].ArgsJson);
    }

    [Fact]
    public async Task ExitEsports_TerminatesCs2AndYy_PreservesSteam_RestoresAudio()
    {
        _hostContext.InvokeHandler = (pluginId, commandId, args) =>
        {
            if (pluginId == "ezwin.application-launcher" && commandId == "terminate_process")
            {
                return Task.FromResult(CommandResult.Ok(new { terminatedCount = 1 }));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        var config = """
        {
            "yyRoomId": "888888",
            "steamPath": "C:\\Steam\\steam.exe",
            "exitAudioDevice": "Desktop Speakers"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("exit_esports", null, CancellationToken.None);

        Assert.True(result.Success);

        // Sequence check:
        // 1. Terminate cs2
        Assert.Equal(3, _hostContext.InvocationHistory.Count);
        Assert.Equal("ezwin.application-launcher", _hostContext.InvocationHistory[0].PluginId);
        Assert.Equal("terminate_process", _hostContext.InvocationHistory[0].CommandId);
        Assert.Contains("cs2", _hostContext.InvocationHistory[0].ArgsJson);

        // 2. Terminate YY
        Assert.Equal("ezwin.application-launcher", _hostContext.InvocationHistory[1].PluginId);
        Assert.Equal("terminate_process", _hostContext.InvocationHistory[1].CommandId);
        Assert.Contains("YY", _hostContext.InvocationHistory[1].ArgsJson);

        // Ensure Steam was NOT terminated (GAME-13)
        Assert.DoesNotContain(_hostContext.InvocationHistory, h => h.ArgsJson != null && h.ArgsJson.Contains("\"steam\""));

        // 3. Restore audio to exitAudioDevice with roleScope = "all"
        Assert.Equal("ezwin.audio-device", _hostContext.InvocationHistory[2].PluginId);
        Assert.Equal("set_default_output", _hostContext.InvocationHistory[2].CommandId);
        Assert.Contains("Desktop Speakers", _hostContext.InvocationHistory[2].ArgsJson);
        Assert.Contains("all", _hostContext.InvocationHistory[2].ArgsJson);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("terminatedCount").GetInt32());
    }

    [Fact]
    public async Task ExitEsports_AudioRestoreFails_ReportsFailureWithTerminatedCount()
    {
        _hostContext.InvokeHandler = (pluginId, commandId, args) =>
        {
            if (pluginId == "ezwin.application-launcher" && commandId == "terminate_process")
            {
                return Task.FromResult(CommandResult.Ok(new { terminatedCount = 1 }));
            }
            if (pluginId == "ezwin.audio-device")
            {
                return Task.FromResult(CommandResult.Fail("Audio endpoint missing", "DEVICE_NOT_FOUND"));
            }
            return Task.FromResult(CommandResult.Ok());
        };

        var config = """
        {
            "exitAudioDevice": "Missing Device"
        }
        """;
        var plugin = await CreateInitializedPluginAsync(config);

        var result = await plugin.ExecuteAsync("exit_esports", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("AUDIO_RESTORE_FAILED", result.ErrorCode);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("terminatedCount").GetInt32());
        Assert.Equal("restore_audio", doc.RootElement.GetProperty("failedStage").GetString());
    }

    [Fact]
    public async Task UpdateSettings_ValidInput_UpdatesConfigAndState()
    {
        var plugin = await CreateInitializedPluginAsync();

        var updatePayload = """
        {
            "yyRoomId": "654321",
            "enterAudioDevice": "USB Headset",
            "exitAudioDevice": "Monitor Audio",
            "steamPath": "D:\\Steam\\steam.exe"
        }
        """;
        var result = await plugin.ExecuteAsync("update_settings", updatePayload, CancellationToken.None);

        Assert.True(result.Success);
        var lastState = _hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(lastState);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("654321", doc.RootElement.GetProperty("yyRoomId").GetString());
        Assert.Equal("USB Headset", doc.RootElement.GetProperty("enterAudioDevice").GetString());
        Assert.Equal("Monitor Audio", doc.RootElement.GetProperty("exitAudioDevice").GetString());
    }

    [Fact]
    public async Task UpdateSettings_InvalidYyRoomId_Fails()
    {
        var plugin = await CreateInitializedPluginAsync();

        var updatePayload = """
        {
            "yyRoomId": "abc123"
        }
        """;
        var result = await plugin.ExecuteAsync("update_settings", updatePayload, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }
}
