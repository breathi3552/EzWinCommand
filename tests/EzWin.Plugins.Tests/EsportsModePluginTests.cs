using System.Text.Json;
using EzWin.Plugin.ApplicationLauncher;
using EzWin.Plugin.AudioDevice;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.Plugin.EsportsMode;
using EzWin.PluginAbstractions;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class EsportsModePluginTests
{
    private const string SteamPath = @"D:\Games\Steam\steam.exe";
    private const string YyPath = @"C:\Apps\YY.exe";
    private const string RoomUri = "yy://join:room_id=87362133&sub_room_id=87362133/";

    [Fact]
    public async Task WireContract_ParameterlessCommand_Enter_switches_all_roles_then_delivers_the_room_and_game_requests()
    {
        var rig = await Rig.StartAsync();

        var result = await rig.Plugin.ExecuteAsync("enter_esports", null, default);

        var sample = Wire.Read("ParameterlessCommand");
        Wire.AssertIncludes(JsonSerializer.SerializeToNode(result, new JsonSerializerOptions(JsonSerializerDefaults.Web))!, sample["configured"]!);
        Wire.AssertIncludes(JsonSerializer.SerializeToNode(rig.Host.State)!, sample["running"]!);
        Assert.True(result.Success);
        Assert.Collection(rig.Requests,
            request => AssertAllAudioRoles("headset", request),
            request => Assert.Equal(new OpenUriRequest(RoomUri), request),
            request => Assert.Equal(new WaitForProcessRequest("YY", TimeSpan.FromSeconds(15)), request),
            request => Assert.Equal(new LaunchRequest(SteamPath, "-applaunch 730 -perfectworld"), request));
        Assert.Equal("running", rig.Status);
    }

    [Theory]
    [InlineData("unset-room", "VALIDATION_ERROR", "validate_yy_room_id", 0)]
    [InlineData("audio", "AUDIO_SWITCH_FAILED", "switch_audio", 1)]
    [InlineData("yy-handler", "YY_LAUNCH_FAILED", "launch_yy", 1)]
    [InlineData("yy-timeout", "YY_LAUNCH_FAILED", "launch_yy", 3)]
    [InlineData("game", "GAME_LAUNCH_FAILED", "launch_game", 4)]
    public async Task Enter_reports_the_first_failure_and_stops_at_the_failed_stage(
        string failure, string error, string stage, int requestCount)
    {
        var rig = await Rig.StartAsync(room: failure == "unset-room" ? null : "87362133");
        if (failure == "audio") rig.Audio.AcceptDefaultEndpointChanges = false;
        if (failure == "yy-handler") rig.Processes.UriHandlers.Remove("yy");
        if (failure == "yy-timeout") rig.Processes.RunningProcesses.Remove("YY");
        if (failure == "game") rig.Processes.AcceptExecutableLaunch = false;

        var result = await rig.Plugin.ExecuteAsync("enter_esports", null, default);

        Assert.Equal(error, result.ErrorCode);
        Assert.Equal(stage, JsonSerializer.SerializeToElement(result.Data).GetProperty("failedStage").GetString());
        Assert.Equal("error", rig.Status);
        if (failure == "yy-handler")
            Assert.StartsWith("提交 YY 进房请求失败", result.Message);
        if (failure == "yy-timeout")
            Assert.StartsWith("已提交 YY 进房请求，但等待 YY 进程超时", result.Message);
        Assert.Equal(requestCount, rig.Requests.Count);
        if (requestCount > 0) AssertAllAudioRoles("headset", rig.Requests[0]);
        if (requestCount >= 3)
        {
            Assert.Equal(new OpenUriRequest(RoomUri), rig.Requests[1]);
            Assert.Equal(new WaitForProcessRequest("YY", TimeSpan.FromSeconds(15)), rig.Requests[2]);
        }
        if (requestCount == 4) Assert.Equal(new LaunchRequest(SteamPath, "-applaunch 730 -perfectworld"), rig.Requests[3]);
    }

    [Theory]
    [InlineData("normal", null, 3, "desk", 0)]
    [InlineData("game-refused", "GAME_CLOSE_FAILED", 2, "desk", 1)]
    [InlineData("no-exit-device", "AUDIO_RESTORE_FAILED", 3, "headset", 0)]
    [InlineData("game-is-steam", "GAME_CLOSE_FAILED", 1, "desk", 2)]
    public async Task Exit_closes_managed_processes_preserves_Steam_and_switches_to_the_configured_output(
        string scenario, string? error, int closed, string audio, int remainingGameProcesses)
    {
        var rig = await Rig.StartAsync(exit: scenario == "no-exit-device" ? null : "Speakers",
            gameProcess: scenario == "game-is-steam" ? "STEAM.exe" : "cs2");
        Assert.True((await rig.Plugin.ExecuteAsync("enter_esports", null, default)).Success);
        rig.Requests.Clear();
        if (scenario == "game-refused") rig.Processes.FailedTerminations["cs2"] = new(1, "Access denied");

        var result = await rig.Plugin.ExecuteAsync("exit_esports", null, default);

        Assert.Equal(error, result.ErrorCode);
        Assert.Equal(closed, JsonSerializer.SerializeToElement(result.Data).GetProperty("terminatedCount").GetInt32());
        Assert.Equal(audio, rig.Audio.DefaultOutputId);
        Assert.Equal(remainingGameProcesses, rig.Processes.RunningProcesses.GetValueOrDefault("cs2"));
        Assert.False(rig.Processes.RunningProcesses.ContainsKey("YY"));
        Assert.Equal(1, rig.Processes.RunningProcesses.GetValueOrDefault("steam"));
        Assert.Equal(error is null ? "idle" : "error", rig.Status);
        Assert.Equal(scenario == "game-is-steam" ? [new TerminateRequest("YY")] : [new TerminateRequest("cs2"), new TerminateRequest("YY")],
            rig.Requests.OfType<TerminateRequest>());
        if (scenario == "no-exit-device") Assert.DoesNotContain(rig.Requests, request => request is AudioEndpointRequest);
        else AssertAllAudioRoles("desk", Assert.Single(rig.Requests.OfType<AudioEndpointRequest>()));
    }

    [Theory]
    [InlineData("""{"yyRoomId":"998877"}""", "998877")]
    [InlineData("""{"yyRoomId":"１２３"}""", null)]
    [InlineData("""{"yyRoomId":"123\n"}""", null)]
    [InlineData("""{"yyRoomId":"998877","steamPath":"C:\\Other\\steam.exe"}""", null)]
    public async Task Editable_room_must_be_numeric_and_execution_config_cannot_be_changed_remotely(
        string payload, string? savedRoom)
    {
        var rig = await Rig.StartAsync();

        var result = await rig.Plugin.ExecuteAsync("update_settings", payload, default);

        Assert.Equal(savedRoom is null ? "INVALID_ARGUMENTS" : null, result.ErrorCode);
        Assert.Equal(savedRoom, rig.Host.SavedConfig?.GetProperty("yyRoomId").GetString());
        Assert.True((await rig.Plugin.ExecuteAsync("enter_esports", null, default)).Success);
        var room = savedRoom ?? "87362133";
        Assert.Equal(new OpenUriRequest($"yy://join:room_id={room}&sub_room_id={room}/"), Assert.Single(rig.Requests.OfType<OpenUriRequest>()));
    }

    [Fact]
    public async Task New_Windows_output_is_selectable_without_restarting_the_workflow_plugin()
    {
        var rig = await Rig.StartAsync();
        rig.Audio.OutputDevices.Add(new("other", "DOCK", false));
        rig.Audio.OutputDevices.Add(new("dock", "Speakers", false));
        rig.Audio.OutputDevices.Add(new("DOCK", "Duplicate ID", false));
        rig.Audio.NotifyChange();
        Assert.Contains(("desk", "Speakers (desk)"), rig.OutputOptions);
        Assert.Contains(("dock", "Speakers (dock)"), rig.OutputOptions);
        Assert.DoesNotContain(("DOCK", "Duplicate ID"), rig.OutputOptions);

        var ambiguous = await rig.Plugin.ExecuteAsync("update_settings", """{"enterAudioDevice":"Speakers"}""", default);
        Assert.Equal("DEVICE_NOT_FOUND", ambiguous.ErrorCode);
        Assert.Null(rig.Host.SavedConfig);

        var settings = await rig.Plugin.ExecuteAsync("update_settings", """{"enterAudioDevice":" DOCK "}""", default);
        Assert.True(settings.Success);
        Assert.Equal("dock", rig.Host.SavedConfig?.GetProperty("enterAudioDevice").GetString());
        Assert.True((await rig.Plugin.ExecuteAsync("enter_esports", null, default)).Success);
        var exit = await rig.Plugin.ExecuteAsync("exit_esports", null, default);
        Assert.Equal("AUDIO_RESTORE_FAILED", exit.ErrorCode);
        AssertAllAudioRoles("dock", Assert.Single(rig.Requests.OfType<AudioEndpointRequest>()));
    }

    [Fact]
    public async Task Offline_output_can_be_kept_but_not_selected_or_used_until_it_reconnects()
    {
        var rig = await Rig.StartAsync();
        rig.Audio.OutputDevices.RemoveAll(device => device.Id == "headset");
        rig.Audio.NotifyChange();
        Assert.Contains(("Headset", "未连接：Headset"), rig.OutputOptions);

        var invalid = await rig.Plugin.ExecuteAsync("update_settings", """{"exitAudioDevice":"Headset"}""", default);
        Assert.Equal("DEVICE_NOT_FOUND", invalid.ErrorCode);
        Assert.Null(rig.Host.SavedConfig);

        var saved = await rig.Plugin.ExecuteAsync("update_settings",
            """{"enterAudioDevice":"HEADSET","exitAudioDevice":"  "}""", default);
        Assert.True(saved.Success);
        Assert.Equal("HEADSET", rig.Host.SavedConfig?.GetProperty("enterAudioDevice").GetString());
        Assert.Null(rig.Host.SavedConfig?.GetProperty("exitAudioDevice").GetString());
        Assert.Equal("AUDIO_SWITCH_FAILED", (await rig.Plugin.ExecuteAsync("enter_esports", null, default)).ErrorCode);
        Assert.Empty(rig.Requests);

        rig.Audio.OutputDevices.Add(new("usb", "HEADSET", false));
        rig.Audio.NotifyChange();
        Assert.Equal("usb", rig.Host.State.GetProperty("enterAudioDevice").GetString());
        Assert.True((await rig.Plugin.ExecuteAsync("enter_esports", null, default)).Success);
        AssertAllAudioRoles("usb", Assert.Single(rig.Requests.OfType<AudioEndpointRequest>()));
    }

    private static void AssertAllAudioRoles(string endpoint, WindowsRequest request)
    {
        var change = Assert.IsType<AudioEndpointRequest>(request);
        Assert.Equal(endpoint, change.EndpointId);
        Assert.Equal([AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications], change.Roles.Order());
    }

    private sealed class Rig
    {
        public List<WindowsRequest> Requests { get; } = [];
        public FakeAudioDeviceBackend Audio { get; }
        public FakeProcessLauncherBackend Processes { get; }
        public TestPluginHostContext Host { get; }
        public IPlugin Plugin { get; } = new EsportsModePlugin();
        public string? Status => Host.State.GetProperty("status").GetString();
        public IEnumerable<(string? Value, string? Label)> OutputOptions =>
            Host.State.GetProperty("audioOutputDevices").EnumerateArray()
                .Select(option => (option.GetProperty("value").GetString(), option.GetProperty("label").GetString()));

        private Rig(string? room, string? exit, string gameProcess)
        {
            Host = new(JsonSerializer.Serialize(new
            {
                yyRoomId = room, yyPath = YyPath, steamPath = SteamPath, gameProcessName = gameProcess,
                enterAudioDevice = "Headset", exitAudioDevice = exit
            }));
            Audio = new(Requests)
            {
                DefaultOutputId = "original",
                OutputDevices = [new("original", "Original", true), new("desk", "Speakers", false), new("headset", "Headset", false)]
            };
            Processes = new(Requests);
            Processes.UriHandlers["steam"] = SteamPath;
            Processes.UriHandlers["yy"] = YyPath;
            Processes.RunningProcesses["YY"] = 1;
            Processes.RunningProcesses["cs2"] = 2;
            Processes.RunningProcesses["steam"] = 1;
        }

        public static async Task<Rig> StartAsync(string? room = "87362133", string? exit = "Speakers", string gameProcess = "cs2")
        {
            var rig = new Rig(room, exit, gameProcess);
            await rig.AttachAsync("ezwin.audio-device", new AudioDevicePlugin(rig.Audio));
            await rig.AttachAsync("ezwin.application-launcher", new ApplicationLauncherPlugin(rig.Processes));
            await rig.Plugin.InitializeAsync(rig.Host, default);
            return rig;
        }

        private async Task AttachAsync(string pluginId, IPlugin plugin)
        {
            var host = new TestPluginHostContext();
            await plugin.InitializeAsync(host, default);
            Host.Attach(pluginId, plugin, host);
        }
    }
}
